using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

// Common base for every demon. For now it just reacts to holy water; each demon's
// own behavior (the Glutton eating items, etc.) will be added on top of this.
public class Demon : NetworkBehaviour
{
    // Server-side: a splash landed on a demon. The ritual listens to this.
    public static event Action<Demon, ulong> ServerHit;

    [SerializeField] private Renderer body;

    private readonly NetworkVariable<int> holyWaterHits = new NetworkVariable<int>();
    public int HolyWaterHits => holyWaterHits.Value;

    // Server: someone's splash landed on this demon.
    public void ServerHolyWater(ulong byClient)
    {
        holyWaterHits.Value++;
        FlashRpc();
        ServerHit?.Invoke(this, byClient);
    }

    [Rpc(SendTo.Everyone)]
    private void FlashRpc()
    {
        StartCoroutine(Flash());
    }

    private IEnumerator Flash()
    {
        if (body == null) yield break;
        Material m = body.material;           // instance copy, so the shared asset is untouched
        Color original = m.GetColor("_BaseColor");
        m.SetColor("_BaseColor", new Color(0.6f, 0.9f, 1f));
        yield return new WaitForSeconds(0.25f);
        m.SetColor("_BaseColor", original);
    }
}
