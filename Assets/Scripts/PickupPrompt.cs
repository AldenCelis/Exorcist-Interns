using UnityEngine;
using UnityEngine.UI;

// On-screen hint such as "E: pick up Candle". Lives on a Text in the scene canvas;
// the player calls the static Show/Hide/Flash so the player prefab doesn't need
// a reference to anything in the scene.
[RequireComponent(typeof(Text))]
public class PickupPrompt : MonoBehaviour
{
    // Set to true to bring the on-screen pickup hints and feedback messages back.
    public static bool Enabled = false;

    private static PickupPrompt instance;
    private Text label;
    private float flashUntil;

    private void Awake()
    {
        instance = this;
        label = GetComponent<Text>();
        label.text = "";
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // Normal hint; ignored while a short message is on screen.
    public static void Show(string message)
    {
        if (!Enabled || instance == null || Time.time < instance.flashUntil) return;
        instance.label.text = message;
    }

    public static void Hide()
    {
        if (instance == null || Time.time < instance.flashUntil) return;
        instance.label.text = "";
    }

    // Short feedback such as "Candle placed." that holds for a moment.
    public static void Flash(string message, float seconds = 2f)
    {
        if (!Enabled || instance == null) return;
        instance.label.text = message;
        instance.flashUntil = Time.time + seconds;
    }
}
