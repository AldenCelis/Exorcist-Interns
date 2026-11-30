using UnityEngine;

// Haunted-house background sound, all generated in code (no audio files):
//   - a low, slowly pulsing drone that loops quietly the whole time
//   - now and then a creak or knock somewhere around the listener, to keep players on edge
public class AmbientSound : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)] private float droneVolume = 0.35f;
    [SerializeField, Range(0f, 1f)] private float creakVolume = 0.6f;
    [SerializeField] private Vector2 secondsBetweenCreaks = new Vector2(12f, 30f);
    [SerializeField] private Vector2 creakDistance = new Vector2(6f, 14f);

    private AudioSource droneSource;
    private AudioClip creakClip;
    private AudioClip knockClip;
    private float nextCreak;

    private void Start()
    {
        droneSource = gameObject.AddComponent<AudioSource>();
        droneSource.clip = MakeDrone();
        droneSource.loop = true;
        droneSource.spatialBlend = 0f;          // plays "inside your head", not from a place
        droneSource.volume = droneVolume;
        droneSource.Play();

        creakClip = MakeCreak();
        knockClip = MakeKnock();
        nextCreak = Time.time + Random.Range(secondsBetweenCreaks.x, secondsBetweenCreaks.y);
    }

    private void Update()
    {
        if (Time.time < nextCreak) return;
        nextCreak = Time.time + Random.Range(secondsBetweenCreaks.x, secondsBetweenCreaks.y);

        var listener = Camera.main;
        if (listener == null) return;

        // Somewhere around the player, in a random direction.
        Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(creakDistance.x, creakDistance.y);
        Vector3 at = listener.transform.position + new Vector3(ring.x, 0f, ring.y);
        AudioSource.PlayClipAtPoint(Random.value < 0.7f ? creakClip : knockClip, at, creakVolume);
    }

    // Three low notes that fade in and out slowly. Every frequency completes a whole number of cycles
    // in the clip's length, so the loop has no click at the seam.
    private static AudioClip MakeDrone()
    {
        const int rate = 44100;
        const float seconds = 8f;
        int n = (int)(rate * seconds);
        var data = new float[n];

        float[] freqs = { 55f, 82.5f, 110.75f };                  // 440, 660 and 886 whole cycles in 8 seconds
        float[] amps = { 0.5f, 0.3f, 0.18f };

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float sample = 0f;
            for (int k = 0; k < freqs.Length; k++)
            {
                // each note swells at its own slow rate (also a whole number of cycles per loop)
                float swell = 0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * (k + 1) * t / seconds);
                sample += amps[k] * swell * Mathf.Sin(2f * Mathf.PI * freqs[k] * t);
            }
            data[i] = sample * 0.5f;
        }

        var clip = AudioClip.Create("AmbientDrone", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A slow wooden creak: a falling, wobbling tone with rough noise.
    private static AudioClip MakeCreak()
    {
        const int rate = 44100;
        const float seconds = 1.1f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        var rng = new System.Random(5);
        float phase = 0f, noise = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = 190f - 90f * t / seconds + 25f * Mathf.Sin(2f * Mathf.PI * 9f * t);
            phase += freq / rate;
            float saw = 2f * (phase - Mathf.Floor(phase)) - 1f;
            noise = Mathf.Lerp(noise, (float)(rng.NextDouble() * 2.0 - 1.0), 0.15f);
            float envelope = Mathf.Sin(Mathf.PI * t / seconds);
            data[i] = (saw * 0.35f + noise * 0.9f) * envelope * envelope * 0.5f;
        }

        var clip = AudioClip.Create("AmbientCreak", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A couple of dull knocks, like something moving in another room.
    private static AudioClip MakeKnock()
    {
        const int rate = 44100;
        const float seconds = 0.9f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        float[] hitTimes = { 0f, 0.28f };

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float sample = 0f;
            foreach (float start in hitTimes)
            {
                float local = t - start;
                if (local < 0f) continue;
                sample += Mathf.Sin(2f * Mathf.PI * 95f * local) * Mathf.Exp(-local * 22f);
            }
            data[i] = sample * 0.7f;
        }

        var clip = AudioClip.Create("AmbientKnock", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
