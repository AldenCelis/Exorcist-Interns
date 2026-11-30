using System.Collections.Generic;
using UnityEngine;

// Builds a random ritual with exactly as many steps as there are players (one page each).
// Every ritual it can produce is completable, because:
//   - it only uses things that always exist (3 candles + circles, salt, incense, bell, holy water),
//   - amounts stay inside what the supplies allow (salt <= 35 of 80, splashes <= 3 of 4),
//   - orders that can't work are never produced (salt before incense, demon splash last).
// Freshness comes from which steps appear, their order, amounts, which circle, and phrasing.
public static class RitualGenerator
{
    public const int CandleCircles = 3;
    public const int MaxSteps = 8;   // 7 optional steps + the final splash
    private static readonly byte[] SaltAmounts = { 15, 25, 35 };

    // How many steps a ritual gets for a given number of players.
    public static int StepsForPlayers(int players) => Mathf.Clamp(players, 1, MaxSteps);

    public static List<RitualStep> Generate(int players)
    {
        int stepCount = StepsForPlayers(players);

        // Every optional step the ritual could include.
        var slots = new List<RitualStep>();
        for (int circle = 0; circle < CandleCircles; circle++)
            slots.Add(new RitualStep { type = StepType.PlaceCandle, amount = (byte)circle });
        slots.Add(new RitualStep { type = StepType.PourSalt, amount = SaltAmounts[Random.Range(0, SaltAmounts.Length)] });
        slots.Add(new RitualStep { type = StepType.LightIncense });
        slots.Add(new RitualStep { type = StepType.RingBell, amount = (byte)Random.Range(1, 4) });
        slots.Add(new RitualStep { type = StepType.RingBell, amount = (byte)Random.Range(1, 4) });

        Shuffle(slots);
        int keep = stepCount - 1;                         // the final splash is the last step
        slots.RemoveRange(keep, slots.Count - keep);

        // Incense goes inside the salt circle, so the salt must come first.
        int salt = IndexOf(slots, StepType.PourSalt);
        int incense = IndexOf(slots, StepType.LightIncense);
        if (salt >= 0 && incense >= 0 && salt > incense)
            (slots[salt], slots[incense]) = (slots[incense], slots[salt]);

        // The demon only exists later, so splashing it is always the final step.
        slots.Add(new RitualStep { type = StepType.SplashDemon, amount = (byte)Random.Range(1, 4) });

        for (int i = 0; i < slots.Count; i++)
        {
            RitualStep s = slots[i];
            s.number = (byte)(i + 1);
            s.total = (byte)slots.Count;
            s.variant = (byte)Random.Range(0, 255);
            s.note = Random.value < 0.6f ? (byte)Random.Range(0, 255) : (byte)255;
            slots[i] = s;
        }
        return slots;
    }

    private static int IndexOf(List<RitualStep> steps, StepType type)
    {
        for (int i = 0; i < steps.Count; i++)
            if (steps[i].type == type) return i;
        return -1;
    }

    private static void Shuffle(List<RitualStep> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
