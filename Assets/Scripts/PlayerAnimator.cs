using Unity.Netcode;
using UnityEngine;

// Drives the character model's animation, the same way on every machine:
//   - how fast the player is moving (measured from their position, which the network already syncs)
//     picks idle / walk / run in the animator, so other players see you actually run
//   - being downed plays the death animation, and getting back up (a new case) plays the reverse
// You never see your own body in first person, so your own copy of the model is hidden. Everyone
// else's copy of you is visible.
public class PlayerAnimator : NetworkBehaviour
{
    [SerializeField] private Animator animator;
    [Tooltip("Positions jumping farther than this in one frame are teleports, not running.")]
    [SerializeField] private float teleportDistance = 2f;

    private static readonly int SpeedParam = Animator.StringToHash("Speed");
    private static readonly int DownParam = Animator.StringToHash("Down");

    private PlayerHealth health;
    private Vector3 lastPosition;
    private float smoothedSpeed;

    private void Awake()
    {
        health = GetComponent<PlayerHealth>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        lastPosition = transform.position;

        if (animator != null)
        {
            animator.applyRootMotion = false;                              // the player controller does the moving
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;      // so a held item still follows the hand off-screen
        }
    }

    public override void OnNetworkSpawn()
    {
        // The owner looks out of this body, so don't draw it (or let it block their own flashlight's shadows).
        if (animator == null) return;
        foreach (var r in animator.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = !IsOwner;
            r.shadowCastingMode = IsOwner ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
        }
        lastPosition = transform.position;
    }

    private void Update()
    {
        if (animator == null || !IsSpawned) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 delta = transform.position - lastPosition;
        delta.y = 0f;
        lastPosition = transform.position;

        float instant = delta.magnitude > teleportDistance ? 0f : delta.magnitude / dt;
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, instant, 12f * dt);

        animator.SetFloat(SpeedParam, smoothedSpeed);
        animator.SetBool(DownParam, health != null && health.IsDowned.Value);
    }
}
