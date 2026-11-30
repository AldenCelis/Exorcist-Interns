using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Every grain of poured salt, as one server-owned NetworkList of floor positions.
// Late joiners receive the whole list on connect, so everyone sees the same lines.
// Rituals can later ask "is there a salt circle around this?" via CountNear.
public class SaltCanvas : NetworkBehaviour
{
    public static SaltCanvas Instance { get; private set; }

    [SerializeField] private GameObject markPrefab;
    [SerializeField] private int maxMarks = 300;

    private NetworkList<Vector3> marks;
    private readonly List<GameObject> visuals = new List<GameObject>();

    private void Awake()
    {
        Instance = this;
        marks = new NetworkList<Vector3>();
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    public override void OnNetworkSpawn()
    {
        marks.OnListChanged += OnMarksChanged;
        Rebuild();
    }

    public override void OnNetworkDespawn()
    {
        marks.OnListChanged -= OnMarksChanged;
        ClearVisuals();
    }

    // ---- Server ----

    public void ServerAddMark(Vector3 position)
    {
        if (!IsServer) return;
        if (marks.Count >= maxMarks) marks.RemoveAt(0);   // oldest salt scuffs away
        marks.Add(position);
    }

    public void ServerClear()
    {
        if (IsServer) marks.Clear();
    }

    // How many marks lie between two distances of a centre point (for ritual checks).
    public int CountNear(Vector3 center, float minRadius, float maxRadius)
    {
        int count = 0;
        center.y = 0f;
        for (int i = 0; i < marks.Count; i++)
        {
            Vector3 m = marks[i]; m.y = 0f;
            float d = Vector3.Distance(m, center);
            if (d >= minRadius && d <= maxRadius) count++;
        }
        return count;
    }

    // ---- Visuals (every client) ----

    private void OnMarksChanged(NetworkListEvent<Vector3> e)
    {
        switch (e.Type)
        {
            case NetworkListEvent<Vector3>.EventType.Add:
                AddVisual(e.Value);
                break;
            case NetworkListEvent<Vector3>.EventType.RemoveAt:
                if (e.Index < visuals.Count)
                {
                    Destroy(visuals[e.Index]);
                    visuals.RemoveAt(e.Index);
                }
                break;
            case NetworkListEvent<Vector3>.EventType.Clear:
                ClearVisuals();
                break;
            default:
                Rebuild();
                break;
        }
    }

    private void Rebuild()
    {
        ClearVisuals();
        for (int i = 0; i < marks.Count; i++) AddVisual(marks[i]);
    }

    private void AddVisual(Vector3 position)
    {
        if (markPrefab == null) return;
        var go = Instantiate(markPrefab, position + Vector3.up * 0.006f,
            Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        float s = Random.Range(0.8f, 1.2f);
        go.transform.localScale = Vector3.Scale(go.transform.localScale, new Vector3(s, 1f, s));
        visuals.Add(go);
    }

    private void ClearVisuals()
    {
        foreach (var v in visuals) if (v != null) Destroy(v);
        visuals.Clear();
    }
}
