using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Shows the local player's own pages. B opens and closes the book, Left/Right arrows turn pages.
// A player may hold several pages (fewer players means more pages each) or none (joined mid-case).
public class BookUI : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private Image paper;
    [SerializeField] private Text titleText;
    [SerializeField] private Text bodyText;
    [SerializeField] private Image illustration;
    [SerializeField] private Text hintText;
    [SerializeField] private Text footerText;
    [SerializeField] private Key toggleKey = Key.B;

    private bool open;
    private int view;
    private bool hasShown;
    private int shownView = -1;
    private RitualStep shown;

    private void Update()
    {
        var nm = NetworkManager.Singleton;
        var gm = GameManager.Instance;
        var rm = RitualManager.Instance;
        var local = PlayerInfo.Local;

        int count = 0;
        if (nm != null && nm.IsListening && gm != null && gm.IsSpawned && rm != null && rm.IsSpawned
            && gm.Phase.Value != GamePhase.Lobby && gm.Phase.Value != GamePhase.Failed
            && gm.Phase.Value != GamePhase.Completed && local != null)
            count = local.PageCount;

        if (count == 0)
        {
            open = false;
            hasShown = false;
            panel.SetActive(false);
            hintText.gameObject.SetActive(false);
            return;
        }

        var keyboard = Keyboard.current;
        if (view >= count) view = count - 1;
        if (keyboard != null)
        {
            if (keyboard[toggleKey].wasPressedThisFrame) open = !open;
            if (open && keyboard.rightArrowKey.wasPressedThisFrame) view = (view + 1) % count;
            if (open && keyboard.leftArrowKey.wasPressedThisFrame) view = (view - 1 + count) % count;
        }

        // No on-screen key hints: players find out the keys themselves.
        panel.SetActive(open);

        if (!open) return;

        RitualStep step = local.GetPage(view);
        if (!hasShown || view != shownView || !step.Equals(shown))
            Show(rm.TextBank, step, count);
    }

    private void Show(RitualTextBank bank, RitualStep step, int count)
    {
        hasShown = true;
        shown = step;
        shownView = view;

        titleText.text = "STEP " + step.number + " of " + step.total;

        string note = bank.Note(step);
        bodyText.text = bank.Body(step) + (note.Length > 0 ? "\n\n- " + note : "");

        paper.color = bank.Paper(step);

        var entry = bank.Find(step.type);
        Sprite art = entry != null ? entry.illustration : null;
        illustration.sprite = art;
        illustration.gameObject.SetActive(art != null);

        footerText.text = count > 1
            ? "B: close    Left / Right: turn page (" + (view + 1) + "/" + count + ")"
            : "B: close";
    }
}
