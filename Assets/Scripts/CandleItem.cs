using UnityEngine;

// Candle: click while aiming at a marked ritual circle to set it there.
// Anywhere else it just refuses. Pick it up again with E to move it.
public class CandleItem : UsableItem
{
    public override string UseHint => "place on a marked circle";

    public override void ServerUse(UseContext ctx)
    {
        if (!ctx.newPress) return;

        if (!ctx.hasHit)
        {
            ctx.user.ShowMessageRpc("Aim at a marked circle on the floor.");
            return;
        }

        var spot = PlacementSpot.FindNear(ctx.hit.point);
        if (spot == null)
        {
            ctx.user.ShowMessageRpc("Candles only go on the marked circles.");
            return;
        }
        if (spot.IsOccupied)
        {
            ctx.user.ShowMessageRpc("There is already a candle there.");
            return;
        }

        Vector3 p = spot.transform.position;
        Pickup.ServerDrop(new Vector3(p.x, p.y + Pickup.RestHeight, p.z));
        ctx.user.ShowMessageRpc("Candle placed.");
    }
}
