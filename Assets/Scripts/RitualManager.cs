using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Runs the generated ritual on the server.
//   Begin  -> generate steps, deal EVERY page across the players who are present.
//   Update -> check whether the current step is done (candle placed, salt poured, incense lit).
//   Events -> bell rings and splashes on the demon count only when they are the current step;
//             doing them at the wrong time is simply ignored.
//   Rage -> climbs steadily as the case goes on (the demon gets faster), so the team has to hurry.
//   Last step done -> the case is complete.
// Clients only see how far along the team is, never what the steps are.
public class RitualManager : NetworkBehaviour
{
    public static RitualManager Instance { get; private set; }

    [SerializeField] private RitualTextBank textBank;
    [Tooltip("How close to the ritual centre salt and incense must be to count.")]
    [SerializeField] private float checkRadius = 4f;
    [Tooltip("Seconds from the start of the case until the demon's rage reaches 100%.")]
    [SerializeField] private float secondsToMaxRage = 480f;
    private float rageFloat;   // server only; Rage is this rounded down

    public readonly NetworkVariable<int> CurrentStep = new NetworkVariable<int>();   // 0-based; == StepCount when done
    public readonly NetworkVariable<int> StepCount = new NetworkVariable<int>();
    public readonly NetworkVariable<int> Rage = new NetworkVariable<int>();

    private readonly List<RitualStep> steps = new List<RitualStep>();   // server only
    private int progress;          // rings / splashes counted toward the current step
    private float nextCheck;

    public RitualTextBank TextBank => textBank;
    public bool IsComplete => StepCount.Value > 0 && CurrentStep.Value >= StepCount.Value;

    private void Awake() => Instance = this;

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;
        BellItem.ServerRung += OnBellRung;
        Demon.ServerHit += OnDemonHit;
    }

    public override void OnNetworkDespawn()
    {
        BellItem.ServerRung -= OnBellRung;
        Demon.ServerHit -= OnDemonHit;
    }

    // ---- Server: start / end ----

    public void ServerBegin()
    {
        if (!IsServer) return;

        steps.Clear();
        steps.AddRange(RitualGenerator.Generate(PlayerInfo.All.Count));   // one step per player present
        progress = 0;
        rageFloat = 0f;
        Rage.Value = 0;
        CurrentStep.Value = 0;
        StepCount.Value = steps.Count;
        DealAllPages();
    }

    public void ServerEnd()
    {
        if (!IsServer) return;

        steps.Clear();
        progress = 0;
        rageFloat = 0f;
        StepCount.Value = 0;
        CurrentStep.Value = 0;
        Rage.Value = 0;
        foreach (var player in PlayerInfo.All) player.ServerClearPages();
    }

    // ---- Dealing pages ----

    // Which player (0..playerCount-1) holds each page. Every page gets an owner, and no player
    // holds more than one extra page compared with anyone else.
    public static int[] DealOwners(int stepCount, int playerCount)
    {
        var owners = new int[stepCount];
        if (playerCount <= 0)
        {
            for (int i = 0; i < stepCount; i++) owners[i] = -1;
            return owners;
        }

        int[] order = GameManager.ShuffledIndices(playerCount);
        for (int i = 0; i < stepCount; i++) owners[i] = order[i % playerCount];
        return owners;
    }

    private void DealAllPages()
    {
        var players = new List<PlayerInfo>(PlayerInfo.All);
        foreach (var p in players) p.ServerClearPages();
        if (players.Count == 0) return;

        int[] owners = DealOwners(steps.Count, players.Count);
        for (int i = 0; i < steps.Count; i++)
            players[owners[i]].ServerAddPage(steps[i]);
    }

    // A player left mid-case: their pages go to whoever holds the fewest, so the ritual stays finishable.
    public void ServerPlayerLeft(PlayerInfo leaving)
    {
        if (!IsServer || steps.Count == 0) return;

        var orphans = leaving.ServerCopyPages();
        if (orphans.Count == 0 || PlayerInfo.All.Count == 0) return;

        foreach (var page in orphans)
        {
            PlayerInfo target = PlayerInfo.All[0];
            foreach (var candidate in PlayerInfo.All)
                if (candidate.PageCount < target.PageCount) target = candidate;
            target.ServerAddPage(page);
        }
    }

    // ---- Progress ----

    private void Update()
    {
        if (!IsServer || steps.Count == 0 || IsComplete) return;

        // Rage rises with time while the case is running.
        var gm = GameManager.Instance;
        if (gm != null && (gm.Phase.Value == GamePhase.Exploring || gm.Phase.Value == GamePhase.DemonActive))
        {
            rageFloat = Mathf.Min(100f, rageFloat + 100f / Mathf.Max(1f, secondsToMaxRage) * Time.deltaTime);
            int whole = Mathf.FloorToInt(rageFloat);
            if (whole != Rage.Value) Rage.Value = whole;
        }

        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.2f;
        ServerEvaluate();
    }

    // Moves on through every step that is already satisfied.
    public void ServerEvaluate()
    {
        while (IsServer && steps.Count > 0 && !IsComplete && IsSatisfied(steps[CurrentStep.Value]))
            Advance();
    }

    private bool IsSatisfied(RitualStep step)
    {
        Vector3 center = RitualCenter.Position;
        switch (step.type)
        {
            case StepType.PlaceCandle:
                foreach (var spot in PlacementSpot.All)
                    if (spot.Id == step.amount) return spot.IsOccupied;
                return false;

            case StepType.PourSalt:
                return SaltCanvas.Instance != null
                    && SaltCanvas.Instance.CountNear(center, 0f, checkRadius) >= step.amount;

            case StepType.LightIncense:
                foreach (var item in PickupItem.All)
                {
                    var incense = item.GetComponent<IncenseItem>();
                    if (incense != null && incense.IsLit && !item.IsHeld && !item.IsEaten && FlatDistance(item.transform.position, center) <= checkRadius)
                        return true;
                }
                return false;

            default:
                return false;   // bell and splash steps are completed by events
        }
    }

    private void Advance()
    {
        progress = 0;
        CurrentStep.Value++;
        if (IsComplete && GameManager.Instance != null)
            GameManager.Instance.ServerRitualComplete();
    }

    private void OnBellRung(BellItem bell, Vector3 position) => HandleEvent(StepType.RingBell);
    private void OnDemonHit(Demon demon, ulong byClient) => HandleEvent(StepType.SplashDemon);

    private void HandleEvent(StepType type)
    {
        if (steps.Count == 0 || IsComplete) return;
        if (GameManager.Instance == null || GameManager.Instance.Phase.Value == GamePhase.Lobby) return;

        RitualStep current = steps[CurrentStep.Value];
        if (current.type != type)
        {
            return;
        }

        progress++;
        if (progress >= current.amount) Advance();
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }
}
