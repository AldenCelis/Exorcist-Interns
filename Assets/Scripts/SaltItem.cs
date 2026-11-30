using Unity.Netcode;
using UnityEngine;

// Salt shaker: hold click while aiming at the floor to pour a line of salt.
// Limited supply, so players have to plan their circles.
public class SaltItem : UsableItem
{
    [SerializeField] private int startCharges = 80;
    [SerializeField] private float spacing = 0.2f;

    private readonly NetworkVariable<int> charges = new NetworkVariable<int>();
    private Vector3 lastMark;
    private bool hasLastMark;

    public override string UseHint => charges.Value > 0
        ? $"hold to pour salt ({charges.Value} left)"
        : "empty";

    public override bool HoldToUse => true;

    public override void OnNetworkSpawn()
    {
        if (IsServer) charges.Value = startCharges;
    }

    public override void ServerReset()
    {
        charges.Value = startCharges;
        hasLastMark = false;
    }

    public override void ServerUse(UseContext ctx)
    {
        if (charges.Value <= 0)
        {
            if (ctx.newPress) ctx.user.ShowMessageRpc("The salt shaker is empty.");
            return;
        }

        if (!ctx.hasHit || ctx.hit.normal.y < 0.7f)
        {
            if (ctx.newPress) ctx.user.ShowMessageRpc("Pour the salt onto the floor.");
            return;
        }

        if (SaltCanvas.Instance == null) return;

        Vector3 point = ctx.hit.point;
        if (hasLastMark && (point - lastMark).sqrMagnitude < spacing * spacing) return;

        SaltCanvas.Instance.ServerAddMark(point);
        lastMark = point;
        hasLastMark = true;
        charges.Value--;
    }
}
