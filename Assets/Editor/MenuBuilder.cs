#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Builds the main-menu scene dressing (a small dark room with a flickering bulb and the Glutton on the
// right, a CRT camera that follows the mouse) and lays the existing menu buttons out on the lower left
// with the title on the upper left. Safe to run again: it replaces what it made before.
public static class MenuBuilder
{
    [MenuItem("Tools/Menu/Build Main Menu")]
    public static void Build()
    {
        BuildBackdrop();
        LayoutUi();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log("Main menu built.");
    }

    static void BuildBackdrop()
    {
        DestroyByName("TMP_GluttonPreview"); DestroyByName("TMP_Light");
        DestroyByName("MenuBackdrop"); DestroyByName("MenuCamera");

        Vector3 B = new Vector3(300, 0, 0);
        var root = new GameObject("MenuBackdrop"); root.transform.position = B;
        var wallMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/HouseWallGrey.mat");
        var floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/HouseConcrete.mat");

        string[] names = { "Floor", "BackWall", "LeftWall", "RightWall" };
        Vector3[] pos = { new Vector3(0, -0.1f, 2), new Vector3(0, 2, 5.5f), new Vector3(-6, 2, 2), new Vector3(6, 2, 2) };
        Vector3[] scl = { new Vector3(14, 0.2f, 14), new Vector3(14, 4, 0.3f), new Vector3(0.3f, 4, 14), new Vector3(0.3f, 4, 14) };
        for (int i = 0; i < 4; i++)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = names[i];
            g.transform.SetParent(root.transform, false); g.transform.localPosition = pos[i]; g.transform.localScale = scl[i];
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.GetComponent<MeshRenderer>().sharedMaterial = i == 0 ? floorMat : wallMat;
        }

        // The characters are added below, once the camera exists (they turn to face it).

        // The flickering bulb.
        var lamp = new GameObject("FlickerLamp"); lamp.transform.SetParent(root.transform, false);
        lamp.transform.localPosition = new Vector3(-1.4f, 2.7f, 1.0f);
        var li = lamp.AddComponent<Light>(); li.type = LightType.Point; li.color = new Color(1f, 0.62f, 0.32f);
        li.intensity = 14f; li.range = 14f; li.shadows = LightShadows.Soft;
        lamp.AddComponent<FlickerLight>();
        var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere); bulb.name = "Bulb";
        bulb.transform.SetParent(lamp.transform, false); bulb.transform.localScale = Vector3.one * 0.14f;
        Object.DestroyImmediate(bulb.GetComponent<Collider>());
        var bulbMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/MenuBulb.mat");
        if (bulbMat == null)
        {
            bulbMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            bulbMat.SetColor("_BaseColor", new Color(1f, 0.8f, 0.5f));
            AssetDatabase.CreateAsset(bulbMat, "Assets/Materials/MenuBulb.mat");
        }
        bulb.GetComponent<MeshRenderer>().sharedMaterial = bulbMat;
        var cord = GameObject.CreatePrimitive(PrimitiveType.Cylinder); cord.name = "Cord";
        cord.transform.SetParent(lamp.transform, false); cord.transform.localPosition = new Vector3(0, 0.8f, 0);
        cord.transform.localScale = new Vector3(0.02f, 0.8f, 0.02f);
        Object.DestroyImmediate(cord.GetComponent<Collider>()); cord.GetComponent<MeshRenderer>().sharedMaterial = wallMat;

        // A faint cold light from behind so the silhouette reads.
        var rim = new GameObject("RimLight"); rim.transform.SetParent(root.transform, false);
        rim.transform.localPosition = new Vector3(3.2f, 2.2f, 4f);
        var rl = rim.AddComponent<Light>(); rl.type = LightType.Point; rl.color = new Color(0.3f, 0.42f, 0.95f); rl.intensity = 5f; rl.range = 9f;

        // The camera: CRT look, drifts with the mouse.
        var camGo = new GameObject("MenuCamera");
        camGo.transform.position = B + new Vector3(0, 1.5f, -3.5f); camGo.transform.rotation = Quaternion.Euler(3, 0, 0);
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 60; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 60;
        camGo.AddComponent<AudioListener>();   // nothing else in the scene can hear the music before a player spawns
        var crt = camGo.AddComponent<CRTUrpEffect>();
        var so = new SerializedObject(crt);
        so.FindProperty("preset").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Object>("Assets/CRTUrp/CRT_Game.asset");
        so.FindProperty("baseMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/CRTUrp/CRTUrp.mat");
        so.FindProperty("noEdgeGlow").boolValue = true;
        so.ApplyModifiedProperties();

        var oldLobby = GameObject.Find("LobbyCamera").GetComponent<Camera>();
        var rig = camGo.AddComponent<MenuCameraRig>();
        var so2 = new SerializedObject(rig);
        so2.FindProperty("backdropRoot").objectReferenceValue = root;
        var arr = so2.FindProperty("hideWhileMenu"); arr.arraySize = 1; arr.GetArrayElementAtIndex(0).objectReferenceValue = oldLobby;
        so2.ApplyModifiedProperties();

        // One character per player in the group (always at least one).
        var lineup = root.AddComponent<MenuLineup>();
        var so3 = new SerializedObject(lineup);
        so3.FindProperty("characterPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ToonyTinyPeople/TT_demo/prefabs/TT_demo_male_B.prefab");
        so3.FindProperty("controller").objectReferenceValue = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Prefabs/PlayerAnimator.controller");
        so3.FindProperty("faceTarget").objectReferenceValue = camGo.transform;
        so3.ApplyModifiedProperties();

        BuildMusic();

        var menu = Object.FindFirstObjectByType<NetworkMenuUI>();
        menu.lobbyCamera = cam;
        menu.vanCamera = oldLobby;
        EditorUtility.SetDirty(menu);
    }

    static void BuildMusic()
    {
        const string path = "Assets/Exorcist Interns - Menu Music.mp3";
        // Long track: stream it from disk instead of holding it all in memory.
        var imp = AssetImporter.GetAtPath(path) as AudioImporter;
        if (imp != null)
        {
            var ss = imp.defaultSampleSettings;
            ss.loadType = AudioClipLoadType.Streaming;
            ss.compressionFormat = AudioCompressionFormat.Vorbis;
            ss.quality = 0.7f;
            imp.defaultSampleSettings = ss;
            imp.SaveAndReimport();
        }
        DestroyByName("MusicManager");
        var go = new GameObject("MusicManager");
        var mm = go.AddComponent<MusicManager>();
        var so = new SerializedObject(mm);
        so.FindProperty("menuMusic").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        so.ApplyModifiedProperties();
    }

    static void DestroyByName(string n)
    {
        var g = GameObject.Find(n);
        if (g != null) Object.DestroyImmediate(g);
    }

    static void LayoutUi()
    {
        var menu = Object.FindFirstObjectByType<NetworkMenuUI>();
        var panel = (RectTransform)menu.menuPanel.transform;
        Stretch(panel);
        var panelImg = panel.GetComponent<Image>(); if (panelImg != null) panelImg.color = new Color(0, 0, 0, 0);

        // Title (the logo): upper left. It sits on the canvas itself so it stays up in the lobby too.
        var canvasT = menu.canvas.transform;
        var title = canvasT.Find("Logo");
        if (title == null) { title = panel.Find("Title"); title.SetParent(canvasT, false); title.name = "Logo"; title.SetAsFirstSibling(); }
        menu.logo = title.gameObject;
        var tr = (RectTransform)title;
        Anchor(tr, new Vector2(0, 1), new Vector2(70, -50), new Vector2(900, 240));
        var logoTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ExorcistInternsMenuLogo.png");
        if (logoTex != null)
        {
            // The picture is a square with the wording in the middle; show only the part with the wording.
            var oldText = title.GetComponent<Text>(); if (oldText != null) Object.DestroyImmediate(oldText);
            var raw = title.GetComponent<RawImage>(); if (raw == null) raw = title.gameObject.AddComponent<RawImage>();
            raw.texture = logoTex; raw.color = Color.white; raw.raycastTarget = false;
            raw.uvRect = new Rect(271f / 2000f, (2000f - 1317f) / 2000f, 1471f / 2000f, 664f / 2000f);
            Anchor(tr, new Vector2(0, 1), new Vector2(70, -50), new Vector2(600, 600f * 664f / 1471f));
        }
        else
        {
            var tt = title.GetComponent<Text>();
            tt.text = "EXORCIST\n<size=64>INTERNS</size>";
            tt.fontSize = 110; tt.fontStyle = FontStyle.Bold; tt.alignment = TextAnchor.UpperLeft;
            tt.color = new Color(0.82f, 0.1f, 0.08f); tt.lineSpacing = 0.85f;
            tt.horizontalOverflow = HorizontalWrapMode.Overflow; tt.verticalOverflow = VerticalWrapMode.Overflow;
        }

        // Quit button: copy of Host.
        var existingQuit = panel.Find("QuitButton"); if (existingQuit != null) Object.DestroyImmediate(existingQuit.gameObject);
        var quit = Object.Instantiate(menu.hostButton.gameObject, panel);
        quit.name = "QuitButton";
        quit.transform.Find("Text").GetComponent<Text>().text = "Quit";
        menu.quitButton = quit.GetComponent<Button>();
        // the copy must not keep the Host button's saved listeners
        menu.quitButton.onClick = new Button.ButtonClickedEvent();

        StyleButton(menu.hostButton, "Host", 310);
        StyleButton(menu.joinButton, "Join", 140);
        StyleButton(menu.quitButton, "Quit", 60);

        // address field, with its small label above it
        var af = (RectTransform)menu.addressField.transform;
        Anchor(af, new Vector2(0, 0), new Vector2(70, 212), new Vector2(340, 52));
        af.pivot = new Vector2(0, 0);
        SetFieldText(menu.addressField, 24);
        var afImg = menu.addressField.GetComponent<Image>(); if (afImg != null) afImg.color = new Color(0.07f, 0.07f, 0.07f, 0.85f);
        if (menu.addressField.textComponent != null) menu.addressField.textComponent.color = Color.white;
        var afPh = menu.addressField.placeholder as Text; if (afPh != null) afPh.color = new Color(1, 1, 1, 0.4f);

        var or = (RectTransform)panel.Find("Or");
        Anchor(or, new Vector2(0, 0), new Vector2(72, 268), new Vector2(340, 30));
        or.pivot = new Vector2(0, 0);
        var ot = or.GetComponent<Text>(); ot.alignment = TextAnchor.MiddleLeft; ot.fontSize = 20; ot.text = "or join a friend:";
        ot.color = new Color(1, 1, 1, 0.7f);

        var st = (RectTransform)panel.Find("Status");
        Anchor(st, new Vector2(0, 0), new Vector2(70, 392), new Vector2(700, 40));
        st.pivot = new Vector2(0, 0);
        var stt = st.GetComponent<Text>(); stt.alignment = TextAnchor.MiddleLeft; stt.fontSize = 22; stt.color = new Color(1f, 0.55f, 0.45f);

        // Lobby panel (player list + Start Case) takes the place of the buttons once you're connected.
        var hud = Object.FindFirstObjectByType<GameHUD>();
        var lobby = hud.transform.Find("LobbyPanel");
        if (lobby != null)
        {
            var lr = (RectTransform)lobby;
            Anchor(lr, new Vector2(0, 0), new Vector2(70, 60), new Vector2(440, 360));
            lr.pivot = new Vector2(0, 0);
        }
        // The Host | Players / Disconnect bar moves to the top right so it doesn't sit on the logo.
        var bar = (RectTransform)canvasT.Find("StatusBar");
        if (bar != null) Anchor(bar, new Vector2(1, 1), new Vector2(-30, -30), new Vector2(520, 70));

        // "Return to Van" sits just under the status bar.
        var back = hud.transform.Find("ReturnToVanButton");
        if (back != null) ((RectTransform)back).anchoredPosition = new Vector2(-30, -110);

        EditorUtility.SetDirty(menu);
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    static void Anchor(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
    }

    static void StyleButton(Button b, string label, float y)
    {
        var rt = (RectTransform)b.transform;
        Anchor(rt, new Vector2(0, 0), new Vector2(70, y), new Vector2(340, 64));
        rt.pivot = new Vector2(0, 0);
        var img = b.GetComponent<Image>();
        img.color = new Color(0.45f, 0.08f, 0.08f, 0.8f);
        var cb = b.colors;
        cb.normalColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        cb.highlightedColor = Color.white;
        cb.selectedColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        cb.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
        b.colors = cb;
        var t = b.transform.Find("Text");
        var trt = (RectTransform)t;
        trt.offsetMin = new Vector2(24, 0); trt.offsetMax = Vector2.zero;
        var tx = t.GetComponent<Text>(); tx.text = label; tx.alignment = TextAnchor.MiddleLeft; tx.fontSize = 32; tx.color = Color.white;
    }

    static void SetFieldText(InputField f, int size)
    {
        if (f.textComponent != null) f.textComponent.fontSize = size;
        var ph = f.placeholder as Text; if (ph != null) ph.fontSize = size;
    }
}
#endif
