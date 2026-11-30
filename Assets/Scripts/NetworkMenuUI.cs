using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

// Clickable Host / Join menu. Shows before connecting, then swaps to a small
// status bar with a Disconnect button.
public class NetworkMenuUI : MonoBehaviour
{
    [Header("Menu (shown before connecting)")]
    public GameObject menuPanel;
    public InputField addressField;
    public Button hostButton;
    public Button joinButton;
    public Button quitButton;
    [Tooltip("The logo; stays up while the menu backdrop is showing, even after connecting (the lobby).")]
    public GameObject logo;
    public Text statusText;

    [Header("Status bar (shown while connected)")]
    public GameObject statusBar;
    public Text statusBarText;
    public Button disconnectButton;

    [Header("Rendering")]
    [Tooltip("Canvas renders through a camera (works in every Game view, including Multiplayer Play Mode windows).")]
    public Canvas canvas;
    public Camera lobbyCamera;
    [Tooltip("Camera used for the UI while connected but before the player's own camera exists (the van).")]
    public Camera vanCamera;

    [Header("Connection")]
    public ushort port = 7777;

    [Header("Editor testing (Multiplayer Play Mode)")]
    [Tooltip("In the Editor: main Editor auto-hosts, extra Multiplayer Play Mode players auto-join.")]
    public bool autoStartInEditor = false;

    private NetworkManager nm;
    private Coroutine joinTimeout;

    private void Start()
    {
        nm = NetworkManager.Singleton;

        hostButton.onClick.AddListener(OnHost);
        joinButton.onClick.AddListener(OnJoin);
        if (quitButton != null) quitButton.onClick.AddListener(OnQuit);
        disconnectButton.onClick.AddListener(OnDisconnect);

        nm.OnClientConnectedCallback += OnClientConnected;
        nm.OnClientDisconnectCallback += OnClientDisconnected;

        SetStatus("");
        RefreshPanels();

#if UNITY_EDITOR
        if (autoStartInEditor) StartCoroutine(EditorAutoStart());
#endif
    }

    private void OnDestroy()
    {
        if (nm == null) return;
        nm.OnClientConnectedCallback -= OnClientConnected;
        nm.OnClientDisconnectCallback -= OnClientDisconnected;
    }

    private void Update()
    {
        FollowActiveCamera();
        RefreshPanels();

        if (nm.IsListening)
        {
            string mode = nm.IsHost ? "Host" : nm.IsServer ? "Server" : "Client";
            statusBarText.text = $"{mode}  |  Players: {nm.ConnectedClientsIds.Count}"
                                 + (joinCode.Length > 0 ? $"  |  Join code: {joinCode}" : "");
        }
        if (!nm.IsListening || MenuCameraRig.MenuShown)
        {
            // Back at the menu: make sure the mouse is usable.
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    // Draw the UI through whichever camera is on screen: the local player's camera
    // (the only enabled MainCamera) once spawned, otherwise the lobby camera.
    private void FollowActiveCamera()
    {
        if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceCamera) return;

        // While the menu / lobby backdrop is up the UI is drawn through the menu camera.
        Camera target = MenuCameraRig.MenuShown ? lobbyCamera : Camera.main;
        if (target == null) target = nm.IsListening && vanCamera != null ? vanCamera : lobbyCamera;
        if (target != null && canvas.worldCamera != target)
        {
            canvas.worldCamera = target;
            canvas.planeDistance = 0.5f;
        }
    }

    private void RefreshPanels()
    {
        bool connected = nm.IsListening;
        if (menuPanel.activeSelf == connected) menuPanel.SetActive(!connected);
        if (statusBar.activeSelf != connected) statusBar.SetActive(connected);
        if (logo != null && logo.activeSelf != MenuCameraRig.MenuShown) logo.SetActive(MenuCameraRig.MenuShown);
    }

    // ---- Relay (Unity Multiplayer Services session) ----
    // Host: creates a Relay-backed session and shows a join code. Join: type that code in the box.
    // Typing an IP address (e.g. 192.168.1.5) instead still uses a direct LAN connection.
    private ISession session;
    private string joinCode = "";
    private bool busy;

    private static bool LooksLikeAddress(string text) => text.Contains(".") || text.Contains(":") || text.ToLower() == "localhost";

    private async System.Threading.Tasks.Task SignIn()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
            await UnityServices.InitializeAsync();
        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    private async void OnHost()
    {
        if (busy) return;
        busy = true;
        SetStatus("Creating Relay session...");
        try
        {
            await SignIn();
            session = await MultiplayerService.Instance.CreateSessionAsync(
                new SessionOptions { MaxPlayers = 4 }.WithRelayNetwork());
            joinCode = session.Code;
            SetStatus("");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Relay host failed, falling back to direct: " + e.Message);
            SetStatus("Relay unavailable - hosting on LAN (port " + port + ")");
            joinCode = "";
            Configure();
            if (!nm.StartHost()) SetStatus("Could not start host (is port " + port + " in use?)");
        }
        busy = false;
    }

    private async void OnJoin()
    {
        string text = addressField.text.Trim();
        if (busy) return;
        if (text.Length == 0 || LooksLikeAddress(text)) { JoinDirect(); return; }

        busy = true;
        SetStatus("Joining " + text.ToUpper() + "...");
        try
        {
            await SignIn();
            session = await MultiplayerService.Instance.JoinSessionByCodeAsync(text.ToUpper());
            SetStatus("");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Relay join failed: " + e.Message);
            SetStatus("Could not join that code. Check it and try again.");
        }
        busy = false;
    }

    private void JoinDirect()
    {
        Configure();
        SetStatus("Connecting...");
        if (!nm.StartClient())
        {
            SetStatus("Could not start client.");
            return;
        }
        if (joinTimeout != null) StopCoroutine(joinTimeout);
        joinTimeout = StartCoroutine(JoinTimeout());
    }

    private void OnQuit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private async void OnDisconnect()
    {
        if (session != null)
        {
            try { await session.LeaveAsync(); } catch { }
            session = null;
        }
        joinCode = "";
        if (nm.IsListening) nm.Shutdown();
        SetStatus("");
    }

    private void OnClientConnected(ulong clientId)
    {
        if (nm.IsClient && clientId == nm.LocalClientId) SetStatus("");
    }

    private void OnClientDisconnected(ulong clientId)
    {
        // Clients (not the host) get this when the connection fails or drops.
        if (!nm.IsServer && clientId == nm.LocalClientId)
        {
            SetStatus("Could not connect. Check the address and that the host is running.");
            nm.Shutdown();
        }
    }

    // If nothing happens after a few seconds, give up and show a message.
    private IEnumerator JoinTimeout()
    {
        yield return new WaitForSeconds(8f);
        if (nm.IsListening && !nm.IsConnectedClient)
        {
            nm.Shutdown();
            SetStatus("Connection timed out.");
        }
    }

    private void Configure()
    {
        string address = string.IsNullOrWhiteSpace(addressField.text) ? "127.0.0.1" : addressField.text.Trim();
        // Listen on all interfaces when hosting; clients connect to 'address'.
        nm.GetComponent<UnityTransport>().SetConnectionData(address, port, "0.0.0.0");
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

#if UNITY_EDITOR
    private IEnumerator EditorAutoStart()
    {
        if (Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor)
        {
            Configure();
            nm.StartHost();
            yield break;
        }

        yield return new WaitForSeconds(1.5f);
        for (int attempt = 0; attempt < 6 && !nm.IsConnectedClient; attempt++)
        {
            Configure();
            nm.StartClient();
            yield return new WaitForSeconds(3f);
            if (!nm.IsConnectedClient) nm.Shutdown();
            while (nm.ShutdownInProgress) yield return null;
        }
    }
#endif
}
