using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Full-screen "GAME OVER" shown to everyone when every player in the case is down.
// It fades in over the scene, summarises how the case went, and lets the host return to the Van.
public class GameOverUI : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private CanvasGroup fade;
    [SerializeField] private RectTransform title;
    [SerializeField] private Text subtitleText;
    [SerializeField] private Text statsText;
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
                       && gm.Phase.Value == GamePhase.Failed;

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

        // The title slams in slightly oversized and settles.
        float settle = Mathf.SmoothStep(1.35f, 1f, Mathf.Clamp01(t / 0.8f));
        title.localScale = Vector3.one * settle;

        // Rebuild the text only when what it shows changes (it hardly ever does on this screen).
        int seconds = Mathf.FloorToInt((float)gm.CaseSeconds);
        var rm = RitualManager.Instance;
        int key = System.HashCode.Combine(seconds, gm.DemonName.Value.GetHashCode(),
            rm != null && rm.IsSpawned ? rm.CurrentStep.Value : 0, rm != null && rm.IsSpawned ? rm.Rage.Value : 0);
        if (key != lastTextKey)
        {
            lastTextKey = key;
            subtitleText.text = DemonLine(gm);
            statsText.text = BuildStats(gm);
        }

        bool isHost = nm.IsHost;
        bool ready = t > fadeSeconds * 0.75f;
        returnButton.gameObject.SetActive(isHost && ready);
        waitingText.gameObject.SetActive(!isHost && ready);

        if (isHost && ready && Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame)
            GameManager.Instance?.RequestReturnToVanRpc();
    }

    private static string DemonLine(GameManager gm)
    {
        string demon = gm.DemonName.Value.ToString();
        return demon.Length > 0 ? $"{demon} got everyone." : "Everyone was taken.";
    }

    private static string BuildStats(GameManager gm)
    {
        var sb = new StringBuilder();

        var rm = RitualManager.Instance;
        if (rm != null && rm.IsSpawned && rm.StepCount.Value > 0)
        {
            int done = Mathf.Min(rm.CurrentStep.Value, rm.StepCount.Value);
            sb.AppendLine($"Ritual steps completed:  {done} / {rm.StepCount.Value}");
            sb.AppendLine($"Rage:  {rm.Rage.Value}%");
        }

        int seconds = Mathf.FloorToInt((float)gm.CaseSeconds);
        sb.Append($"Time on the case:  {seconds / 60}:{seconds % 60:00}");
        return sb.ToString();
    }
}
