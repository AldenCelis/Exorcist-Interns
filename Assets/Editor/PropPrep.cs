#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Turns the interior pack's prefabs into game-ready copies:
//   - realistic scale (the pack is about 1.6x too big for our world)
//   - heavy meshes reduced to a triangle budget (some props are 300,000 to 500,000 triangles)
//   - all the original colliders replaced by one simple box (cheap physics, simple navmesh obstacle)
//   - marked static, so they can be batched and occlusion-culled
// The originals in Assets/nappin are never changed (apart from the material conversion done earlier).
public static class PropPrep
{
    public const string SourceFolder = "Assets/nappin/HouseInteriorPack/Prefabs";
    public const string OutFolder = "Assets/HouseProps";
    public const float PropScale = 0.75f;       // was 0.62; raised so furniture feels right next to the 2 m player
    public const int TriangleBudget = 12000;      // per prop, after reduction
    public const float ColliderMinSize = 0.5f;    // props smaller than this (in metres) get no collider

    public static string PrepareAll()
    {
        EnsureFolder(OutFolder);
        EnsureFolder(OutFolder + "/Meshes");
        EnsureFolder(OutFolder + "/Prefabs");

        var report = new System.Text.StringBuilder();
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { SourceFolder });
        long before = 0, after = 0;
        foreach (var g in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(g);
            string name = System.IO.Path.GetFileNameWithoutExtension(path).Replace("(Prb)", "");
            int tb, ta; float h; Vector3 size;
            Prepare(path, name, out tb, out ta, out size);
            before += tb; after += ta;
            report.AppendLine(name.PadRight(22) + tb.ToString().PadLeft(8) + " ->" + ta.ToString().PadLeft(7) + " tris   size " + size.x.ToString("F2") + " x " + size.y.ToString("F2") + " x " + size.z.ToString("F2"));
        }
        AssetDatabase.SaveAssets();
        report.AppendLine("TOTAL if one of each: " + before + " -> " + after + " triangles");
        return report.ToString();
    }

    static void Prepare(string srcPath, string name, out int trisBefore, out int trisAfter, out Vector3 sizeMetres)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        inst.transform.position = Vector3.zero;

        foreach (var c in inst.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);

        // count, then reduce if over budget
        var filters = inst.GetComponentsInChildren<MeshFilter>();
        trisBefore = 0;
        foreach (var f in filters) if (f.sharedMesh != null) trisBefore += f.sharedMesh.triangles.Length / 3;
        trisAfter = 0;
        for (int i = 0; i < filters.Length; i++)
        {
            var mesh = filters[i].sharedMesh;
            if (mesh == null) continue;
            int meshTris = mesh.triangles.Length / 3;
            if (trisBefore > TriangleBudget)
            {
                int target = Mathf.Max(300, Mathf.RoundToInt(meshTris * (float)TriangleBudget / trisBefore));
                var simple = MeshReducer.Reduce(mesh, target);
                if (simple != mesh)
                {
                    string meshPath = OutFolder + "/Meshes/" + name + "_" + i + ".asset";
                    AssetDatabase.DeleteAsset(meshPath);
                    simple.name = name + "_" + i;
                    AssetDatabase.CreateAsset(simple, meshPath);
                    filters[i].sharedMesh = simple;
                    mesh = simple;
                }
            }
            trisAfter += mesh.triangles.Length / 3;
        }

        // wrapper root: identity at scale 1 while measuring, then scaled down
        var wrapper = new GameObject("HP_" + name);
        inst.transform.SetParent(wrapper.transform, true);
        var rs = inst.GetComponentsInChildren<Renderer>();
        Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        sizeMetres = b.size * PropScale;

        // Pendant lights hang from the ceiling. Left at full size their cords would dangle down to head height,
        // so they get a shorter cord (squashed vertically) and no collider.
        bool hanging = name == "CeilingLight" || name == "RoomLight" || name == "Lamp";
        float yScale = PropScale;
        if (hanging)
        {
            const float maxHangingHeight = 0.9f;
            if (sizeMetres.y > maxHangingHeight) yScale = PropScale * maxHangingHeight / sizeMetres.y;
            sizeMetres.y = Mathf.Min(sizeMetres.y, maxHangingHeight);
        }
        else if (Mathf.Max(sizeMetres.x, sizeMetres.y, sizeMetres.z) >= ColliderMinSize)
        {
            var box = wrapper.AddComponent<BoxCollider>();
            box.center = b.center; box.size = b.size;
        }
        wrapper.transform.localScale = new Vector3(PropScale, yScale, PropScale);

        const StaticEditorFlags flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.NavigationStatic;
        foreach (var t in wrapper.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags);

        PrefabUtility.SaveAsPrefabAsset(wrapper, OutFolder + "/Prefabs/HP_" + name + ".prefab");
        Object.DestroyImmediate(wrapper);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace("\\", "/");
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}

// Reduces a mesh by "vertex clustering": vertices that sit in the same small 3D cell (and at about the
// same UV) are merged into one, and triangles that collapse are dropped. It's crude, but these props are
// flat-colour gradient textures, so it looks fine and it is fast and predictable.
public static class MeshReducer
{
    public static Mesh Reduce(Mesh src, int targetTriangles)
    {
        int srcTris = src.triangles.Length / 3;
        if (srcTris <= targetTriangles) return src;

        var verts = src.vertices; var norms = src.normals; var uvs = src.uv;
        bool hasN = norms.Length == verts.Length, hasUV = uvs.Length == verts.Length;
        Bounds b = src.bounds;
        float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));

        float lo = maxDim / 4000f, hi = maxDim / 3f;
        Mesh best = null;
        for (int iter = 0; iter < 18; iter++)
        {
            float mid = (lo + hi) * 0.5f;
            Mesh m = Cluster(src, verts, norms, uvs, hasN, hasUV, mid);
            if (m.triangles.Length / 3 > targetTriangles) { lo = mid; Object.DestroyImmediate(m); }
            else { hi = mid; if (best != null) Object.DestroyImmediate(best); best = m; }
        }
        return best != null ? best : Cluster(src, verts, norms, uvs, hasN, hasUV, hi);
    }

    static Mesh Cluster(Mesh src, Vector3[] verts, Vector3[] norms, Vector2[] uvs, bool hasN, bool hasUV, float cell)
    {
        Vector3 min = src.bounds.min;
        var map = new Dictionary<(int, int, int, int, int), int>();
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var count = new List<int>();
        var remap = new int[verts.Length];

        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 v = verts[i];
            int qx = Mathf.FloorToInt((v.x - min.x) / cell), qy = Mathf.FloorToInt((v.y - min.y) / cell), qz = Mathf.FloorToInt((v.z - min.z) / cell);
            int qu = 0, qv = 0;
            if (hasUV) { qu = Mathf.RoundToInt(uvs[i].x * 24f); qv = Mathf.RoundToInt(uvs[i].y * 24f); }
            var key = (qx * 73856093 ^ qy * 19349663 ^ qz * 83492791, qx + qy * 1031 + qz * 104729, qu, qv, hasN ? Mathf.RoundToInt(norms[i].y * 2f) : 0);
            int index;
            if (!map.TryGetValue(key, out index))
            {
                index = pos.Count; map[key] = index;
                pos.Add(Vector3.zero); nrm.Add(Vector3.zero); uv.Add(Vector2.zero); count.Add(0);
            }
            pos[index] += v; if (hasN) nrm[index] += norms[i]; if (hasUV) uv[index] += uvs[i]; count[index]++;
            remap[i] = index;
        }
        for (int i = 0; i < pos.Count; i++)
        {
            pos[i] /= count[i]; uv[i] /= count[i];
            if (hasN) nrm[i] = nrm[i].sqrMagnitude > 1e-8f ? nrm[i].normalized : Vector3.up;
        }

        var mesh = new Mesh { indexFormat = pos.Count > 60000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
        mesh.SetVertices(pos);
        if (hasN) mesh.SetNormals(nrm);
        if (hasUV) mesh.SetUVs(0, uv);
        mesh.subMeshCount = src.subMeshCount;
        var seen = new HashSet<(int, int, int)>();
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var tris = src.GetTriangles(s);
            var outTris = new List<int>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = remap[tris[t]], b = remap[tris[t + 1]], c = remap[tris[t + 2]];
                if (a == b || b == c || a == c) continue;
                // same triangle twice (any rotation of the same winding) -> keep one
                (int, int, int) k = (a, b, c);
                if (b < a && b < c) k = (b, c, a); else if (c < a && c < b) k = (c, a, b);
                if (!seen.Add(k)) continue;
                outTris.Add(a); outTris.Add(b); outTris.Add(c);
            }
            mesh.SetTriangles(outTris, s);
        }
        mesh.RecalculateBounds();
        if (!hasN) mesh.RecalculateNormals();
        return mesh;
    }
}
#endif
