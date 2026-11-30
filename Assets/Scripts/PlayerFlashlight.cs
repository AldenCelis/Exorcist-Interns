using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Each player's flashlight. L toggles it.
//   - The beam points where the player looks. The owner reads their own camera pitch; everyone else
//     gets the pitch over the network (a small owner-written value), so teammates see where you point.
//   - On/off is synced too, so other players see your light go off.
//   - Only the owner's light casts shadows (cheap, and it stops light leaking through walls on their screen).
//     Other players' lights are plain cones, plus a faint visible beam so you can see where they're pointing.
//   - Near the Glutton the light flickers and nearly dies. It gets worse the closer it is.
//   - A downed player's light goes out.
public class PlayerFlashlight : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private Transform pivot;          // turns up and down with the player's view
    [SerializeField] private Light spot;
    [SerializeField] private MeshFilter beamFilter;    // faint visible cone, shown to other players only
    [SerializeField] private Transform cameraPivot;    // the owner's camera pivot (where they look)

    [Header("Settings")]
    [SerializeField] private Key toggleKey = Key.L;
    [SerializeField] private float baseIntensity = 6f;
    [Tooltip("Within this distance of the Glutton the light starts to flicker.")]
    [SerializeField] private float flickerRange = 10f;
    [SerializeField] private float beamLength = 9f;
    [SerializeField] private float beamHalfAngle = 17f;

    private readonly NetworkVariable<bool> isOn = new NetworkVariable<bool>(
        true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private readonly NetworkVariable<float> pitch = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    private PlayerHealth health;
    private float seed;
    private float smoothedPitch;
    private float lastSentPitch;
    private float nextSend;

    private void Awake()
    {
        health = GetComponent<PlayerHealth>();
        seed = Random.value * 100f;
        if (beamFilter != null) beamFilter.sharedMesh = BuildBeamMesh(beamLength, beamHalfAngle);
    }

    public override void OnNetworkSpawn()
    {
        // Only the player's own light casts shadows; the rest are cheap unshadowed cones.
        spot.shadows = IsOwner ? LightShadows.Hard : LightShadows.None;
        spot.intensity = baseIntensity;
        if (!IsOwner) spot.range = Mathf.Min(spot.range, 10f);   // teammates' beams: shorter, so they don't leak far
        isOn.OnValueChanged += OnToggled;
        Apply();
    }

    public override void OnNetworkDespawn()
    {
        isOn.OnValueChanged -= OnToggled;
    }

    private void OnToggled(bool previous, bool current) => Apply();

    private bool IsLit => isOn.Value && !(health != null && health.IsDowned.Value);

    private void Apply()
    {
        bool lit = IsLit;
        spot.enabled = lit;
        if (beamFilter != null) beamFilter.gameObject.SetActive(lit && !IsOwner);
    }

    private void Update()
    {
        if (!IsSpawned) return;

        if (IsOwner)
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && !FirstPersonController.InputBlocked && keyboard[toggleKey].wasPressedThisFrame && Cursor.lockState == CursorLockMode.Locked
                && !(health != null && health.IsDowned.Value))
                isOn.Value = !isOn.Value;

            // Share where we are looking, a few times a second and only when it changed.
            if (cameraPivot != null && Time.time >= nextSend)
            {
                float p = NormalizeAngle(cameraPivot.localEulerAngles.x);
                if (Mathf.Abs(p - lastSentPitch) > 1f)
                {
                    lastSentPitch = p;
                    pitch.Value = p;
                }
                nextSend = Time.time + 0.1f;
            }
        }

        // A downed player's light goes out (checked here because health changes on its own).
        bool lit = IsLit;
        if (spot.enabled != lit) Apply();
        if (!lit) return;

        // Flicker near the Glutton.
        float distance = Glutton.NearestDistance(transform.position);
        float strength = Mathf.Clamp01(1f - distance / flickerRange);
        float multiplier = 1f;
        if (strength > 0f)
        {
            float n = Mathf.PerlinNoise(Time.time * 16f, seed);
            multiplier = 1f - strength * Mathf.Clamp01((0.6f - n) * 3f) * 0.95f;
        }
        spot.intensity = baseIntensity * multiplier;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || pivot == null) return;

        if (IsOwner && cameraPivot != null)
        {
            pivot.localRotation = cameraPivot.localRotation;      // exactly where the camera looks
        }
        else
        {
            smoothedPitch = Mathf.LerpAngle(smoothedPitch, pitch.Value, 12f * Time.deltaTime);
            pivot.localRotation = Quaternion.Euler(smoothedPitch, 0f, 0f);
        }
    }

    private static float NormalizeAngle(float degrees)
    {
        return degrees > 180f ? degrees - 360f : degrees;
    }

    // A faint cone from the light, brightest at the lamp and fading to nothing. Vertex alpha drives the fade.
    private static Mesh BuildBeamMesh(float length, float halfAngleDegrees)
    {
        const int segments = 24;
        float radius = Mathf.Tan(halfAngleDegrees * Mathf.Deg2Rad) * length;

        var vertices = new Vector3[segments + 2];
        var colors = new Color[segments + 2];
        var triangles = new int[segments * 3 * 2];

        vertices[0] = Vector3.zero;                                // the lamp
        colors[0] = new Color(1f, 1f, 1f, 0.9f);
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            vertices[i + 1] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, length);
            colors[i + 1] = new Color(1f, 1f, 1f, 0f);            // fades out at the far end
        }
        vertices[segments + 1] = new Vector3(0f, 0f, length);      // centre of the far end (unused face)
        colors[segments + 1] = new Color(1f, 1f, 1f, 0f);

        for (int i = 0; i < segments; i++)
        {
            int a = i + 1;
            int b = (i + 1) % segments + 1;
            int t = i * 6;
            triangles[t] = 0; triangles[t + 1] = a; triangles[t + 2] = b;       // outside face
            triangles[t + 3] = 0; triangles[t + 4] = b; triangles[t + 5] = a;   // and the inside (the material is double-sided anyway)
        }

        var mesh = new Mesh { name = "FlashlightBeam" };
        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }
}
