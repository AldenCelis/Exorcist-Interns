using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Local player input for items:
//   E = pick up, G = drop, right-click = throw, left-click = use the held item, F = activate something in the world.
// The client only sends where it is aiming. The server re-checks everything and does its own
// raycast, so a client can't grab things out of reach, hold two items, or fake a hit.
public class PlayerInteractor : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private Transform cameraPivot;
    [Tooltip("Hand position under the camera, used for the local player's own view.")]
    [SerializeField] private Transform handFirstPerson;
    [Tooltip("Hand position on the body, used when other players look at this player.")]
    [SerializeField] private Transform handBody;

    [Header("Settings")]
    [SerializeField] private float reach = 3f;
    [SerializeField] private float useReach = 4f;
    [SerializeField] private float dropDistance = 1.5f;
    [SerializeField] private float holdUseInterval = 0.1f;
    [SerializeField] private float throwSpeed = 10f;

    private float nextHoldUse;
    private PlayerHealth health;

    private bool Downed => health != null && health.IsDowned.Value;

    private void Awake() => health = GetComponent<PlayerHealth>();

    public Transform GetHandAnchor() => IsOwner ? handFirstPerson : handBody;

    public override void OnNetworkSpawn()
    {
        // Only the owner reads input; the RPC methods still work on every copy.
        if (!IsOwner) enabled = false;
    }

    public override void OnNetworkDespawn()
    {
        if (IsOwner) PickupPrompt.Hide();

        // If this player leaves while holding something, put it back on the ground.
        if (IsServer)
        {
            var held = PickupItem.FindHeldBy(OwnerClientId);
            if (held != null) held.ServerDrop(GroundPoint(transform.position, held));
        }
    }

    // ---- Local input ----

    private void Update()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (keyboard == null || cameraPivot == null || FirstPersonController.InputBlocked) return;

        // No item hints while downed or while an end screen (victory / game over) is up.
        var gm = GameManager.Instance;
        bool caseOver = gm != null && (gm.Phase.Value == GamePhase.Completed || gm.Phase.Value == GamePhase.Failed);
        if (Downed || caseOver)
        {
            PickupPrompt.Hide();
            return;
        }

        bool hasControl = Cursor.lockState == CursorLockMode.Locked;
        Vector3 origin = cameraPivot.position;
        Vector3 direction = cameraPivot.forward;

        var held = PickupItem.FindHeldBy(OwnerClientId);
        if (held != null)
        {
            var usable = held.Usable;
            string prompt = "G: drop " + held.DisplayName;
            if (usable != null) prompt += "   |   Click: " + usable.UseHint;
            PickupPrompt.Show(prompt);

            if (!hasControl) return;

            if (keyboard.gKey.wasPressedThisFrame)
            {
                RequestDropRpc();
            }
            else if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                RequestThrowRpc(origin, direction);
            }
            else if (usable != null && mouse != null)
            {
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    RequestUseRpc(origin, direction, true);
                    nextHoldUse = Time.time + holdUseInterval;
                }
                else if (usable.HoldToUse && mouse.leftButton.isPressed && Time.time >= nextHoldUse)
                {
                    RequestUseRpc(origin, direction, false);
                    nextHoldUse = Time.time + holdUseInterval;
                }
            }
            return;
        }

        PickupItem pickup = null;
        IActivatable activatable = null;
        if (Physics.Raycast(origin, direction, out RaycastHit hit, reach, ~0, QueryTriggerInteraction.Ignore))
        {
            var item = hit.collider.GetComponentInParent<PickupItem>();
            if (item != null && !item.IsHeld) pickup = item;

            var act = hit.collider.GetComponentInParent<IActivatable>();
            if (act != null && act.CanActivate) activatable = act;
        }

        if (pickup == null && activatable == null)
        {
            PickupPrompt.Hide();
            return;
        }

        string hint = "";
        if (pickup != null) hint = "E: pick up " + pickup.DisplayName;
        if (activatable != null)
            hint += (hint.Length > 0 ? "   |   " : "") + "F: " + activatable.ActivatePrompt;
        PickupPrompt.Show(hint);

        if (!hasControl) return;
        if (pickup != null && keyboard.eKey.wasPressedThisFrame) RequestPickupRpc(pickup.NetworkObject);
        if (activatable != null && keyboard.fKey.wasPressedThisFrame) RequestActivateRpc(origin, direction);
    }

    // ---- Requests (run on the server) ----

    [Rpc(SendTo.Server)]
    private void RequestPickupRpc(NetworkObjectReference itemReference, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (sender != OwnerClientId || Downed) return;               // only the owner may ask, and not while downed
        if (!itemReference.TryGet(out NetworkObject itemObject)) return;

        var item = itemObject.GetComponent<PickupItem>();
        if (item == null || item.IsHeld) return;                     // already taken
        if (PickupItem.FindHeldBy(sender) != null) return;           // hands full
        if (Vector3.Distance(transform.position, item.transform.position) > reach + 2f) return; // too far

        item.ServerPickup(sender);
    }

    [Rpc(SendTo.Server)]
    private void RequestDropRpc(RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (sender != OwnerClientId) return;

        var item = PickupItem.FindHeldBy(sender);
        if (item == null) return;

        Vector3 spot = transform.position + transform.forward * dropDistance;
        item.ServerDrop(GroundPoint(spot, item));
    }

    [Rpc(SendTo.Server)]
    private void RequestThrowRpc(Vector3 origin, Vector3 direction, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        var item = PickupItem.FindHeldBy(OwnerClientId);
        if (item == null) return;
        if (!ValidAim(origin, ref direction)) return;

        Vector3 start = origin + direction * 0.6f;
        item.ServerThrow(start, direction * throwSpeed + Vector3.up * 2f);
    }

    [Rpc(SendTo.Server)]
    private void RequestUseRpc(Vector3 origin, Vector3 direction, bool newPress, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        var item = PickupItem.FindHeldBy(OwnerClientId);
        if (item == null || item.Usable == null) return;
        if (!ValidAim(origin, ref direction)) return;

        bool hasHit = Physics.Raycast(origin, direction, out RaycastHit hit, useReach, ~0, QueryTriggerInteraction.Ignore);
        item.Usable.ServerUse(new UseContext
        {
            user = this,
            origin = origin,
            direction = direction,
            newPress = newPress,
            hasHit = hasHit,
            hit = hit
        });
    }

    [Rpc(SendTo.Server)]
    private void RequestActivateRpc(Vector3 origin, Vector3 direction, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (!ValidAim(origin, ref direction)) return;

        if (!Physics.Raycast(origin, direction, out RaycastHit hit, reach + 0.5f, ~0, QueryTriggerInteraction.Ignore))
            return;

        var target = hit.collider.GetComponentInParent<IActivatable>();
        if (target != null && target.CanActivate) target.ServerActivate(this);
    }

    // A short message for this player only ("Candle placed.").
    [Rpc(SendTo.Owner)]
    public void ShowMessageRpc(string message)
    {
        PickupPrompt.Flash(message);
    }

    // The aim must start near the player and point somewhere sensible.
    private bool ValidAim(Vector3 origin, ref Vector3 direction)
    {
        if (Downed) return false;
        if (float.IsNaN(origin.x + origin.y + origin.z + direction.x + direction.y + direction.z)) return false;
        if ((origin - transform.position).sqrMagnitude > 9f) return false;
        if (direction.sqrMagnitude < 0.5f) return false;
        direction.Normalize();
        return true;
    }

    private Vector3 GroundPoint(Vector3 position, PickupItem item)
    {
        return new Vector3(position.x, item.RestHeight, position.z);
    }
}
