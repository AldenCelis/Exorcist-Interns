using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// The menu / lobby camera. It shows the menu backdrop (room, light, the players' characters) whenever
// nobody is connected, and also while the group waits in the lobby; it drifts slightly with the mouse.
// When a case starts it fades to black, switches to the player's own camera, and fades back in.
[RequireComponent(typeof(Camera))]
public class MenuCameraRig : MonoBehaviour
{
    // True while the menu backdrop is what's on screen. Other scripts use it to free the mouse, etc.
    public static bool MenuShown { get; private set; }

    [Tooltip("Everything that makes up the menu scene (room, light, characters).")]
    [SerializeField] private GameObject backdropRoot;
    [Tooltip("Cameras that must stay off while the menu is showing (the van lobby camera).")]
    [SerializeField] private Camera[] hideWhileMenu;

    [Header("Mouse movement")]
    [SerializeField] private float moveAmount = 0.35f;     // metres of sideways / vertical shift
    [SerializeField] private float turnAmount = 3f;        // degrees of yaw / pitch
    [SerializeField] private float smoothing = 4f;

    private Camera cam;
    private Vector3 basePos;
    private Quaternion baseRot;
    private Vector2 current;
    private bool started;
    private bool requested;
    private Camera hiddenPlayerCam;
    private AudioListener listener;   // hears the menu music; switched off when the player's own listener takes over

    private void Awake()
    {
        cam = GetComponent<Camera>();
        listener = GetComponent<AudioListener>();
        basePos = transform.position;
        baseRot = transform.rotation;
    }

    private void OnDisable()
    {
        MenuShown = false;
        FirstPersonController.InputBlocked = false;
    }

    private void Update()
    {
        var nm = NetworkManager.Singleton;
        var gm = GameManager.Instance;
        bool connected = nm != null && nm.IsListening;
        bool want = !connected || gm == null || !gm.IsSpawned || gm.Phase.Value == GamePhase.Lobby;

        if (!started)
        {
            started = true; requested = want;
            SetMenu(want);
        }
        else if (want != requested)
        {
            requested = want;
            if (connected)
            {
                bool w = want;
                ScreenFader.Transition(() => SetMenu(w));   // fade through black while the cameras swap
            }
            else SetMenu(want);
        }

        if (!MenuShown) return;

        // The player's own camera appears when they spawn; keep it off while the menu is up.
        var pc = Camera.main;
        if (pc != null && pc != cam) { pc.enabled = false; hiddenPlayerCam = pc; }

        Vector2 target = Vector2.zero;
        var mouse = Mouse.current;
        if (mouse != null && Screen.width > 0)
        {
            Vector2 p = mouse.position.ReadValue();
            target = new Vector2(p.x / Screen.width * 2f - 1f, p.y / Screen.height * 2f - 1f);
            target = Vector2.ClampMagnitude(target, 1f);
        }
        current = Vector2.Lerp(current, target, 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime));

        // A very slow drift keeps the picture alive when the mouse is still.
        float drift = Mathf.Sin(Time.unscaledTime * 0.35f) * 0.04f;
        transform.position = basePos + transform.right * (current.x * moveAmount + drift) + Vector3.up * (current.y * moveAmount * 0.5f);
        transform.rotation = baseRot * Quaternion.Euler(-current.y * turnAmount * 0.6f, current.x * turnAmount, 0f);
    }

    private void SetMenu(bool menu)
    {
        MenuShown = menu;
        FirstPersonController.InputBlocked = menu;
        cam.enabled = menu;
        if (listener != null) listener.enabled = menu;
        if (backdropRoot != null) backdropRoot.SetActive(menu);
        foreach (var other in hideWhileMenu) if (other != null) other.enabled = !menu;
        if (!menu && hiddenPlayerCam != null) { hiddenPlayerCam.enabled = true; hiddenPlayerCam = null; }
        if (menu) { transform.position = basePos; transform.rotation = baseRot; current = Vector2.zero; }
    }
}
