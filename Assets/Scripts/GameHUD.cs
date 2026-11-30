using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Lobby list + Start button while in the Van, then the timer / demon banner during a case,
// plus the player's health, a red flash when hit, and the "you are down" message.
public class GameHUD : MonoBehaviour
{
    [Header("Lobby panel (Van)")]
    [SerializeField] private GameObject lobbyPanel;
    [SerializeField] private Text playersText;
    [SerializeField] private Button startButton;
    [SerializeField] private Text startHint;

    [Header("In-case HUD")]
    [SerializeField] private Text bannerText;
    [SerializeField] private Button returnToVanButton;

    [Header("Crosshair")]
    [SerializeField] private GameObject crosshair;

    [Header("Health")]
    [Tooltip("The whole bar (background + fill). Shown only during a case.")]
    [SerializeField] private GameObject healthBar;
    [Tooltip("The red part. Its right edge is moved to match the player's health.")]
    [SerializeField] private RectTransform healthFill;
    [Tooltip("Yellow sprint-energy bar (background + fill).")]
    [SerializeField] private GameObject energyBar;
    [SerializeField] private RectTransform energyFill;
    [SerializeField] private Image damageFlash;
    [SerializeField] private Text downedText;

    private float flashAlpha;

    private void Start()
    {
        startButton.onClick.AddListener(RequestStart);
        returnToVanButton.onClick.AddListener(RequestReturn);
        PlayerHealth.LocalHurt += OnLocalHurt;
    }

    private void OnDestroy()
    {
        PlayerHealth.LocalHurt -= OnLocalHurt;
    }

    private void OnLocalHurt() => flashAlpha = 0.55f;

    private void Update()
    {
        var nm = NetworkManager.Singleton;
        var gm = GameManager.Instance;
        bool online = nm != null && nm.IsListening && gm != null && gm.IsSpawned;

        // On game over or victory the end screen takes the whole screen, so the in-case HUD steps aside.
        bool inCase = online && gm.Phase.Value != GamePhase.Lobby
                      && gm.Phase.Value != GamePhase.Failed && gm.Phase.Value != GamePhase.Completed;

        lobbyPanel.SetActive(online && gm.Phase.Value == GamePhase.Lobby);
        bannerText.gameObject.SetActive(false);   // top-of-screen banner is switched off on purpose (no hints, no "has appeared")
        returnToVanButton.gameObject.SetActive(inCase && nm.IsHost);
        if (crosshair != null)
        {
            var self = PlayerHealth.Local;
            crosshair.SetActive(inCase && self != null && self.InCase.Value && !self.IsDowned.Value);
        }
        UpdateHealthHud(inCase);
        if (!online) return;

        bool isHost = nm.IsHost;

        switch (gm.Phase.Value)
        {
            case GamePhase.Lobby:
                // Rebuild the player list only when someone joins, leaves or gets their name.
                int listKey = PlayerInfo.All.Count;
                foreach (var p in PlayerInfo.All) listKey = System.HashCode.Combine(listKey, p.OwnerClientId, p.NameHash);
                if (listKey != lastListKey)
                {
                    lastListKey = listKey;
                    playersText.text = BuildPlayerList();
                }
                startButton.gameObject.SetActive(isHost);
                startHint.text = isHost
                    ? "Press ENTER or click Start Case (ESC frees the mouse)"
                    : "Waiting for the host to start the case...";

                if (isHost && Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame)
                    RequestStart();
                break;

            // The banner text only changes when the ritual progress changes, so skip rebuilding the
            // string on every other frame. There is deliberately no countdown: players aren't told
            // when the Glutton will arrive.
            case GamePhase.Exploring:
                int exploreKey = System.HashCode.Combine(1, RitualKey());
                if (exploreKey != lastBannerKey)
                {
                    lastBannerKey = exploreKey;
                    bannerText.text = $"Search the house for supplies\n{RitualLine()}";
                }
                break;

            case GamePhase.DemonActive:
                int demonKey = System.HashCode.Combine(2, gm.DemonName.Value.GetHashCode(), RitualKey());
                if (demonKey != lastBannerKey)
                {
                    lastBannerKey = demonKey;
                    bannerText.text = $"{gm.DemonName.Value} has appeared!\n{RitualLine()}";
                }
                break;

            case GamePhase.Completed:   // shown by VictoryUI
            case GamePhase.Failed:      // shown by GameOverUI
                break;
        }
    }

    private bool warnedMissingHealthUi;
    private int lastBannerKey = int.MinValue;
    private int lastHealthKey = int.MinValue;
    private float displayedHealth = 1f;   // 0..1, what the red bar is currently showing
    private int lastListKey = int.MinValue;

    private void UpdateHealthHud(bool inCasePhase)
    {
        // The health UI was added later than the rest of the HUD. If this copy of the scene doesn't
        // have it (an out-of-date scene or build), skip it quietly instead of erroring every frame.
        if (healthBar == null || healthFill == null || downedText == null || damageFlash == null)
        {
            if (!warnedMissingHealthUi)
            {
                warnedMissingHealthUi = true;
                Debug.LogWarning("GameHUD is missing its health UI (HealthBar / DownedText / DamageFlash). " +
                                 "This copy of the scene is older than the scripts. Re-save the scene in the Editor and rebuild.");
            }
            return;
        }

        var health = PlayerHealth.Local;
        bool show = inCasePhase && health != null && health.InCase.Value;

        healthBar.SetActive(show);
        if (energyBar != null) energyBar.SetActive(show);
        downedText.gameObject.SetActive(show && health.IsDowned.Value);

        // Red flash when hit, plus a steady red edge while badly hurt.
        float low = 0f;
        if (show && !health.IsDowned.Value && health.Health.Value <= health.MaxHealth * 0.3f)
            low = 0.12f + 0.06f * Mathf.Sin(Time.time * 6f);
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, Time.deltaTime * 1.2f);
        var c = damageFlash.color;
        c.a = show ? Mathf.Max(flashAlpha, low) : 0f;
        damageFlash.color = c;

        if (!show) return;

        // The red bar slides to the player's health instead of jumping, but only touches the UI while it moves.
        float target = Mathf.Clamp01(health.Health.Value / (float)health.MaxHealth);
        float next = Mathf.MoveTowards(displayedHealth, target, Time.deltaTime * 1.5f);
        if (!Mathf.Approximately(next, displayedHealth) || !Mathf.Approximately(healthFill.anchorMax.x, next))
        {
            displayedHealth = next;
            healthFill.anchorMax = new Vector2(displayedHealth, 1f);
        }

        var fp = FirstPersonController.Local;
        if (energyFill != null && fp != null)
        {
            float e = Mathf.Clamp01(fp.Energy01);
            if (!Mathf.Approximately(energyFill.anchorMax.x, e)) energyFill.anchorMax = new Vector2(e, 1f);
        }

        bool lost = GameManager.Instance != null && GameManager.Instance.Phase.Value == GamePhase.Failed;
        int downedKey = lost ? 1 : 0;
        if (downedKey == lastHealthKey) return;   // the message hasn't changed
        lastHealthKey = downedKey;
        downedText.text = lost ? "YOU ARE DOWN" : "YOU ARE DOWN\nYour team has to finish the ritual";
    }

    // A number that changes whenever the ritual progress line would.
    private static int RitualKey()
    {
        var rm = RitualManager.Instance;
        if (rm == null || !rm.IsSpawned) return 0;
        return System.HashCode.Combine(rm.CurrentStep.Value, rm.StepCount.Value, rm.Rage.Value);
    }

    // How far along the team is. Shows only progress, never what the steps are.
    private static string RitualLine()
    {
        var rm = RitualManager.Instance;
        if (rm == null || !rm.IsSpawned) return "";
        int done = Mathf.Min(rm.CurrentStep.Value, rm.StepCount.Value);
        return $"Ritual: {done}/{rm.StepCount.Value} steps    Rage: {rm.Rage.Value}%";
    }

    private static string BuildPlayerList()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Players in the van ({PlayerInfo.All.Count})");
        foreach (var p in PlayerInfo.All)
            sb.AppendLine("  " + p.DisplayName + (p.IsHostPlayer ? "  (Host)" : ""));

        int steps = RitualGenerator.StepsForPlayers(PlayerInfo.All.Count);
        sb.AppendLine();
        sb.AppendLine($"Ritual length: {steps} step{(steps == 1 ? "" : "s")} (one page each)");
        return sb.ToString();
    }

    private void RequestStart() => GameManager.Instance?.RequestStartCaseRpc();
    private void RequestReturn() => GameManager.Instance?.RequestReturnToVanRpc();
}
