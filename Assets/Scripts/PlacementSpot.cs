using System.Collections.Generic;
using UnityEngine;

// A marked circle on the floor where a candle can be placed. Registered statically
// so the server can look the nearest one up from a raycast hit.
public class PlacementSpot : MonoBehaviour
{
    public static readonly List<PlacementSpot> All = new List<PlacementSpot>();

    [SerializeField] private float radius = 0.6f;
    [Tooltip("Matches the circle names in the RitualTextBank: 0 = red, 1 = blue, 2 = green.")]
    [SerializeField] private int id;

    public int Id => id;

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    public static PlacementSpot FindNear(Vector3 point)
    {
        foreach (var spot in All)
            if (FlatDistance(point, spot.transform.position) <= spot.radius)
                return spot;
        return null;
    }

    public bool IsOccupied
    {
        get
        {
            foreach (var item in PickupItem.All)
                if (!item.IsHeld && !item.IsEaten && item.GetComponent<CandleItem>() != null
                    && FlatDistance(item.transform.position, transform.position) < 0.25f)
                    return true;
            return false;
        }
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}
