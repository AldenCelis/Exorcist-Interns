using System;
using UnityEngine;

// All the wording for generated book pages. Edit or add lines here to change what pages say:
// each step type has several phrasings, and one is picked per page. In the text:
//   {circle} = colour of the candle circle   {n} = a number   {times} = "once" / "twice" / "3 times"
[CreateAssetMenu(menuName = "Exorcist Interns/Ritual Text Bank", fileName = "RitualTextBank")]
public class RitualTextBank : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        public StepType type;
        [TextArea(2, 4)] public string[] templates;
        [Tooltip("Optional drawing shown under the text for this kind of step.")]
        public Sprite illustration;
    }

    public Entry[] entries;
    [TextArea(2, 4)] public string[] marginNotes;
    public string[] circleNames = { "red", "blue", "green" };
    public Color[] paperColors =
    {
        new Color(0.93f, 0.87f, 0.72f), new Color(0.88f, 0.92f, 0.78f), new Color(0.92f, 0.80f, 0.78f),
        new Color(0.80f, 0.86f, 0.93f), new Color(0.86f, 0.80f, 0.92f), new Color(0.95f, 0.90f, 0.62f)
    };

    public Entry Find(StepType type)
    {
        if (entries == null) return null;
        foreach (var e in entries) if (e.type == type) return e;
        return null;
    }

    public string Body(RitualStep step)
    {
        var entry = Find(step.type);
        if (entry == null || entry.templates == null || entry.templates.Length == 0)
            return step.type.ToString();

        string text = entry.templates[step.variant % entry.templates.Length];
        return text.Replace("{circle}", CircleName(step.amount))
                   .Replace("{n}", step.amount.ToString())
                   .Replace("{times}", Times(step.amount));
    }

    public string Note(RitualStep step)
    {
        if (step.note == 255 || marginNotes == null || marginNotes.Length == 0) return "";
        return marginNotes[step.note % marginNotes.Length];
    }

    public Color Paper(RitualStep step)
    {
        if (paperColors == null || paperColors.Length == 0) return new Color(0.93f, 0.87f, 0.72f);
        return paperColors[(step.number + step.variant) % paperColors.Length];
    }

    private string CircleName(int id)
    {
        return circleNames != null && id >= 0 && id < circleNames.Length ? circleNames[id] : "?";
    }

    private static string Times(int n)
    {
        return n == 1 ? "once" : n == 2 ? "twice" : n + " times";
    }
}
