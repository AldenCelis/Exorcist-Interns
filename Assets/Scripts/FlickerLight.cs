using UnityEngine;

// Makes a light waver like a dying bulb or a candle, with the odd brief dropout. Purely cosmetic.
[RequireComponent(typeof(Light))]
public class FlickerLight : MonoBehaviour
{
    [SerializeField] private float flickerSpeed = 7f;
    [Tooltip("How far the brightness dips during a normal flicker (0 = steady, 1 = fully off).")]
    [SerializeField, Range(0f, 1f)] private float depth = 0.35f;
    [Tooltip("Chance-like setting for brief dropouts. 0 = never, higher = more often.")]
    [SerializeField, Range(0f, 1f)] private float dropouts = 0.25f;

    private Light lamp;
    private float baseIntensity;
    private float seed;

    private void Awake()
    {
        lamp = GetComponent<Light>();
        baseIntensity = lamp.intensity;
        seed = Random.value * 100f;
    }

    private void Update()
    {
        float n = Mathf.PerlinNoise(Time.time * flickerSpeed, seed);
        float level = 1f - depth * (1f - n);

        // Now and then the light drops almost out for a moment.
        if (dropouts > 0f && Mathf.PerlinNoise(Time.time * 0.5f, seed + 50f) > 1f - dropouts * 0.3f)
            level *= 0.1f;

        lamp.intensity = baseIntensity * level;
    }
}
