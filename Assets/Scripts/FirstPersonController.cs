using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Owner-authoritative movement: each player runs their own controller and a
// NetworkTransform (Authority Mode = Owner) replicates position to everyone else.
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private Camera playerCamera;
    [SerializeField] private AudioListener audioListener;

    [Header("Movement")]
    [SerializeField] private float walkSpeed = 5f;
    [SerializeField] private float sprintSpeed = 8f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float gravity = -20f;

    [Header("Look")]
    [SerializeField] private float mouseSensitivity = 0.1f;
    [SerializeField] private float maxPitch = 85f;

    [Header("Spawn")]
    [SerializeField] private float spawnRadius = 4f;

    private CharacterController controller;
    private float verticalVelocity;
    private float pitch;

    [Header("Knockdown")]
    [SerializeField] private float standingCameraHeight = 0.6f;
    [SerializeField] private float downedCameraHeight = -0.75f;

    [Header("Energy (sprint)")]
    [SerializeField] private float sprintDrainPerSecond = 25f;     // of 100, while sprinting and moving
    [SerializeField] private float walkRegenPerSecond = 8f;
    [SerializeField] private float restRegenPerSecond = 22f;       // standing still
    [SerializeField] private float exhaustedUntil = 20f;           // after hitting zero, sprint needs this much back
    private float energy = 100f;
    private bool exhausted;

    // The local player's controller and energy (0..1), used by the HUD.
    public static FirstPersonController Local { get; private set; }
    public float Energy01 => energy / 100f;

    [Header("Head bob")]
    [SerializeField] private float walkBobSpeed = 9f;      // steps per second (radians/sec)
    [SerializeField] private float sprintBobSpeed = 13f;
    [SerializeField] private float walkBobHeight = 0.035f;
    [SerializeField] private float sprintBobHeight = 0.065f;
    [SerializeField] private float bobSideways = 0.02f;
    private float bobTime;
    private float bobAmount;     // 0..1, fades in and out so the camera settles smoothly
    private float baseCameraY;
    private float bobTarget;
    private float bobSpeedNow;
    private float bobHeightNow;

    private PlayerHealth health;
    private Vector3 impulse;   // knockback that fades out over a moment

    // Set while the menu / lobby screen is up: the player body doesn't react to the keyboard or mouse.
    public static bool InputBlocked;

    private bool IsDowned => health != null && health.IsDowned.Value;

    // Pushes the player (used by hits). Applied on the owner's machine.
    public void AddImpulse(Vector3 velocity) => impulse += velocity;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        health = GetComponent<PlayerHealth>();
    }

    public override void OnNetworkSpawn()
    {
        // Remote players: no input, no camera, no local physics. Their position
        // comes from the NetworkTransform.
        if (!IsOwner)
        {
            controller.enabled = false;
            if (playerCamera != null) playerCamera.enabled = false;
            if (audioListener != null) audioListener.enabled = false;
            enabled = false;
            return;
        }

        // Everyone starts in the Van; spread players out so they don't spawn inside each other.
        if (SpawnArea.Van != null)
        {
            SetPosition(SpawnArea.Van.GetPoint(), Random.Range(0f, 360f));
        }
        else
        {
            Vector2 offset = Random.insideUnitCircle * spawnRadius;
            SetPosition(new Vector3(offset.x, 1f, offset.y), 0f);
        }

        if (cameraPivot != null) baseCameraY = cameraPivot.localPosition.y;
        Local = this;
        energy = 100f; exhausted = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public override void OnNetworkDespawn()
    {
        if (Local == this) Local = null;
    }

    // Called by the server (via PlayerInfo) when the case starts or ends.
    public void TeleportTo(Vector3 position, float yaw)
    {
        // Fade to black, move while the screen is black, then fade back in.
        teleporting = true;
        ScreenFader.Transition(() =>
        {
            SetPosition(position, yaw);
            verticalVelocity = 0f;
            impulse = Vector3.zero;
            pitch = 0f;
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.identity;
            teleporting = false;
        });
    }

    private bool teleporting;   // true from the start of a scene change until the player has been moved

    private void SetPosition(Vector3 position, float yaw)
    {
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        controller.enabled = true;

        // Tell other clients to snap instead of gliding across the map.
        var networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (networkTransform != null && IsSpawned && networkTransform.CanCommitToTransform)
            networkTransform.Teleport(position, rotation, transform.localScale);
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (keyboard == null || mouse == null) return;
        if (InputBlocked) return;

        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked
                 && !(UnityEngine.EventSystems.EventSystem.current != null
                      && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        if (Cursor.lockState == CursorLockMode.Locked)
            Look(mouse.delta.ReadValue());

        // A downed player's view drops to the floor.
        if (cameraPivot != null)
        {
            baseCameraY = Mathf.Lerp(baseCameraY, IsDowned ? downedCameraHeight : standingCameraHeight, 6f * Time.deltaTime);
        }

        if (!teleporting) Move(keyboard);
        ApplyHeadBob();
    }

    private void Look(Vector2 delta)
    {
        transform.Rotate(Vector3.up, delta.x * mouseSensitivity);

        pitch = Mathf.Clamp(pitch - delta.y * mouseSensitivity, -maxPitch, maxPitch);
        if (cameraPivot != null)
            cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    private void Move(Keyboard keyboard)
    {
        float x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        float z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        Vector3 input = Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f);

        bool downed = IsDowned;
        bool moving = input.sqrMagnitude > 0.01f;
        if (exhausted && energy >= exhaustedUntil) exhausted = false;
        bool sprinting = keyboard.leftShiftKey.isPressed && moving && !exhausted && !downed;
        if (sprinting)
        {
            energy -= sprintDrainPerSecond * Time.deltaTime;
            if (energy <= 0f) { energy = 0f; exhausted = true; sprinting = false; }
        }
        else
        {
            float regen = !moving ? restRegenPerSecond : walkRegenPerSecond;   // only slow recovery while walking
            energy = Mathf.Min(100f, energy + regen * Time.deltaTime);
        }
        float speed = sprinting ? sprintSpeed : walkSpeed;
        bool walking = !downed && input.sqrMagnitude > 0.01f && controller.isGrounded;
        bobTarget = walking ? 1f : 0f;
        bobSpeedNow = sprinting ? sprintBobSpeed : walkBobSpeed;
        bobHeightNow = sprinting ? sprintBobHeight : walkBobHeight;
        Vector3 horizontal = downed ? Vector3.zero : transform.TransformDirection(input) * speed;

        if (controller.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -2f;

        if (!downed && controller.isGrounded && keyboard.spaceKey.wasPressedThisFrame)
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);

        verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = horizontal + impulse + Vector3.up * verticalVelocity;
        impulse = Vector3.MoveTowards(impulse, Vector3.zero, 20f * Time.deltaTime);

        // Move in small steps so a long frame or a hard knockback can't carry the player through a thin wall.
        Vector3 step = velocity * Time.deltaTime;
        int pieces = Mathf.Max(1, Mathf.CeilToInt(step.magnitude / 0.3f));
        for (int i = 0; i < pieces; i++)
            controller.Move(step / pieces);
    }

    // Bounces the camera up and down (and a little side to side) in time with the steps.
    private void ApplyHeadBob()
    {
        if (cameraPivot == null) return;
        bobAmount = Mathf.MoveTowards(bobAmount, bobTarget, 6f * Time.deltaTime);
        if (bobAmount > 0f) bobTime += Time.deltaTime * bobSpeedNow;

        float y = Mathf.Abs(Mathf.Sin(bobTime)) * bobHeightNow * bobAmount;
        float x = Mathf.Cos(bobTime) * bobSideways * bobAmount;
        cameraPivot.localPosition = new Vector3(x, baseCameraY + y, cameraPivot.localPosition.z);
    }
}
