using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// A networked item players can pick up and drop.
//
// State is server-written NetworkVariables:
//   holder       - which client is holding it (NoHolder when on the ground)
//   restPosition - where it sits when not held
//   eaten        - true while a demon has swallowed it (hidden, can't be touched)
// Every client derives the item's position from those, so it stays in sync
// for late joiners too. While held, the item follows the holder's hand anchor.
public class PickupItem : NetworkBehaviour
{
    public const ulong NoHolder = ulong.MaxValue;
    public static readonly List<PickupItem> All = new List<PickupItem>();

    [SerializeField] private string displayName = "Item";
    [Tooltip("Height of the item's center above the floor when resting.")]
    [SerializeField] private float restHeight = 0.15f;

    private readonly NetworkVariable<ulong> holder = new NetworkVariable<ulong>(NoHolder);
    private readonly NetworkVariable<Vector3> restPosition = new NetworkVariable<Vector3>();
    private readonly NetworkVariable<bool> eaten = new NetworkVariable<bool>(false);

    private Collider[] colliders;
    private Renderer[] renderers;

    public string DisplayName => displayName;
    public float RestHeight => restHeight;
    public bool IsHeld => holder.Value != NoHolder;
    public bool IsEaten => eaten.Value;
    // What clicking does while held (null for items with no special use).
    public UsableItem Usable { get; private set; }

    private void Awake()
    {
        colliders = GetComponentsInChildren<Collider>();
        renderers = GetComponentsInChildren<Renderer>(true);
        Usable = GetComponent<UsableItem>();
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);

        if (IsServer)
            restPosition.Value = transform.position;

        holder.OnValueChanged += OnHolderChanged;
        restPosition.OnValueChanged += OnRestPositionChanged;
        eaten.OnValueChanged += OnEatenChanged;
        ApplyState();
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        holder.OnValueChanged -= OnHolderChanged;
        restPosition.OnValueChanged -= OnRestPositionChanged;
        eaten.OnValueChanged -= OnEatenChanged;
    }

    private void OnHolderChanged(ulong previous, ulong current) => ApplyState();
    private void OnRestPositionChanged(Vector3 previous, Vector3 current) => ApplyState();
    private void OnEatenChanged(bool previous, bool current) => ApplyState();

    private void ApplyState()
    {
        bool held = IsHeld;
        bool gone = eaten.Value;

        // A held item must not block the player's own movement or raycasts; an eaten one isn't there at all.
        foreach (var c in colliders) c.enabled = !held && !gone;
        foreach (var r in renderers) r.enabled = !gone;

        if (!held)
            transform.SetPositionAndRotation(restPosition.Value, Quaternion.identity);
    }

    private PlayerInteractor holderInteractor;
    private ulong holderInteractorFor = NoHolder;

    private void LateUpdate()
    {
        if (!IsSpawned || !IsHeld) return;

        // Find the carrier through PlayerInfo.All, which every machine has. (SpawnManager's player
        // lookup only works on the server, so using it left other players' items stuck in place.)
        if (holderInteractor == null || holderInteractorFor != holder.Value)
        {
            holderInteractor = FindInteractor(holder.Value);
            holderInteractorFor = holder.Value;
        }
        if (holderInteractor == null) return;

        Transform anchor = holderInteractor.GetHandAnchor();
        transform.SetPositionAndRotation(anchor.position, anchor.rotation);
    }

    private static PlayerInteractor FindInteractor(ulong clientId)
    {
        foreach (var info in PlayerInfo.All)
            if (info.OwnerClientId == clientId)
                return info.GetComponent<PlayerInteractor>();
        return null;
    }

    // ---- Server-only ----

    public bool ServerPickup(ulong clientId)
    {
        if (!IsServer || IsHeld || eaten.Value) return false;
        flying = false;
        holder.Value = clientId;
        return true;
    }

    // ---- Throwing (server simulates the flight; clients just follow restPosition) ----
    private bool flying;
    private Vector3 flyVelocity;
    private static readonly RaycastHit[] flyHits = new RaycastHit[8];

    public void ServerThrow(Vector3 start, Vector3 velocity)
    {
        if (!IsServer) return;
        eaten.Value = false;
        restPosition.Value = start;
        holder.Value = NoHolder;
        flyVelocity = velocity;
        flying = true;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !flying || IsHeld) { if (IsServer && IsHeld) flying = false; return; }

        float dt = Time.fixedDeltaTime;
        Vector3 pos = restPosition.Value;
        flyVelocity += Physics.gravity * dt;
        Vector3 delta = flyVelocity * dt;
        float dist = delta.magnitude;

        if (dist > 0.0001f)
        {
            int n = Physics.SphereCastNonAlloc(pos, 0.1f, delta / dist, flyHits, dist, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; RaycastHit bestHit = default; bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = flyHits[i];
                if (h.distance <= 0f || h.collider.transform.IsChildOf(transform)) continue;       // own colliders / started inside
                if (h.collider.GetComponentInParent<PlayerInfo>() != null) continue;               // fly past players
                if (h.collider.GetComponentInParent<PickupItem>() != null) continue;
                if (h.distance < best) { best = h.distance; bestHit = h; found = true; }
            }
            if (found)
            {
                pos = bestHit.point + bestHit.normal * 0.12f;
                if (bestHit.normal.y > 0.6f) { flying = false; pos.y = Mathf.Max(pos.y, restHeight); }
                else flyVelocity = Vector3.Reflect(flyVelocity, bestHit.normal) * 0.3f;   // bounce off walls
            }
            else pos += delta;
        }

        if (pos.y <= restHeight) { pos.y = restHeight; flying = false; }
        restPosition.Value = pos;
    }

    public void ServerDrop(Vector3 position)
    {
        if (!IsServer) return;
        flying = false;
        eaten.Value = false;          // dropping or re-scattering always brings an eaten item back
        restPosition.Value = position;
        holder.Value = NoHolder;
    }

    // A demon swallows the item. Returns false if it can't (held or already eaten).
    public bool ServerEat()
    {
        if (!IsServer || IsHeld || eaten.Value) return false;
        eaten.Value = true;
        return true;
    }

    // The demon spits it back out at a new spot.
    public void ServerRegurgitate(Vector3 position)
    {
        if (!IsServer) return;
        restPosition.Value = position;
        eaten.Value = false;
    }

    // ---- Lookup ----

    public static PickupItem FindHeldBy(ulong clientId)
    {
        foreach (var item in All)
            if (item.IsHeld && item.holder.Value == clientId)
                return item;
        return null;
    }
}
