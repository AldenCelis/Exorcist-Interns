using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Health and knockdown. The server is the only one that changes health; everyone can read it.
// At 0 health a player is "downed": they can't move or use items, and their body lies on the floor.
// If every player in the case is downed, the case is lost.
public class PlayerHealth : NetworkBehaviour
{
    public static readonly List<PlayerHealth> All = new List<PlayerHealth>();
    public static PlayerHealth Local { get; private set; }

    // Raised on the owner's machine when they are hit (drives the red screen flash).
    public static event Action LocalHurt;

    [SerializeField] private int maxHealth = 100;
    [SerializeField] private MeshRenderer bodyRenderer;
    [Tooltip("A flattened body shown to other players while this player is downed.")]
    [SerializeField] private GameObject downedVisual;

    public readonly NetworkVariable<int> Health = new NetworkVariable<int>(100);
    public readonly NetworkVariable<bool> IsDowned = new NetworkVariable<bool>(false);
    // True only for players who were present when the case started (late joiners wait in the Van).
    public readonly NetworkVariable<bool> InCase = new NetworkVariable<bool>(false);

    public int MaxHealth => maxHealth;

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        if (IsOwner) Local = this;

        IsDowned.OnValueChanged += OnDownedChanged;
        ApplyVisuals();

        if (IsServer) Health.Value = maxHealth;
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (Local == this) Local = null;
        IsDowned.OnValueChanged -= OnDownedChanged;

        // If the last standing player leaves, the case is lost.
        if (IsServer && NetworkManager != null && NetworkManager.IsListening
            && GameManager.Instance != null && GameManager.Instance.IsSpawned)
            GameManager.Instance.ServerCheckWipe();
    }

    private void OnDownedChanged(bool previous, bool current) => ApplyVisuals();

    private void ApplyVisuals()
    {
        bool down = IsDowned.Value;
        if (bodyRenderer != null) bodyRenderer.enabled = !down;
        if (downedVisual != null) downedVisual.SetActive(down && !IsOwner);
    }

    // ---- Server ----

    public void ServerDamage(int amount, Vector3 fromPosition, float knockbackSpeed)
    {
        if (!IsServer || IsDowned.Value || !InCase.Value) return;

        Health.Value = Mathf.Max(0, Health.Value - amount);

        Vector3 away = transform.position - fromPosition;
        away.y = 0f;
        away = away.sqrMagnitude > 0.001f ? away.normalized : transform.forward;

        // Getting hit knocks whatever you were holding out of your hands.
        var held = PickupItem.FindHeldBy(OwnerClientId);
        if (held != null)
        {
            Vector3 spot = transform.position + away * 1.0f;
            held.ServerDrop(new Vector3(spot.x, held.RestHeight, spot.z));
        }

        HurtRpc(away * knockbackSpeed);

        if (Health.Value <= 0)
        {
            IsDowned.Value = true;
            if (GameManager.Instance != null) GameManager.Instance.ServerCheckWipe();
        }
    }

    // Everyone present when a case starts is in it, at full health. Called again with false when it ends.
    public static void ServerResetAll(bool inCase)
    {
        foreach (var p in All)
        {
            if (!p.IsServer) continue;
            p.Health.Value = p.maxHealth;
            p.IsDowned.Value = false;
            p.InCase.Value = inCase;
        }
    }

    // True when at least one player is in the case and all of them are downed.
    public static bool ServerAllDowned()
    {
        bool anyInCase = false;
        foreach (var p in All)
        {
            if (!p.InCase.Value) continue;
            anyInCase = true;
            if (!p.IsDowned.Value) return false;
        }
        return anyInCase;
    }

    [Rpc(SendTo.Owner)]
    private void HurtRpc(Vector3 knockback)
    {
        LocalHurt?.Invoke();
        var controller = GetComponent<FirstPersonController>();
        if (controller != null) controller.AddImpulse(knockback);
    }
}
