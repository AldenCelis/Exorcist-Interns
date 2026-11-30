using Unity.Netcode;
using UnityEngine;

// Incense: click to set it down on the floor, then press F at it to light it.
// It smoulders for a while, or until someone picks it up or snuffs it with F.
public class IncenseItem : UsableItem, IActivatable
{
    [SerializeField] private float burnSeconds = 60f;
    [SerializeField] private Renderer emberRenderer;
    [SerializeField] private Material emberDark;
    [SerializeField] private Material emberLit;
    [SerializeField] private ParticleSystem smoke;
    [SerializeField] private Light glow;

    private readonly NetworkVariable<bool> lit = new NetworkVariable<bool>();
    private double litUntil;

    public bool IsLit => lit.Value;

    public override string UseHint => "set it down on the floor";
    public string ActivatePrompt => lit.Value ? "snuff out the incense" : "light the incense";
    public bool CanActivate => !Pickup.IsHeld;

    public override void OnNetworkSpawn()
    {
        lit.OnValueChanged += (previous, current) => ApplyVisuals();
        ApplyVisuals();
    }

    private void Update()
    {
        if (!IsServer || !lit.Value) return;
        if (Pickup.IsHeld || Pickup.IsEaten || NetworkManager.ServerTime.Time >= litUntil)
            lit.Value = false;
    }

    public override void ServerUse(UseContext ctx)
    {
        if (!ctx.newPress) return;

        if (!ctx.hasHit || ctx.hit.normal.y < 0.7f)
        {
            ctx.user.ShowMessageRpc("Set the incense down on the floor.");
            return;
        }

        Vector3 p = ctx.hit.point;
        Pickup.ServerDrop(new Vector3(p.x, p.y + Pickup.RestHeight, p.z));
        ctx.user.ShowMessageRpc("Incense placed. Press F to light it.");
    }

    public void ServerActivate(PlayerInteractor user)
    {
        if (Pickup.IsHeld) return;

        if (lit.Value)
        {
            lit.Value = false;
        }
        else
        {
            litUntil = NetworkManager.ServerTime.Time + burnSeconds;
            lit.Value = true;
        }
    }

    public override void ServerReset()
    {
        lit.Value = false;
    }

    private void ApplyVisuals()
    {
        bool on = lit.Value;
        if (emberRenderer != null) emberRenderer.sharedMaterial = on ? emberLit : emberDark;
        if (glow != null) glow.enabled = on;
        if (smoke != null)
        {
            if (on) smoke.Play();
            else smoke.Stop();
        }
    }
}
