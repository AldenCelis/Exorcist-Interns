using UnityEngine;

// Makes a menu prop breathe: a slow float and a little sway, plus an optional turn toward the mouse.
public class MenuIdle : MonoBehaviour
{
    [SerializeField] private float bobHeight = 0.06f;
    [SerializeField] private float bobSpeed = 0.7f;
    [SerializeField] private float swayDegrees = 4f;

    private Vector3 basePos;
    private Quaternion baseRot;

    private void Awake()
    {
        basePos = transform.localPosition;
        baseRot = transform.localRotation;
    }

    private void Update()
    {
        float t = Time.unscaledTime;
        transform.localPosition = basePos + Vector3.up * (Mathf.Sin(t * bobSpeed * 2f) * bobHeight);
        transform.localRotation = baseRot * Quaternion.Euler(Mathf.Sin(t * bobSpeed * 1.3f) * swayDegrees * 0.4f, Mathf.Sin(t * bobSpeed) * swayDegrees, 0f);
    }
}
