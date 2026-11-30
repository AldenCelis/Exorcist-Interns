using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public enum GamePhase
{
    Lobby,        // everyone hangs out in the Van
    Exploring,    // in the house, searching for supplies, demon not here yet
    DemonActive,  // the demon has spawned
    Completed,    // the ritual was finished and the demon banished
    Failed        // every player was knocked out
}

[Serializable]
public struct DemonEntry
{
    public string displayName;
    public NetworkObject prefab;
}

// Server-authoritative game loop:
//   Lobby (Van) -> host starts -> supplies scattered, players sent to the house
//   -> Exploring for a random, secret time -> a random demon spawns -> DemonActive.
// Clients only read Phase / DemonName; every change is made on the server.
public class GameManager : NetworkBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Loop")]
    [Tooltip("The demon arrives somewhere between these two times after the case starts. Only the server knows when.")]
    [SerializeField] private float demonDelayMin = 45f;
    [SerializeField] private float demonDelayMax = 105f;
    private double demonSpawnAt;   // server only, never sent to clients

    [Header("Scene references")]
    [Tooltip("Spots in the house where supplies can be placed. Needs at least as many as there are supplies.")]
    [SerializeField] private Transform[] materialSpawnPoints;
    [SerializeField] private Transform[] demonSpawnPoints;
    [SerializeField] private DemonEntry[] demons;

    public readonly NetworkVariable<GamePhase> Phase = new NetworkVariable<GamePhase>(GamePhase.Lobby);
    public readonly NetworkVariable<FixedString64Bytes> DemonName = new NetworkVariable<FixedString64Bytes>();
    // Network time the case began, and when it ended (0 while still running). Used for the end screen.
    public readonly NetworkVariable<double> CaseStartTime = new NetworkVariable<double>();
    public readonly NetworkVariable<double> CaseEndTime = new NetworkVariable<double>();

    // How long the case has run, or lasted if it is over.
    public double CaseSeconds
    {
        get
        {
            double end = CaseEndTime.Value > 0 ? CaseEndTime.Value : NetworkManager.ServerTime.Time;
            return Math.Max(0, end - CaseStartTime.Value);
        }
    }

    private NetworkObject activeDemon;

    private void Awake() => Instance = this;

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    // A random ordering of 0..count-1.
    public static int[] ShuffledIndices(int count)
    {
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;
        for (int i = count - 1; i > 0; i--)   // Fisher-Yates shuffle
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }

    private void Update()
    {
        if (!IsServer || Phase.Value != GamePhase.Exploring) return;

        if (NetworkManager.ServerTime.Time >= demonSpawnAt)
            SpawnDemon();
    }

    // ---- Requests from clients (only the host may use them) ----

    [Rpc(SendTo.Server)]
    public void RequestStartCaseRpc(RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId) return;
        StartCase();
    }

    [Rpc(SendTo.Server)]
    public void RequestReturnToVanRpc(RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId) return;
        EndCase();
    }

    // ---- Server logic ----

    private void StartCase()
    {
        if (Phase.Value != GamePhase.Lobby || SpawnArea.House == null) return;

        ScatterMaterials();
        CaseStartTime.Value = NetworkManager.ServerTime.Time;
        CaseEndTime.Value = 0;
        PlayerHealth.ServerResetAll(true);   // everyone present is in the case, at full health
        if (RitualManager.Instance != null) RitualManager.Instance.ServerBegin();   // generate steps, deal every page
        SendPlayersTo(SpawnArea.House);

        DemonName.Value = "";
        demonSpawnAt = NetworkManager.ServerTime.Time + UnityEngine.Random.Range(demonDelayMin, demonDelayMax);
        Phase.Value = GamePhase.Exploring;
    }

    private void EndCase()
    {
        if (Phase.Value == GamePhase.Lobby || SpawnArea.Van == null) return;

        if (activeDemon != null && activeDemon.IsSpawned) activeDemon.Despawn();
        activeDemon = null;

        ScatterMaterials();   // also makes anyone holding a supply let go of it
        if (RitualManager.Instance != null) RitualManager.Instance.ServerEnd();
        PlayerHealth.ServerResetAll(false);
        SendPlayersTo(SpawnArea.Van);

        DemonName.Value = "";
        Phase.Value = GamePhase.Lobby;
    }

    // Called by the RitualManager when the last step is done: the demon is banished.
    public void ServerRitualComplete()
    {
        if (!IsServer || Phase.Value == GamePhase.Lobby || Phase.Value == GamePhase.Completed
            || Phase.Value == GamePhase.Failed) return;

        if (activeDemon != null && activeDemon.IsSpawned) activeDemon.Despawn();
        activeDemon = null;
        CaseEndTime.Value = NetworkManager.ServerTime.Time;
        Phase.Value = GamePhase.Completed;
    }

    // Called whenever a player goes down or leaves: if nobody is left standing, the case is lost.
    public void ServerCheckWipe()
    {
        if (!IsServer) return;
        if (Phase.Value != GamePhase.Exploring && Phase.Value != GamePhase.DemonActive) return;
        if (!PlayerHealth.ServerAllDowned()) return;
        CaseEndTime.Value = NetworkManager.ServerTime.Time;
        Phase.Value = GamePhase.Failed;
    }

    // Every supply gets its own random spot, reshuffled each case.
    private void ScatterMaterials()
    {
        if (materialSpawnPoints == null || materialSpawnPoints.Length == 0) return;

        var points = new List<Transform>(materialSpawnPoints);
        for (int i = points.Count - 1; i > 0; i--)   // Fisher-Yates shuffle
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (points[i], points[j]) = (points[j], points[i]);
        }

        if (PickupItem.All.Count > points.Count)
            Debug.LogWarning("More supplies than spawn points; some will share a spot.");

        if (SaltCanvas.Instance != null) SaltCanvas.Instance.ServerClear();

        int index = 0;
        foreach (var item in PickupItem.All)
        {
            Vector3 p = points[index % points.Count].position;
            item.ServerDrop(new Vector3(p.x, item.RestHeight, p.z));
            if (item.Usable != null) item.Usable.ServerReset();   // refill salt/water, snuff incense
            index++;
        }
    }

    private void SendPlayersTo(SpawnArea area)
    {
        foreach (var player in PlayerInfo.All)
        {
            Vector3 point = area.GetPoint();
            player.TeleportRpc(point, UnityEngine.Random.Range(0f, 360f));
        }
    }

    private void SpawnDemon()
    {
        Phase.Value = GamePhase.DemonActive;   // set first so this only runs once

        if (demons == null || demons.Length == 0 || demonSpawnPoints == null || demonSpawnPoints.Length == 0)
        {
            Debug.LogWarning("No demons or demon spawn points configured.");
            return;
        }

        DemonEntry entry = demons[UnityEngine.Random.Range(0, demons.Length)];
        Transform spot = demonSpawnPoints[UnityEngine.Random.Range(0, demonSpawnPoints.Length)];

        var instance = Instantiate(entry.prefab, spot.position, spot.rotation);
        instance.Spawn();
        activeDemon = instance;
        DemonName.Value = entry.displayName;
    }
}
