using UnityEngine;

// Frame-rate settings applied once when the game starts.
// Without a cap the game runs flat out, which heats up weak laptops until they throttle and get slower.
// Lower TargetFrameRate (for example 30 or 45) for very slow devices.
public static class PerformanceSettings
{
    public const int TargetFrameRate = 60;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Apply()
    {
        QualitySettings.vSyncCount = 0;   // the cap below decides the rate, instead of the display's refresh
        Application.targetFrameRate = TargetFrameRate;
    }
}
