using System.Collections.Generic;
using UnityEngine;

// A spot the Glutton wanders between while patrolling the house.
public class PatrolPoint : MonoBehaviour
{
    public static readonly List<PatrolPoint> All = new List<PatrolPoint>();

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.4f, 0.1f);
        Gizmos.DrawWireSphere(transform.position, 0.4f);
    }
}
