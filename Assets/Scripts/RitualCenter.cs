using UnityEngine;

// Marks the middle of the ritual: where salt must be poured and incense lit.
public class RitualCenter : MonoBehaviour
{
    public static RitualCenter Instance { get; private set; }

    public static Vector3 Position => Instance != null ? Instance.transform.position : Vector3.zero;

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
