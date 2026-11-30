using UnityEngine;

// A circular area players are placed in: the Van (lobby) or the House (case).
// Registered statically so the player prefab doesn't need scene references.
public class SpawnArea : MonoBehaviour
{
    public enum Kind { Van, House }

    public static SpawnArea Van { get; private set; }
    public static SpawnArea House { get; private set; }

    [SerializeField] private Kind kind;
    [SerializeField] private float radius = 3f;

    private void Awake()
    {
        if (kind == Kind.Van) Van = this; else House = this;
    }

    private void OnDestroy()
    {
        if (Van == this) Van = null;
        if (House == this) House = null;
    }

    public Vector3 GetPoint()
    {
        Vector2 o = Random.insideUnitCircle * radius;
        return transform.position + new Vector3(o.x, 0f, o.y);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = kind == Kind.Van ? Color.cyan : Color.green;
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}
