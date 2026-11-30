#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Builds the haunted house: a 54 x 54 m single-storey layout with 19 rooms, then furnishes it from the
// prepared interior props (see PropPrep). Everything is generated, so it can be rebuilt after a tweak.
//
// Conventions used by the pack's props: their FRONT faces local +X, and their BACK is at -X.
// So a prop pushed against a wall needs this yaw to face into the room:  North wall 90, South 270, East 180, West 0.
public static class HouseBuilder
{
    const float T = 0.3f;        // wall thickness
    const float H = 3.0f;        // wall height (roof sits on top)
    const float DoorW = 2.4f;    // doorway width (wide enough for the Glutton)
    const float DoorH = 2.6f;    // doorway height
    const string PropPath = "Assets/HouseProps/Prefabs/HP_";

    struct Room
    {
        public float x0, x1, z0, z1;
        public float cx { get { return (x0 + x1) * 0.5f; } }
        public float cz { get { return (z0 + z1) * 0.5f; } }
    }
    struct WallLine { public bool vertical; public float c, a, b; public float[] doors; }

    static Dictionary<string, Room> rooms;
    static List<WallLine> lines;
    static List<Bounds> blocked;     // doorways, ritual area, spawn area: nothing may be placed here
    static List<Bounds> placed;      // furniture already placed
    static Transform shellRoot, propRoot, lightRoot;
    static System.Text.StringBuilder log;
    static int propCount, skipped;
    static Material wallMat, ceilMat, floorMat;

    public static string BuildHouse()
    {
        log = new System.Text.StringBuilder();
        blocked = new List<Bounds>(); placed = new List<Bounds>(); propCount = 0; skipped = 0;
        ClearOld();
        DefineLayout();
        BuildShell();
        Furnish();
        Furnish2();
        AssetDatabase.SaveAssets();
        log.Insert(0, "props placed: " + propCount + " | skipped (would block a door / overlap): " + skipped + "\n");
        return log.ToString();
    }

    // ---------------------------------------------------------------- layout

    static Room R(float x0, float x1, float z0, float z1) { return new Room { x0 = x0, x1 = x1, z0 = z0, z1 = z1 }; }

    static void DefineLayout()
    {
        rooms = new Dictionary<string, Room>
        {
            { "Mudroom",     R(-27, -15, -27, -18) }, { "Entrance",  R(-15, 15, -27, -18) }, { "Pantry",   R(15, 27, -27, -18) },
            { "Dining",      R(-27, -9, -18, -9) },   { "Gallery",   R(-9, 9, -18, -9) },    { "Kitchen",  R(9, 27, -18, -9) },
            { "Master",      R(-27, -15, -9, 9) },    { "GreatHall", R(-15, 15, -9, 9) },    { "Library",  R(15, 27, -9, 9) },
            { "Bath",        R(-27, -15, 9, 18) },    { "Kids",       R(-15, -3, 9, 18) },    { "Landing",  R(-3, 3, 9, 18) },
            { "Guest",       R(3, 15, 9, 18) },       { "Laundry",    R(15, 27, 9, 18) },
            { "Storage",     R(-27, -12, 18, 27) },   { "Playroom",   R(-12, -3, 18, 27) },   { "NorthHall", R(-3, 3, 18, 27) },
            { "Office",      R(3, 12, 18, 27) },      { "Boiler",     R(12, 27, 18, 27) },
        };

        lines = new List<WallLine>();
        // outer walls
        AddLine(false, -27, -27, 27, null); AddLine(false, 27, -27, 27, null);
        AddLine(true, -27, -27, 27, null);  AddLine(true, 27, -27, 27, null);
        // inner walls running east-west (z = const): door centres are x values
        AddLine(false, -18, -27, 27, new float[] { -12, -4, 4, 12 });
        AddLine(false, -9, -27, 27, new float[] { -21, -12, -4, 4, 12, 21 });
        AddLine(false, 9, -27, 27, new float[] { -21, -9, 0, 9, 21 });
        AddLine(false, 18, -27, 27, new float[] { -21, -7.5f, 0, 7.5f, 21 });
        // inner walls running north-south (x = const): door centres are z values
        AddLine(true, -15, -27, -18, new float[] { -22.5f }); AddLine(true, -15, -9, 9, new float[] { 0 }); AddLine(true, -15, 9, 18, new float[] { 13.5f });
        AddLine(true, 15, -27, -18, new float[] { -22.5f });  AddLine(true, 15, -9, 9, new float[] { 0 });  AddLine(true, 15, 9, 18, new float[] { 13.5f });
        AddLine(true, -9, -18, -9, new float[] { -13.5f });   AddLine(true, 9, -18, -9, new float[] { -13.5f });
        AddLine(true, -3, 9, 18, new float[] { 13.5f });      AddLine(true, -3, 18, 27, new float[] { 22.5f });
        AddLine(true, 3, 9, 18, new float[] { 13.5f });       AddLine(true, 3, 18, 27, new float[] { 22.5f });
        AddLine(true, -12, 18, 27, new float[] { 22.5f });    AddLine(true, 12, 18, 27, new float[] { 22.5f });

        // keep the ritual circle and the arrival area clear of furniture
        blocked.Add(new Bounds(new Vector3(0, 1.5f, 0), new Vector3(12f, 3f, 12f)));
        blocked.Add(new Bounds(new Vector3(0, 1.5f, -22.5f), new Vector3(8f, 3f, 8f)));
    }

    static void AddLine(bool vertical, float c, float a, float b, float[] doors)
    {
        lines.Add(new WallLine { vertical = vertical, c = c, a = a, b = b, doors = doors ?? new float[0] });
    }

    // ---------------------------------------------------------------- shell

    static void ClearOld()
    {
        var house = GameObject.Find("House");
        if (house == null) house = new GameObject("House");
        for (int i = house.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(house.transform.GetChild(i).gameObject);
        var oldLamps = GameObject.Find("HouseLamps"); if (oldLamps != null) Object.DestroyImmediate(oldLamps);
        shellRoot = new GameObject("Shell").transform; shellRoot.SetParent(house.transform, false);
        propRoot = new GameObject("Props").transform; propRoot.SetParent(house.transform, false);
        lightRoot = new GameObject("Lights").transform; lightRoot.SetParent(house.transform, false);
    }

    static Material Mat(string name, Color c, float smooth)
    {
        string p = "Assets/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, p); }
        m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth); EditorUtility.SetDirty(m);
        return m;
    }

    static void SetStatic(GameObject go)
    {
        const StaticEditorFlags f = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.NavigationStatic;
        GameObjectUtility.SetStaticEditorFlags(go, f);
    }

    static GameObject Box(string name, Transform parent, Vector3 center, Vector3 size, Material m, bool collider = true)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name; g.transform.SetParent(parent, false);
        g.transform.position = center; g.transform.localScale = size;
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
        SetStatic(g);
        return g;
    }

    // ---- Textures: wallpaper on the walls, dark parquet on the floor ----
    const string WallpaperSrc = "Assets/VintageVictorianWallpapersFree/Materials/Wallpapers/M_Wallpaper_13_MultiColor_URP.mat";
    const string ParquetSrc = "Assets/VintageVictorianWallpapersFree/Materials/Bonus/M_DemoFloor_DarkBrown.mat";

    static Material TexturedCopy(string src, string dst)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(dst);
        if (m == null) { AssetDatabase.CopyAsset(src, dst); m = AssetDatabase.LoadAssetAtPath<Material>(dst); }
        // The pack's materials are tiled for its own demo meshes; here the UVs are in tiles already.
        foreach (var prop in new[] { "_BaseMap", "_MainTex", "_BumpMap" })
            if (m.HasProperty(prop)) { m.SetTextureScale(prop, Vector2.one); m.SetTextureOffset(prop, Vector2.zero); }
        EditorUtility.SetDirty(m);
        return m;
    }

    // Gives a cube its own mesh whose UVs follow world position (one UV unit = tileSize metres on every face),
    // so a long wall or the big floor gets a repeating pattern instead of one stretched picture.
    static void WorldUV(GameObject g, float tileSize)
    {
        var mf = g.GetComponent<MeshFilter>();
        var mesh = Object.Instantiate(mf.sharedMesh); mesh.name = g.name + "_uv";
        var v = mesh.vertices; var n = mesh.normals; var uv = new Vector2[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 w = g.transform.TransformPoint(v[i]);
            Vector3 an = new Vector3(Mathf.Abs(n[i].x), Mathf.Abs(n[i].y), Mathf.Abs(n[i].z));
            Vector2 p = an.x >= an.y && an.x >= an.z ? new Vector2(w.z, w.y) : an.y >= an.z ? new Vector2(w.x, w.z) : new Vector2(w.x, w.y);
            uv[i] = p / tileSize;
        }
        mesh.uv = uv; mesh.RecalculateTangents();
        mf.sharedMesh = mesh;
    }

    [MenuItem("Tools/House/Apply Wallpaper And Floor")]
    public static void ApplyTextures()
    {
        // Plain, modern, slightly cold grey paint: soulless on purpose.
        var wallpaper = Mat("HouseWallGrey", new Color(0.36f, 0.37f, 0.39f), 0.12f);
        var parquet = TexturedCopy(ParquetSrc, "Assets/Materials/HouseParquet.mat");
        var shell = GameObject.Find("Shell");
        if (shell == null) { Debug.LogWarning("No Shell found"); return; }
        int walls = 0;
        foreach (Transform t in shell.transform)
        {
            var r = t.GetComponent<MeshRenderer>(); if (r == null) continue;
            if (t.name == "Wall" || t.name == "Lintel") { r.sharedMaterial = wallpaper; walls++; }
            else if (t.name == "Floor") { r.sharedMaterial = parquet; WorldUV(t.gameObject, 3f); }
        }
        EditorSceneManager.MarkSceneDirty(shell.scene);
        AssetDatabase.SaveAssets();
        Debug.Log("Textured " + walls + " wall pieces and the floor.");
    }

    static void BuildShell()
    {
        wallMat = Mat("HouseWall", new Color(0.27f, 0.21f, 0.18f), 0.1f);
        floorMat = Mat("HouseFloor", new Color(0.17f, 0.12f, 0.09f), 0.2f);
        ceilMat = Mat("HouseCeiling", new Color(0.1f, 0.09f, 0.09f), 0.05f);

        // floor: remove any old floor (the original 50 x 50 plane, or one from a previous build) and make a fresh slab
        var oldFloor = GameObject.Find("Floor"); if (oldFloor != null) Object.DestroyImmediate(oldFloor);
        Box("Floor", shellRoot, new Vector3(0, -0.1f, 0), new Vector3(54f + 2 * T, 0.2f, 54f + 2 * T), floorMat);

        // roof (one big slab; nobody walks on it)
        var roof = Box("Roof", shellRoot, new Vector3(0, H + 0.1f, 0), new Vector3(54f + 2 * T, 0.2f, 54f + 2 * T), ceilMat);
        var mod = roof.AddComponent<Unity.AI.Navigation.NavMeshModifier>(); mod.ignoreFromBuild = true;

        foreach (var line in lines) BuildLine(line);

        // floor patches: tile in wet rooms, rugs in living spaces
        var tile = Mat("HouseTile", new Color(0.3f, 0.32f, 0.33f), 0.35f);
        var concrete = Mat("HouseConcrete", new Color(0.16f, 0.16f, 0.17f), 0.1f);
        var rugRed = Mat("RugRed", new Color(0.28f, 0.07f, 0.07f), 0.05f);
        var rugBlue = Mat("RugBlue", new Color(0.07f, 0.1f, 0.22f), 0.05f);
        Patch("Kitchen", tile); Patch("Bath", tile); Patch("Laundry", tile); Patch("Pantry", tile); Patch("Boiler", concrete);
        PatchRect("Rug Great Hall", -13.8f, -8.2f, 2.6f, 8.4f, rugRed);
        PatchRect("Rug Master", -25.8f, -17.5f, -4.5f, 4.5f, rugRed);
        PatchRect("Rug Library", 17.5f, 25f, -3.2f, 3.2f, rugBlue);
        PatchRect("Rug Kids", -13f, -5f, 10.5f, 16.5f, rugBlue);
        ApplyTextures();
    }

    static void Patch(string room, Material m)
    {
        var r = rooms[room];
        PatchRect("Floor " + room, r.x0 + T / 2, r.x1 - T / 2, r.z0 + T / 2, r.z1 - T / 2, m);
    }

    static void PatchRect(string name, float x0, float x1, float z0, float z1, Material m)
    {
        Box(name, shellRoot, new Vector3((x0 + x1) / 2, 0.015f, (z0 + z1) / 2), new Vector3(x1 - x0, 0.03f, z1 - z0), m, false);
    }

    static void BuildLine(WallLine L)
    {
        var doors = new List<float>(L.doors); doors.Sort();
        float ext = (L.a <= -27f && L.b >= 27f) ? T / 2f : 0f;     // full-length walls overlap the corners
        float cursor = L.a - ext;
        foreach (float d in doors)
        {
            float s = d - DoorW / 2f, e = d + DoorW / 2f;
            if (s > cursor) Segment(L, cursor, s);
            Lintel(L, d);
            AddDoorZone(L, d);
            cursor = e;
        }
        if (cursor < L.b + ext) Segment(L, cursor, L.b + ext);
    }

    static void Segment(WallLine L, float s0, float s1)
    {
        float len = s1 - s0, mid = (s0 + s1) / 2f;
        Vector3 c = L.vertical ? new Vector3(L.c, H / 2, mid) : new Vector3(mid, H / 2, L.c);
        Vector3 size = L.vertical ? new Vector3(T, H, len) : new Vector3(len, H, T);
        Box("Wall", shellRoot, c, size, wallMat);
    }

    static void Lintel(WallLine L, float d)
    {
        float h = H - DoorH;
        Vector3 c = L.vertical ? new Vector3(L.c, DoorH + h / 2, d) : new Vector3(d, DoorH + h / 2, L.c);
        Vector3 size = L.vertical ? new Vector3(T, h, DoorW) : new Vector3(DoorW, h, T);
        Box("Lintel", shellRoot, c, size, wallMat);
    }

    static void AddDoorZone(WallLine L, float d)
    {
        // a clear box on both sides of the doorway
        Vector3 c = L.vertical ? new Vector3(L.c, 1.5f, d) : new Vector3(d, 1.5f, L.c);
        Vector3 size = L.vertical ? new Vector3(3.6f, 3f, DoorW + 0.5f) : new Vector3(DoorW + 0.5f, 3f, 3.6f);
        blocked.Add(new Bounds(c, size));
    }

    // ---------------------------------------------------------------- placing props

    static Bounds WorldBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static GameObject Spawn(string prop)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PropPath + prop + ".prefab");
        if (prefab == null) { log.AppendLine("!! missing prop " + prop); return null; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, propRoot);
        go.transform.position = Vector3.zero;
        return go;
    }

    static bool Accept(GameObject go, bool checkPlaced)
    {
        Bounds b = WorldBounds(go);
        Bounds test = new Bounds(b.center, b.size - new Vector3(0.06f, 0.06f, 0.06f));
        foreach (var z in blocked) if (z.Intersects(test)) { Reject(go, "blocks a doorway / reserved area"); return false; }
        if (checkPlaced) foreach (var p in placed) if (p.Intersects(test)) { Reject(go, "overlaps another prop"); return false; }
        placed.Add(b); propCount++;
        return true;
    }

    static void Reject(GameObject go, string why)
    {
        skipped++; log.AppendLine("  skipped " + go.name + " (" + why + ") at " + go.transform.position.ToString("F1"));
        Object.DestroyImmediate(go);
    }

    // against a wall of a room. along = offset along the wall from the room's centre, y = height of the prop's base
    static GameObject W(string room, string prop, char side, float along, float y = 0f, float inset = 0.02f)
    {
        var r = rooms[room];
        var go = Spawn(prop); if (go == null) return null;
        float yaw = side == 'N' ? 90f : side == 'S' ? 270f : side == 'E' ? 180f : 0f;
        go.transform.rotation = Quaternion.Euler(0, yaw, 0);
        Bounds b = WorldBounds(go);
        float half = T / 2f, cx, cz;
        switch (side)
        {
            case 'N': cz = r.z1 - half - inset - b.extents.z; cx = r.cx + along; break;
            case 'S': cz = r.z0 + half + inset + b.extents.z; cx = r.cx + along; break;
            case 'E': cx = r.x1 - half - inset - b.extents.x; cz = r.cz + along; break;
            default:  cx = r.x0 + half + inset + b.extents.x; cz = r.cz + along; break;
        }
        go.transform.position += new Vector3(cx - b.center.x, y - b.min.y, cz - b.center.z);
        return Accept(go, true) ? go : null;
    }

    // in the room, relative to its centre, turned by yaw
    static GameObject C(string room, string prop, float dx, float dz, float yaw, float y = 0f)
    {
        var r = rooms[room];
        var go = Spawn(prop); if (go == null) return null;
        go.transform.rotation = Quaternion.Euler(0, yaw, 0);
        Bounds b = WorldBounds(go);
        go.transform.position += new Vector3(r.cx + dx - b.center.x, y - b.min.y, r.cz + dz - b.center.z);
        return Accept(go, true) ? go : null;
    }

    // on top of another prop (a lamp on a table)
    static GameObject A(GameObject on, string prop, float dx = 0f, float dz = 0f, float yaw = 0f)
    {
        if (on == null) return null;
        Bounds under = WorldBounds(on);
        var go = Spawn(prop); if (go == null) return null;
        go.transform.rotation = Quaternion.Euler(0, yaw, 0);
        Bounds b = WorldBounds(go);
        go.transform.position += new Vector3(under.center.x + dx - b.center.x, under.max.y - b.min.y, under.center.z + dz - b.center.z);
        Accept(go, false);
        return go;
    }

    // hanging from the ceiling
    static GameObject Cl(string room, string prop, float dx, float dz)
    {
        var r = rooms[room];
        var go = Spawn(prop); if (go == null) return null;
        Bounds b = WorldBounds(go);
        go.transform.position += new Vector3(r.cx + dx - b.center.x, H - b.max.y, r.cz + dz - b.center.z);
        placed.Add(WorldBounds(go)); propCount++;
        return go;
    }

    // a real light, with an optional flicker
    static void L(string room, float dx, float dz, Color color, float intensity, float range, bool flicker, float depth = 0.3f, float dropouts = 0.2f, float y = 2.4f)
    {
        var r = rooms[room];
        var g = new GameObject("Light " + room); g.transform.SetParent(lightRoot, false);
        g.transform.position = new Vector3(r.cx + dx, y, r.cz + dz);
        var l = g.AddComponent<Light>(); l.type = LightType.Point; l.color = color; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
        if (flicker)
        {
            var f = g.AddComponent<FlickerLight>();
            var so = new SerializedObject(f);
            so.FindProperty("depth").floatValue = depth; so.FindProperty("dropouts").floatValue = dropouts;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // ---------------------------------------------------------------- the rooms

    static void Furnish()
    {
        var warm = new Color(1f, 0.64f, 0.32f); var amber = new Color(1f, 0.55f, 0.25f);
        var cold = new Color(0.55f, 0.7f, 1f);  var pale = new Color(1f, 0.9f, 0.7f);

        // ---- South band ----
        W("Mudroom", "ShoeRack", 'W', 0); W("Mudroom", "Storage1", 'N', -3); W("Mudroom", "Storage2", 'N', 3);
        W("Mudroom", "Drawer2", 'S', 0); W("Mudroom", "CoatHanger", 'S', -4, 1.5f); W("Mudroom", "Mirror1", 'S', 4, 0.9f);
        W("Mudroom", "Chair2", 'S', -8 + 4, 0);

        W("Entrance", "Door", 'S', 0);                                    // the sealed front door
        W("Entrance", "Mirror2", 'S', -8, 1.1f); W("Entrance", "Mirror3", 'S', 8, 1.1f);
        W("Entrance", "Drawer3", 'S', -4.5f); W("Entrance", "Drawer1", 'S', 4.5f);
        W("Entrance", "CoatHanger", 'S', -11, 1.5f); W("Entrance", "CoatHanger", 'S', 11, 1.5f);
        W("Entrance", "Storage2", 'N', -8); W("Entrance", "Storage1", 'N', 8); W("Entrance", "Sofa", 'N', 0);
        W("Entrance", "Chair1", 'W', 3.5f); W("Entrance", "Chair1", 'E', 3.5f);
        Cl("Entrance", "RoomLight", -8, 0); L("Entrance", -8, 0, warm, 6f, 8f, true, 0.3f, 0.15f);
        Cl("Entrance", "RoomLight", 8, 0);

        W("Pantry", "Storage1", 'E', -3.3f); W("Pantry", "Storage2", 'E', 3.3f);
        W("Pantry", "Fridge", 'S', -3); W("Pantry", "Minifridge", 'S', 3);
        W("Pantry", "Drawer2", 'N', -3); W("Pantry", "Drawer1", 'N', 3);
        C("Pantry", "LaunchTable", -1, 0, 90);

        // ---- Dining / Gallery / Kitchen ----
        var tbl = C("Dining", "LaunchTable", 0, 0, 90);
        if (tbl != null)
        {
            Bounds t = WorldBounds(tbl); float tx = t.center.x, tz = t.center.z;
            C2("DiningChair", tx - 0.9f, tz + 1.15f, 90); C2("DiningChair", tx + 0.9f, tz + 1.15f, 90);
            C2("DiningChair", tx - 0.9f, tz - 1.15f, 270); C2("DiningChair", tx + 0.9f, tz - 1.15f, 270);
            C2("DiningChair", tx - 2.15f, tz, 0); C2("DiningChair", tx + 2.15f, tz, 180);
            A(tbl, "LaunchTable_vase1", 0.4f, 0f); A(tbl, "LaunchTable_vase3", -0.5f, 0f);
        }
        Cl("Dining", "CeilingLight", 0, 0); L("Dining", 0, 0, amber, 5f, 7f, true, 0.45f, 0.3f);
        W("Dining", "Dresser", 'W', 0); W("Dining", "Mirror1", 'W', 0, 1.2f); W("Dining", "Storage1", 'W', -3.4f); W("Dining", "Drawer3", 'W', 3.4f);
        W("Dining", "Storage2", 'N', 1.5f); W("Dining", "Shelf1", 'N', -3, 1.5f);

        W("Gallery", "Mirror2", 'S', 0, 1.1f); W("Gallery", "Mirror3", 'S', -7, 1.1f); W("Gallery", "Mirror1", 'S', 7, 1.0f);
        W("Gallery", "Mirror2", 'N', 0, 1.1f); W("Gallery", "Shelf1", 'N', -7, 1.4f); W("Gallery", "Shelf1", 'N', 7, 1.4f);
        W("Gallery", "Drawer2", 'W', -3.6f); W("Gallery", "Drawer3", 'W', 3.6f); W("Gallery", "Dresser", 'E', -3.6f); W("Gallery", "Drawer2", 'E', 3.6f);
        C("Gallery", "CornerLight", -7.8f, -3.6f, 0); C("Gallery", "CornerLight", 7.8f, 3.6f, 0);
        L("Gallery", 0, 0, cold, 4.5f, 7f, true, 0.6f, 0.5f);

        W("Kitchen", "Fridge", 'E', -3.2f); W("Kitchen", "Stove", 'E', -0.9f); W("Kitchen", "KitchenSink", 'E', 0.75f); W("Kitchen", "Minifridge", 'E', 2.7f);
        W("Kitchen", "Storage1", 'N', -1.5f); W("Kitchen", "Drawer2", 'N', 6.5f); W("Kitchen", "Storage2", 'S', -2.5f); W("Kitchen", "Drawer3", 'S', 5f);
        var isl = C("Kitchen", "KitchenIsland", -1.5f, 0, 0);
        if (isl != null) { C("Kitchen", "DiningChair", -3.9f, -1.2f, 0); C("Kitchen", "DiningChair", -3.9f, 0, 0); C("Kitchen", "DiningChair", -3.9f, 1.2f, 0); }
        Cl("Kitchen", "RoomLight", 0, 0); L("Kitchen", 0, 0, warm, 6f, 8f, true, 0.35f, 0.25f);

        // ---- Central band ----
        var bed = W("Master", "DoubleBed", 'W', 0);
        if (bed != null) { var bt1 = W("Master", "BedsideTable", 'W', -2.3f); var bt2 = W("Master", "BedsideTable", 'W', 2.3f); A(bt1, "BedsideLight"); A(bt2, "BedsideLight"); }
        W("Master", "Wardrobe", 'E', -5.0f); W("Master", "Dresser", 'N', 3.5f); W("Master", "Mirror1", 'N', 3.5f, 1.2f);
        W("Master", "Desk", 'E', 5.5f); C("Master", "Chair1", 3.0f, 5.5f, 180); C("Master", "CornerLight", 4.5f, -7.5f, 0);
        Cl("Master", "Lamp", 0, 0); L("Master", 0, 0, cold, 3f, 6f, true, 0.6f, 0.5f);
        L("Master", -4.8f, 2.3f, amber, 1.5f, 3.5f, true, 0.5f, 0.4f, 1.0f);

        // great hall: living area on the west side, ritual space left clear in the middle
        W("GreatHall", "MediaConsole", 'W', 5.5f);
        C("GreatHall", "Sofa", -7.5f, 5.5f, 180); C("GreatHall", "CoffeTable", -10.2f, 5.5f, 0);
        C("GreatHall", "CornerSofa", 11.8f, -4.8f, 180);
        W("GreatHall", "Dresser", 'N', -4.5f); W("GreatHall", "Mirror1", 'N', -4.5f, 1.2f); W("GreatHall", "Storage2", 'N', 4.5f); W("GreatHall", "Shelf1", 'N', -13, 1.6f);
        W("GreatHall", "Drawer2", 'S', -8); W("GreatHall", "Storage1", 'S', 8); W("GreatHall", "Mirror2", 'S', 0, 1.2f); W("GreatHall", "Drawer3", 'S', 0);
        W("GreatHall", "CornerLight", 'E', 6.5f);
        Cl("GreatHall", "CeilingLight", -3.5f, 0); Cl("GreatHall", "CeilingLight", 3.5f, 0);
        L("GreatHall", -3.5f, 0, warm, 6f, 9f, true, 0.3f, 0.2f); L("GreatHall", 3.5f, 0, warm, 6f, 9f, true, 0.4f, 0.3f);

        W("Library", "Storage1", 'E', -5.5f); W("Library", "Storage2", 'E', -3f); W("Library", "Storage1", 'E', 3f); W("Library", "Storage2", 'E', 5.5f);
        var dsk = W("Library", "Desk", 'N', -3.5f); A(dsk, "DeskLight"); C("Library", "Chair1", -3.5f, 6.0f, 270);
        W("Library", "Sofa", 'S', -3.5f); C("Library", "CoffeTable", 0.5f, 0f, 90); C("Library", "Chair2", 0.5f, 2.2f, 270); C("Library", "CornerLight", 5.0f, 7.8f, 0);
        Cl("Library", "Lamp", 0, 0); L("Library", 0, 0, cold, 4f, 7f, true, 0.5f, 0.4f);

        // ---- North band ----
        W("Bath", "Toilet", 'W', -3f); var van = W("Bath", "BathroomSink", 'W', 1f); W("Bath", "Mirror1", 'W', 1f, 1.2f);
        W("Bath", "MirrorLight", 'W', 1f, 2.0f); W("Bath", "ShowerFace", 'W', 4f, 2.0f); W("Bath", "ShowerTemperature", 'W', 4f, 1.2f);
        W("Bath", "Rack", 'N', 3f, 1.2f); W("Bath", "Storage2", 'S', 3f);
        A(van, "SoapDispenser", 0f, 0.2f);

        W("Kids", "SingleBed", 'E', -3f); W("Kids", "Drawer1", 'E', 3f); W("Kids", "Desk", 'W', 3f); C("Kids", "Chair2", -2.7f, 3f, 0); W("Kids", "Storage1", 'W', -3f);
        W("Kids", "Shelf1", 'S', 2.5f, 1.3f); C("Kids", "CornerSofa_pillowT", 0f, -2f, 20);
        W("Guest", "SingleBed", 'W', -3f); W("Guest", "BedsideTable", 'W', 0f); W("Guest", "Drawer3", 'W', 3.3f); W("Guest", "Dresser", 'N', 2.5f); W("Guest", "Mirror1", 'N', 2.5f, 1.2f);
        W("Guest", "Storage2", 'E', -3f); W("Guest", "BedsideLight", 'N', 4.5f, 0.9f);

        W("Laundry", "Storage1", 'E', -3f); W("Laundry", "Storage2", 'E', 3f); W("Laundry", "Drawer2", 'S', -3.5f); W("Laundry", "Drawer3", 'S', 3.5f);
        W("Laundry", "Shelf1", 'N', -3.5f, 1.6f); W("Laundry", "Minifridge", 'N', 3.5f);

        // ---- Far north ----
        W("Storage", "Storage1", 'W', -3.3f); W("Storage", "Storage1", 'W', 0f); W("Storage", "Storage2", 'W', 3.3f);
        W("Storage", "Wardrobe", 'N', -4f); W("Storage", "Storage2", 'N', 1.5f); W("Storage", "Storage1", 'N', 4f);
        W("Storage", "Drawer2", 'S', 4f); C("Storage", "Container3", 0f, 0.5f, 20);
        W("Playroom", "SingleBed", 'N', 1.6f); W("Playroom", "Shelf1", 'W', -3f, 0.8f); W("Playroom", "Shelf1", 'W', 3f, 1.4f); W("Playroom", "Drawer1", 'E', -3f); W("Playroom", "Drawer1", 'E', 3f);
        C("Playroom", "CoffeTable", 0f, -1.2f, 90); C("Playroom", "Chair2", -1.5f, -1.2f, 0); C("Playroom", "Chair2", 1.5f, -1.2f, 180);
        W("NorthHall", "Mirror1", 'N', 0, 1.2f); W("NorthHall", "Drawer3", 'N', 0); W("NorthHall", "MirrorLight", 'N', 0, 2.0f);
        L("NorthHall", 0, 3.5f, new Color(0.7f, 0.85f, 1f), 3f, 6f, true, 0.7f, 0.6f);
        var ofd = W("Office", "Desk", 'N', 0); A(ofd, "DeskLight"); C("Office", "Chair1", 0f, 2.2f, 270);
        W("Office", "Storage1", 'E', -3f); W("Office", "Drawer3", 'E', 3f); W("Office", "Dresser", 'W', -3f); W("Office", "Shelf1", 'W', 3f, 1.4f);
        L("Office", 0, 3.5f, pale, 1.8f, 4.5f, true, 0.5f, 0.35f, 1.3f);
        W("Boiler", "Stove", 'E', -2.2f); W("Boiler", "Fridge", 'E', 2.2f); W("Boiler", "SmokeVent", 'N', 0, 2.0f);
        W("Boiler", "Storage1", 'N', -5f); W("Boiler", "Storage2", 'N', 5f); W("Boiler", "Drawer2", 'S', -4.5f); W("Boiler", "Drawer3", 'S', 4.5f);
        C("Boiler", "Container4", -2f, 1f, 30); C("Boiler", "Container3", 1.5f, -0.8f, 80);
    }

    // A second pass: bigger pieces in the middle of rooms, so there is cover to hide behind and the rooms don't feel empty.
    static void Furnish2()
    {
        // entrance hall: two sitting areas either side of the arrival spot
        C("Entrance", "Sofa", -10.5f, 0f, 0); C("Entrance", "CoffeTable", -8.2f, 0f, 0); C("Entrance", "Chair2", -8.2f, 2.0f, 270); C("Entrance", "Chair2", -8.2f, -2.0f, 90);
        C("Entrance", "Sofa", 10.5f, 0f, 180); C("Entrance", "CoffeTable", 8.2f, 0f, 0); C("Entrance", "Chair2", 8.2f, 2.0f, 270); C("Entrance", "Chair2", 8.2f, -2.0f, 90);

        W("Dining", "Dresser", 'S', -6f); W("Dining", "Storage1", 'S', 2f); W("Dining", "Mirror3", 'S', -6f, 1.2f);
        C("Dining", "Chair1", -7.5f, 2.8f, 270); C("Dining", "CornerLight", -8.2f, -3.6f, 0);

        C("Gallery", "Chair1", -3.2f, 3.3f, 270); C("Gallery", "Chair1", 3.2f, -3.3f, 90);

        var kt = C("Kitchen", "LaunchTable", 5f, -2f, 90);
        if (kt != null)
        {
            Bounds t = WorldBounds(kt); float tx = t.center.x, tz = t.center.z;
            C2("DiningChair", tx - 0.75f, tz + 1.1f, 90); C2("DiningChair", tx + 0.75f, tz + 1.1f, 90);
            C2("DiningChair", tx - 0.75f, tz - 1.1f, 270); C2("DiningChair", tx + 0.75f, tz - 1.1f, 270);
        }

        W("Master", "Sofa", 'E', -5.5f); W("Master", "Drawer1", 'E', -2.6f); C("Master", "Chair2", 0f, 5.5f, 90); W("Master", "Storage2", 'S', 3.5f);

        // great hall: furniture ringed round the clear ritual space
        C("GreatHall", "Sofa", 0f, 7.6f, 90); C("GreatHall", "Sofa", 0f, -7.6f, 270);
        C("GreatHall", "Chair1", -9.5f, -6.5f, 0); C("GreatHall", "Chair1", 9.5f, 6.5f, 180); C("GreatHall", "CoffeTable", 10.5f, 4.5f, 0);
        C("GreatHall", "Chair2", 12.2f, 2.6f, 180); C("GreatHall", "Chair2", 12.2f, 6.4f, 180);
        C("GreatHall", "LaunchTable", -10f, -4.5f, 0);

        W("Library", "Storage1", 'S', 4.5f); W("Library", "Storage2", 'N', 4.5f); C("Library", "LaunchTable", 4.5f, -2.5f, 90); C("Library", "Chair2", 4.5f, -4.0f, 90);
        C("Library", "CornerLight", -5f, -7.8f, 0);

        C("Kids", "CoffeTable", 0f, 1.5f, 0); W("Kids", "Chair2", 'N', -3.5f); C("Kids", "Storage2", 0f, -3.2f, 90);
        W("Guest", "Chair1", 'N', 3.5f); C("Guest", "Sofa", 2.5f, 0f, 180);
        C("Laundry", "LaunchTable", 0f, 0.5f, 90); C("Laundry", "Container4", 0f, 0.5f, 10);
        C("Storage", "Storage1", -2f, -1.6f, 90); C("Storage", "Storage2", 2f, -1.6f, 90); C("Storage", "Storage1", -2f, 1.6f, 270); C("Storage", "Storage2", 2f, 1.6f, 270);
        C("Playroom", "CoffeTable", 0f, 2.2f, 90); C("Playroom", "Chair2", 0f, 3.2f, 90);
        C("Office", "CoffeTable", 0f, -1.2f, 90); C("Office", "Sofa", 0f, -3.6f, 270); W("Office", "Storage2", 'S', 3f);
        C("Boiler", "Storage1", -4f, 0f, 90); C("Boiler", "Storage2", 4f, 0f, 90); C("Boiler", "Drawer2", 0f, -3f, 0);
        C("Pantry", "Storage1", 4f, 2f, 90); C("Mudroom", "Storage1", 0f, 0.5f, 90);
    }

    // ---------------------------------------------------------------- navigation and points

    public static string BakeAndPlacePoints()
    {
        var sb = new System.Text.StringBuilder();
        if (rooms == null) { blocked = new List<Bounds>(); DefineLayout(); }   // after a recompile the layout data is gone
        var surface = GameObject.Find("NavMesh").GetComponent<Unity.AI.Navigation.NavMeshSurface>();
        var hidden = new List<GameObject>();
        foreach (var it in Object.FindObjectsByType<PickupItem>(FindObjectsSortMode.None))
            if (it.gameObject.activeSelf) { it.gameObject.SetActive(false); hidden.Add(it.gameObject); }
        try { surface.BuildNavMesh(); } finally { foreach (var h in hidden) h.SetActive(true); }

        string[] names = { "Mudroom", "Entrance", "Pantry", "Dining", "Gallery", "Kitchen", "Master", "GreatHall", "Library", "Bath", "Kids", "Landing", "Guest", "Laundry", "Storage", "Playroom", "NorthHall", "Office", "Boiler" };
        System.Func<float, float, Vector3?> snap = (x, z) =>
        {
            UnityEngine.AI.NavMeshHit hit;
            if (UnityEngine.AI.NavMesh.SamplePosition(new Vector3(x, 0f, z), out hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) return new Vector3(hit.position.x, 0f, hit.position.z);
            return null;
        };
        System.Func<string, Transform> fresh = n =>
        {
            var g = GameObject.Find(n); if (g == null) g = new GameObject(n);
            for (int i = g.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(g.transform.GetChild(i).gameObject);
            return g.transform;
        };

        // reachability from the arrival spot
        Vector3 start = snap(0, -22.5f).Value; int unreachable = 0;
        foreach (var n in names)
        {
            var r = rooms[n]; var c = snap(r.cx, r.cz);
            if (!c.HasValue) { sb.AppendLine("  !! no floor near the centre of " + n); unreachable++; continue; }
            var path = new UnityEngine.AI.NavMeshPath();
            UnityEngine.AI.NavMesh.CalculatePath(start, c.Value, UnityEngine.AI.NavMesh.AllAreas, path);
            if (path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) { sb.AppendLine("  !! " + n + " NOT reachable"); unreachable++; }
        }
        sb.AppendLine("rooms unreachable from the entrance: " + unreachable);

        var matParent = fresh("MaterialSpawnPoints"); var matList = new List<Transform>();
        foreach (var n in names)
        {
            var r = rooms[n]; float w = r.x1 - r.x0, d = r.z1 - r.z0;
            float[][] offs = { new[] { -w * 0.22f, -d * 0.2f }, new[] { w * 0.22f, d * 0.2f } };
            for (int k = 0; k < 2; k++)
            {
                var p = snap(r.cx + offs[k][0], r.cz + offs[k][1]); if (!p.HasValue) continue;
                var g = new GameObject("Item " + n + " " + (k + 1)); g.transform.SetParent(matParent, false); g.transform.position = p.Value; matList.Add(g.transform);
            }
        }
        var demParent = fresh("DemonSpawnPoints"); var demList = new List<Transform>();
        foreach (var n in new[] { "Boiler", "Storage", "Pantry", "Office", "Playroom", "Library" })
        {
            var r = rooms[n]; var p = snap(r.cx, r.cz); if (!p.HasValue) continue;
            var g = new GameObject("Demon " + n); g.transform.SetParent(demParent, false); g.transform.position = p.Value; demList.Add(g.transform);
        }
        var patParent = fresh("PatrolPoints"); int patCount = 0;
        System.Action<string, float, float> addPatrol = (n, x, z) =>
        {
            var p = snap(x, z); if (!p.HasValue) return;
            var g = new GameObject("Patrol " + n); g.transform.SetParent(patParent, false); g.transform.position = p.Value; g.AddComponent<PatrolPoint>(); patCount++;
        };
        foreach (var n in names) addPatrol(n, rooms[n].cx, rooms[n].cz);
        addPatrol("Entrance W", -9, -22.5f); addPatrol("Entrance E", 9, -22.5f); addPatrol("GreatHall NW", -9, 5); addPatrol("GreatHall SE", 9, -5);
        addPatrol("GreatHall NE", 9, 5); addPatrol("GreatHall SW", -9, -5); addPatrol("Kitchen E", 22, -13.5f); addPatrol("Master S", -21, -5);

        var gm = Object.FindFirstObjectByType<GameManager>();
        var so = new SerializedObject(gm);
        var ma = so.FindProperty("materialSpawnPoints"); ma.arraySize = matList.Count; for (int i = 0; i < matList.Count; i++) ma.GetArrayElementAtIndex(i).objectReferenceValue = matList[i];
        var da = so.FindProperty("demonSpawnPoints"); da.arraySize = demList.Count; for (int i = 0; i < demList.Count; i++) da.GetArrayElementAtIndex(i).objectReferenceValue = demList[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        var spawn = GameObject.Find("HouseSpawn"); spawn.transform.position = new Vector3(0, 1.05f, -22.5f);
        var sso = new SerializedObject(spawn.GetComponent<SpawnArea>()); sso.FindProperty("radius").floatValue = 3f; sso.ApplyModifiedPropertiesWithoutUndo();
        var items = Object.FindObjectsByType<PickupItem>(FindObjectsSortMode.None);
        for (int i = 0; i < items.Length; i++)
        {
            float rest = new SerializedObject(items[i]).FindProperty("restHeight").floatValue;
            var pt = matList[(i * 3) % matList.Count].position; items[i].transform.position = new Vector3(pt.x, rest, pt.z);
        }
        sb.AppendLine("item points: " + matList.Count + " | Glutton spawns: " + demList.Count + " | patrol points: " + patCount);
        return sb.ToString();
    }

    // a placement given in world coordinates (used for chairs around a table)
    static GameObject C2(string prop, float wx, float wz, float yaw)
    {
        var go = Spawn(prop); if (go == null) return null;
        go.transform.rotation = Quaternion.Euler(0, yaw, 0);
        Bounds b = WorldBounds(go);
        go.transform.position += new Vector3(wx - b.center.x, -b.min.y, wz - b.center.z);
        return Accept(go, true) ? go : null;
    }
}
#endif
