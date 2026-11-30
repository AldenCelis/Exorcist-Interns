using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Full-screen "RITUAL COMPLETE" shown to everyone when the last ritual step is done and the demon is banished.
// It fades in, summarises how the team did, and lets the host return to the Van.
public class VictoryUI : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private CanvasGroup fade;
    [SerializeField] private RectTransform title;
    [SerializeField] private Text subtitleText;
    [SerializeField] private Text statsText;
    [SerializeField] private Text ratingText;
    [SerializeField] private Button returnButton;
    [SerializeField] private Text waitingText;
    [Tooltip("Seconds for the screen to fade in.")]
    [SerializeField] private float fadeSeconds = 1.6f;

    private bool wasShowing;
    private float shownAt;
    private int lastTextKey = int.MinValue;

    private void Start()
    {
        returnButton.onClick.AddListener(() => GameManager.Instance?.RequestReturnToVanRpc());
        panel.SetActive(false);
    }

    private void Update()
    {
        var nm = NetworkManager.Singleton;
        var gm = GameManager.Instance;
        bool showing = nm != null && nm.IsListening && gm != null && gm.IsSpawned
                       && gm.Phase.Value == GamePhase.Completed;

        if (showing && !wasShowing)
        {
            shownAt = Time.unscaledTime;
            // Free the mouse so the host can click the button.
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        wasShowing = showing;

        panel.SetActive(showing);
        if (!showing) return;

        float t = Time.unscaledTime - shownAt;
        fade.alpha = Mathf.Clamp01(t / fadeSeconds);
        title.localScale = Vector3.one * Mathf.SmoothStep(1.35f, 1f, Mathf.Clamp01(t / 0.8f));

        CountPlayers(out int inCase, out int standing);

        // Rebuild the text only when what it shows changes.
        var rm = RitualManager.Instance;
        int key = System.HashCode.Combine(Mathf.FloorToInt((float)gm.CaseSeconds), gm.DemonName.Value.GetHashCode(),
            inCase, standing, rm != null && rm.IsSpawned ? rm.Rage.Value : 0);
        if (key != lastTextKey)
        {
            lastTextKey = key;
            string demon = gm.DemonName.Value.ToString();
            subtitleText.text = demon.Length > 0 ? $"{demon} is banished." : "The haunting is over.";
            statsText.text = BuildStats(gm, inCase, standing);
            ratingText.text = Rating(inCase, standing);
        }

        bool isHost = nm.IsHost;
        bool ready = t > fadeSeconds * 0.75f;
        returnButton.gameObject.SetActive(isHost && ready);
        waitingText.gameObject.SetActive(!isHost && ready);

        if (isHost && ready && Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame)
            GameManager.Instance?.RequestReturnToVanRpc();
    }

    private static void CountPlayers(out int inCase, out int standing)
    {
        inCase = 0;
        standing = 0;
        foreach (var p in PlayerHealth.All)
        {
            if (!p.InCase.Value) continue;
            inCase++;
            if (!p.IsDowned.Value) standing++;
        }
    }

    private static string BuildStats(GameManager gm, int inCase, int standing)
    {
        var sb = new StringBuilder();

        var rm = RitualManager.Instance;
        if (rm != null && rm.IsSpawned && rm.StepCount.Value > 0)
        {
            sb.AppendLine($"Ritual steps completed:  {Mathf.Min(rm.CurrentStep.Value, rm.StepCount.Value)} / {rm.StepCount.Value}");
            sb.AppendLine($"Rage:  {rm.Rage.Value}%");
        }

        sb.AppendLine($"Interns still standing:  {standing} / {inCase}");

        int seconds = Mathf.FloorToInt((float)gm.CaseSeconds);
        sb.Append($"Time on the case:  {seconds / 60}:{seconds % 60:00}");
        return sb.ToString();
    }

    // A silly performance grade, based on how clean the win was.
    private static string Rating(int inCase, int standing)
    {
        var rm = RitualManager.Instance;
        int rage = rm != null && rm.IsSpawned ? rm.Rage.Value : 0;
        bool nobodyDown = standing >= inCase;

        if (nobodyDown && rage <= 20) return "Rating: Exemplary interns. Suspiciously so.";
        if (nobodyDown) return "Rating: Everyone survived. Mostly by accident.";
        return "Rating: Case closed. HR will be in touch.";
    }
}
