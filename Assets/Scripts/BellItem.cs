using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

// Bell: click to ring it anywhere. Everyone nearby hears it, and the server raises
// a static event so rituals and demons can react to a ring later.
public class BellItem : UsableItem
{
    // Server-side: (which bell, where it rang). Hook ritual steps / demon behavior here.
    public static event Action<BellItem, Vector3> ServerRung;

    [SerializeField] private Transform visual;
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private float cooldown = 1.5f;

    private static AudioClip bellClip;
    private double nextRing;
    private Coroutine swing;

    public override string UseHint => "ring the bell";

    private void Awake()
    {
        if (bellClip == null) bellClip = MakeBellClip();
    }

    public override void ServerUse(UseContext ctx)
    {
        if (!ctx.newPress) return;
        if (NetworkManager.ServerTime.Time < nextRing) return;

        nextRing = NetworkManager.ServerTime.Time + cooldown;
        RingRpc();
        ServerRung?.Invoke(this, transform.position);
    }

    [Rpc(SendTo.Everyone)]
    private void RingRpc()
    {
        if (audioSource != null) audioSource.PlayOneShot(bellClip);
        if (swing != null) StopCoroutine(swing);
        swing = StartCoroutine(Swing());
    }

    private IEnumerator Swing()
    {
        if (visual == null) yield break;
        for (float t = 0f; t < 1.5f; t += Time.deltaTime)
        {
            float angle = 25f * Mathf.Sin(t * 22f) * Mathf.Exp(-t * 3f);
            visual.localRotation = Quaternion.Euler(0f, 0f, angle);
            yield return null;
        }
        visual.localRotation = Quaternion.identity;
    }

    // A simple bell tone built from a few decaying partials, so no audio asset is needed.
    private static AudioClip MakeBellClip()
    {
        const int rate = 44100;
        const float seconds = 2.5f;
        int n = (int)(rate * seconds);
        var data = new float[n];

        float[] freqs = { 880f, 1478f, 2216f, 3160f };
        float[] amps = { 1f, 0.6f, 0.35f, 0.2f };
        float[] decays = { 2.0f, 2.8f, 4.0f, 5.5f };

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float sample = 0f;
            for (int k = 0; k < freqs.Length; k++)
                sample += amps[k] * Mathf.Sin(2f * Mathf.PI * freqs[k] * t) * Mathf.Exp(-t * decays[k]);

            float attack = Mathf.Clamp01(t / 0.003f);
            data[i] = sample * attack * 0.3f;
        }

        var clip = AudioClip.Create("Bell", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
