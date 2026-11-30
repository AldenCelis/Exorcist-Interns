using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

// Per-player data every client needs (name for the lobby list), the book pages this
// player holds, and the server -> owner teleport used when the case starts and ends.
public class PlayerInfo : NetworkBehaviour
{
    public static readonly List<PlayerInfo> All = new List<PlayerInfo>();
    private static int nameCounter;

    private readonly NetworkVariable<FixedString32Bytes> playerName = new NetworkVariable<FixedString32Bytes>();

    // The ritual pages this player was dealt. Only the owner and the server are sent this list,
    // so other players' clients never learn what is on your pages.
    private NetworkList<RitualStep> pages;

    public static PlayerInfo Local { get; private set; }

    public bool IsHostPlayer => OwnerClientId == NetworkManager.ServerClientId;
    public string DisplayName => playerName.Value.ToString();
    // Changes when the name changes, without creating a string (used to know when the lobby list needs rebuilding).
    public int NameHash => playerName.Value.GetHashCode();
    public int PageCount => pages.Count;
    public RitualStep GetPage(int index) => pages[index];

    private void Awake()
    {
        pages = new NetworkList<RitualStep>(null, NetworkVariableReadPermission.Owner, NetworkVariableWritePermission.Server);
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        if (IsOwner) Local = this;

        if (IsServer)
        {
            if (All.Count == 1) nameCounter = 0;   // fresh session
            playerName.Value = "Player " + (++nameCounter);
        }
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (Local == this) Local = null;

        // Hand this player's pages to the others so the ritual can still be finished.
        if (IsServer && RitualManager.Instance != null && RitualManager.Instance.IsSpawned)
            RitualManager.Instance.ServerPlayerLeft(this);
    }

    // ---- Server ----

    public void ServerClearPages()
    {
        if (IsServer) pages.Clear();
    }

    public void ServerAddPage(RitualStep page)
    {
        if (IsServer) pages.Add(page);
    }

    public List<RitualStep> ServerCopyPages()
    {
        var copy = new List<RitualStep>();
        for (int i = 0; i < pages.Count; i++) copy.Add(pages[i]);
        return copy;
    }

    // Players move themselves (owner-authoritative), so the server asks the owner to jump.
    [Rpc(SendTo.Owner)]
    public void TeleportRpc(Vector3 position, float yaw)
    {
        var controller = GetComponent<FirstPersonController>();
        if (controller != null) controller.TeleportTo(position, yaw);
    }
}
