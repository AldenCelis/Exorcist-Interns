using Unity.Netcode;
using UnityEngine;

// What the server knows about a "use" click: who clicked, where they were aiming,
// and what the server's own raycast found. Items never trust a client-supplied hit.
public struct UseContext
{
    public PlayerInteractor user;
    public Vector3 origin;
    public Vector3 direction;
    public bool newPress;     // false for the repeats sent while a hold-to-use button stays down
    public bool hasHit;
    public RaycastHit hit;
}

// Something in the world a player can trigger with F (e.g. lighting placed incense).
public interface IActivatable
{
    string ActivatePrompt { get; }
    bool CanActivate { get; }
    void ServerActivate(PlayerInteractor user);
}

// Base for ritual items. A UsableItem sits next to a PickupItem and defines what
// left-click does while the item is in a player's hand.
[RequireComponent(typeof(PickupItem))]
public abstract class UsableItem : NetworkBehaviour
{
    private PickupItem pickup;
    public PickupItem Pickup
    {
        get
        {
            if (pickup == null) pickup = GetComponent<PickupItem>();
            return pickup;
        }
    }

    // Short verb phrase for the on-screen hint, e.g. "ring the bell".
    public abstract string UseHint { get; }

    // True if holding the mouse button keeps using it (salt).
    public virtual bool HoldToUse => false;

    // Runs on the server only.
    public abstract void ServerUse(UseContext ctx);

    // Server: put back to a fresh state when a case starts or ends.
    public virtual void ServerReset() { }
}
