using Unity.Netcode;
using UnityEngine;

// Holy water: click to splash where you're aiming. A splash that lands on a demon
// counts as a hit. The bottle holds a few splashes.
public class HolyWaterItem : UsableItem
{
    [SerializeField] private int startCharges = 4;
    [SerializeField] private float splashRange = 4f;
    [SerializeField] private float hitRadius = 1.2f;
    [SerializeField] private ParticleSystem splashFx;

    private readonly NetworkVariable<int> charges = new NetworkVariable<int>();

    public override string UseHint => charges.Value > 0
        ? $"splash holy water ({charges.Value} left)"
        : "empty";

    private void Awake()
    {
        // Detach so the splash stays where it landed instead of following the bottle.
        if (splashFx != null) splashFx.transform.SetParent(null);
    }

    public override void OnDestroy()
    {
        if (splashFx != null) Destroy(splashFx.gameObject);
        base.OnDestroy();
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer) charges.Value = startCharges;
    }

    public override void ServerReset()
    {
        charges.Value = startCharges;
    }

    public override void ServerUse(UseContext ctx)
    {
        if (!ctx.newPress) return;

        if (charges.Value <= 0)
        {
            ctx.user.ShowMessageRpc("The bottle is empty.");
            return;
        }

        Vector3 point = ctx.hasHit ? ctx.hit.point : ctx.origin + ctx.direction * splashRange;
        charges.Value--;
        SplashRpc(point);

        bool hitDemon = false;
        foreach (var c in Physics.OverlapSphere(point, hitRadius, ~0, QueryTriggerInteraction.Ignore))
        {
            var demon = c.GetComponentInParent<Demon>();
            if (demon == null) continue;
            demon.ServerHolyWater(ctx.user.OwnerClientId);
            hitDemon = true;
            break;
        }

        ctx.user.ShowMessageRpc(hitDemon ? "The demon recoils!" : "Splash!");
    }

    [Rpc(SendTo.Everyone)]
    private void SplashRpc(Vector3 point)
    {
        if (splashFx == null) return;
        splashFx.transform.position = point;
        splashFx.Play();
    }
}
