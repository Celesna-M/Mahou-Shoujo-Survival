using System;
using UnityEngine;

/// <summary>
/// MovementSystem: Build-Proof Third-Person Player Movement & Dodge Controller (Zero-GC Hot Path).
/// - Unified input via PlayerInputReader (full KB+M & Gamepad analog walk/run magnitude support).
/// - Frame-rate-independent rotation smoothing (1 - Exp(-k * dt)) and smooth combat displacement (lunge/knockback).
/// - Removed LateUpdate SphereCast camera fighting (CinemachineDeoccluder & CM_LockOn AvoidObstacles handle walls cleanly).
/// - Safe ground-check fall rescue (supports ramps & multi-level arenas without invisible flat floor planes).
/// </summary>
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Legacy Visual Switcher (Optional — Prefer PlayerCharacterLoader)")]
    [Tooltip("Element 0 = Hikari, Element 1 = Akane, Element 2 = Shiro (leave empty when using PlayerCharacterLoader).")]
    [SerializeField] private GameObject[] characterVisualModels;

    [Header("Movement Settings")]
    [Tooltip("Base locomotion run speed in meters/sec.")]
    [SerializeField] private float moveSpeed = 5.0f;
    [Tooltip("Free-look character turn smoothing time (seconds).")]
    [SerializeField] private float rotationSmoothTime = 0.08f;
    [Tooltip("Lock-on strafe facing exponential smoothing speed.")]
    [SerializeField] private float lockOnFacingSpeed = 15f;
    [Tooltip("Animator float damping time (seconds) for smooth HoYoverse start/stop locomotion inertia.")]
    [SerializeField] private float animatorMoveDampTime = 0.08f;

    [Header("1. Anti-Fall-Through-Map Safety")]
    [Tooltip("Rescues the player if pushed below the kill-plane / floor void without blocking ramps or stairs.")]
    [SerializeField] private bool preventFallingThroughMap = true;
    [Tooltip("Maximum vertical drop below last safe grounded Y with no floor detected before snapping back.")]
    [SerializeField] private float voidRescueDropThreshold = 6.0f;
    [SerializeField] private LayerMask groundSafetyLayers;

    [Header("2. Dodge & Perfect-Dodge I-Frame Settings")]
    [SerializeField] private float dodgeSpeed = 14f;
    [SerializeField] private float dodgeDuration = 0.35f;
    [SerializeField] private float iFrameDuration = 0.22f;
    [SerializeField] private float dodgeStaminaCost = 20f;
    [SerializeField] private float dodgeCooldown = 0.2f;

    [Header("2.1 Dash & Movement Wall Safety")]
    [Tooltip("Layers checked by forward CapsuleCast during Dash and Combat Lunges (defaults to Default | Ground | Obstacle / all non-Player/Enemy/UI layers when empty).")]
    [SerializeField] private LayerMask dashWallLayers;
    [Tooltip("Stop-distance skin (meters) kept short of any solid wall hit by the forward dash CapsuleCast.")]
    [Min(0.02f)] [SerializeField] private float dashWallStopSkin = 0.12f;
    [Tooltip("Surface normals with normal.y below this threshold are treated as blocking walls rather than walkable floor slopes.")]
    [Range(0.2f, 0.9f)] [SerializeField] private float wallNormalMaxY = 0.65f;

    [Header("3. Gravity")]
    [SerializeField] private float gravityAcceleration = -24f;
    [SerializeField] private float maxFallSpeed = -18f;

    [Header("4. References")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private Animator animator;

    private CharacterController controller;
    private PlayerInputReader inputReader;
    private PlayerStamina stamina;
    private PlayerLockOn playerLockOn;
    private PlayerCombat playerCombat;
    private PlayerHealth playerHealth;
    private PlayerStateMachine stateMachine;

    private Vector2 moveInput;
    private bool isDodging;
    private float dodgeTimer;
    private float cooldownTimer;
    private Vector3 dodgeDirection;
    private float verticalVelocity;
    private float currentYawVelocity;
    private bool externalInvincible;
    private float lastSafeGroundY;
    private Vector3 lastSafePosition;
    private bool isGroundedCached = true;
    private float moveSpeedMultiplier = 1.0f;

    // Pre-allocated hit buffer for Zero-GC forward dash/displacement wall CapsuleCast
    private readonly RaycastHit[] dashWallHits = new RaycastHit[16];

    // Smooth combat displacement (e.g., melee lunge / counter dash)
    private Vector3 pendingDisplacementDir;
    private float pendingDisplacementSpeed;
    private float pendingDisplacementTimer;

    public static event Action<Transform> OnPlayerSpawned;

    public bool IsInvincible => externalInvincible || (isDodging && DodgeElapsed <= iFrameDuration);
    public bool IsDodging => isDodging;
    public float DodgeElapsed => isDodging ? Mathf.Max(0f, dodgeDuration - dodgeTimer) : float.MaxValue;
    public float DodgeDuration => dodgeDuration;
    public float IFrameDuration => iFrameDuration;
    public bool CanMove { get; set; } = true;
    public float MoveSpeedMultiplier
    {
        get => moveSpeedMultiplier;
        set => moveSpeedMultiplier = Mathf.Clamp(value, 0.1f, 2.0f);
    }

    public Vector2 MoveInput => moveInput;
    public bool IsMoving => CanMove && !isDodging && moveInput.sqrMagnitude >= 0.01f;
    public bool IsGrounded => isGroundedCached;
    public Animator Animator => animator;
    public InputSystem_Actions InputActions => inputReader != null ? inputReader.RawActions : null;
    public PlayerInputReader InputReader => inputReader;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        OnPlayerSpawned = null;
    }

    public void SetCameraTransform(Transform camTransform)
    {
        if (camTransform != null)
        {
            cameraTransform = camTransform;
        }
    }

    public void ConfigureCharacterStats(Animator targetAnimator, float targetMoveSpeed)
    {
        if (targetAnimator != null)
        {
            animator = targetAnimator;
            animator.applyRootMotion = false;
        }
        if (targetMoveSpeed > 0.1f)
        {
            moveSpeed = targetMoveSpeed;
        }
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        inputReader = GetOrAddComponent<PlayerInputReader>();
        stamina = GetComponent<PlayerStamina>();
        playerLockOn = GetComponent<PlayerLockOn>();
        playerCombat = GetComponent<PlayerCombat>();
        playerHealth = GetComponent<PlayerHealth>();
        stateMachine = GetOrAddComponent<PlayerStateMachine>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);

        if (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
            cameraTransform = PersistentPlayerCameraRig.Instance.MainCamera.transform;
        else if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        if (GameProgressionManager.Instance != null)
        {
            if (GameProgressionManager.Instance.HasSelectedCharacter && GameProgressionManager.Instance.SelectedCharacterMoveSpeed > 0.1f)
            {
                moveSpeed = GameProgressionManager.Instance.SelectedCharacterMoveSpeed;
            }
            if (GameProgressionManager.Instance.BonusDodgeCostReduction > 0f)
            {
                dodgeStaminaCost = Mathf.Max(5f, dodgeStaminaCost - GameProgressionManager.Instance.BonusDodgeCostReduction);
            }
        }

        if (controller != null)
        {
            controller.detectCollisions = true;
        }

        if (groundSafetyLayers.value == 0)
        {
            groundSafetyLayers = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        }

        if (dashWallLayers.value == 0)
        {
            dashWallLayers = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        }

        if (animator != null && animator.applyRootMotion)
            animator.applyRootMotion = false;

        lastSafeGroundY = transform.position.y;
        lastSafePosition = transform.position;
        ActivateSelectedCharacterVisualModel();
        IgnoreSelfCollisions();
    }

    private T GetOrAddComponent<T>() where T : Component
    {
        T comp = GetComponent<T>();
        return comp != null ? comp : gameObject.AddComponent<T>();
    }

    private void ActivateSelectedCharacterVisualModel()
    {
        if (characterVisualModels == null || characterVisualModels.Length == 0) return;

        int selectedIdx = GameProgressionManager.Instance != null
            ? Mathf.Clamp(GameProgressionManager.Instance.SelectedCharacterIndex, 0, characterVisualModels.Length - 1)
            : 0;

        bool anyAssigned = false;
        for (int i = 0; i < characterVisualModels.Length; i++)
        {
            if (characterVisualModels[i] != null)
            {
                anyAssigned = true;
                break;
            }
        }
        if (!anyAssigned) return;

        for (int i = 0; i < characterVisualModels.Length; i++)
        {
            if (characterVisualModels[i] != null)
            {
                bool active = (i == selectedIdx);
                characterVisualModels[i].SetActive(active);
                if (active)
                {
                    Animator modelAnim = characterVisualModels[i].GetComponentInChildren<Animator>(true);
                    if (modelAnim != null) animator = modelAnim;
                }
            }
        }
    }

    private void IgnoreSelfCollisions()
    {
        if (controller == null) return;

        Collider[] myColliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < myColliders.Length; i++)
        {
            Collider col = myColliders[i];
            if (col != null && col != controller && !col.isTrigger)
            {
                Physics.IgnoreCollision(controller, col, true);
            }
        }
    }

    private void Start()
    {
        OnPlayerSpawned?.Invoke(transform);
    }

    private void OnEnable()
    {
        if (inputReader != null)
        {
            inputReader.OnDodgePressed += HandleDodgeRequested;
        }
    }

    private void OnDisable()
    {
        if (inputReader != null)
        {
            inputReader.OnDodgePressed -= HandleDodgeRequested;
        }
        isDodging = false;
        pendingDisplacementTimer = 0f;
    }

    private void HandleDodgeRequested()
    {
        PerformDodge();
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed)
        {
            moveInput = Vector2.zero;
            UpdateAnimatorParameters(Vector3.zero);
            return;
        }

        if (playerHealth != null && playerHealth.IsDead)
        {
            moveInput = Vector2.zero;
            UpdateAnimatorParameters(Vector3.zero);
            return;
        }

        if (cooldownTimer > 0f)
            cooldownTimer -= Time.deltaTime;

        // Check buffered dodge (allows crisp dodge-cancel right as HitStagger escape or Attack window opens)
        if (inputReader != null && inputReader.HasBufferedDodge && !isDodging && cooldownTimer <= 0f)
        {
            if (TryPerformDodge())
            {
                inputReader.ConsumeBufferedDodge();
            }
        }

        if (playerCombat != null && playerCombat.IsUsingSkill)
        {
            moveInput = Vector2.zero;
            ApplySmoothCombatDisplacement(Time.deltaTime);
            UpdateAnimatorParameters(Vector3.zero);
            return;
        }

        moveInput = inputReader != null ? inputReader.MoveInput : Vector2.zero;

        Vector3 horizontalVelocity = Vector3.zero;
        bool isHighSpeedStep = false;
        if (isDodging)
        {
            horizontalVelocity = ComputeDodgeVelocity();
            isHighSpeedStep = true;
        }
        else if (pendingDisplacementTimer > 0f)
        {
            horizontalVelocity = ConsumeCombatDisplacementVelocity(Time.deltaTime);
            isHighSpeedStep = true;
        }
        else if (CanMove)
        {
            horizontalVelocity = ComputeMovementVelocity();
        }

        ComputeVerticalVelocity();

        float dt = Time.deltaTime;
        Vector3 horizontalStep = horizontalVelocity * dt;
        if (isHighSpeedStep && horizontalStep.sqrMagnitude > 0.000001f)
        {
            horizontalStep = ClampHorizontalStepAgainstWalls(horizontalStep, out bool hitBlockingWall);
            if (hitBlockingWall && horizontalStep.sqrMagnitude <= 0.000025f)
            {
                if (pendingDisplacementTimer > 0f)
                {
                    pendingDisplacementTimer = 0f;
                }
            }
        }

        Vector3 verticalStep = Vector3.up * (verticalVelocity * dt);
        if (controller != null && controller.enabled)
        {
            controller.Move(horizontalStep + verticalStep);
            EnforceArenaPlayableBounds();
            isGroundedCached = controller.isGrounded;
            if (isGroundedCached && (ArenaPlayableBounds.ActiveBounds == null || ArenaPlayableBounds.ActiveBounds.IsInsideBoundsXZ(transform.position)))
            {
                lastSafeGroundY = transform.position.y;
                lastSafePosition = transform.position;
            }
        }

        VerifyNotFallenIntoVoid();
        UpdateAnimatorParameters(horizontalVelocity);
    }

    private void LateUpdate()
    {
        // Final zero-GC safety net: guarantees no external knockback, lunge, or physics push
        // can ever leave the player outside the active ArenaPlayableBounds at end-of-frame.
        if (ArenaPlayableBounds.ActiveBounds != null)
        {
            EnforceArenaPlayableBounds();
        }
    }

    /// <summary>
    /// Smoothly translates the player over a short duration (e.g., Melee Lunge or Counter Dash)
    /// instead of snapping in a single frame.
    /// </summary>
    public void StartCombatDisplacement(Vector3 worldDirection, float totalDistance, float duration)
    {
        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude < 0.0001f || totalDistance <= 0.01f || duration <= 0.005f) return;

        pendingDisplacementDir = worldDirection.normalized;
        pendingDisplacementSpeed = totalDistance / duration;
        pendingDisplacementTimer = duration;
    }

    public void CancelCombatDisplacement()
    {
        pendingDisplacementTimer = 0f;
    }

    private Vector3 ConsumeCombatDisplacementVelocity(float dt)
    {
        pendingDisplacementTimer -= dt;
        if (pendingDisplacementTimer <= 0f)
        {
            pendingDisplacementTimer = 0f;
            return Vector3.zero;
        }

        // Smooth ease-out curve so lunges feel weighty and stop cleanly
        return pendingDisplacementDir * pendingDisplacementSpeed;
    }

    private void ApplySmoothCombatDisplacement(float dt)
    {
        if (pendingDisplacementTimer <= 0f || controller == null || !controller.enabled) return;
        Vector3 vel = ConsumeCombatDisplacementVelocity(dt);
        if (vel.sqrMagnitude > 0.0001f)
        {
            Vector3 step = ClampHorizontalStepAgainstWalls(vel * dt, out bool hitWall);
            if (step.sqrMagnitude > 0.000001f)
            {
                controller.Move(step);
            }
            if (hitWall && step.sqrMagnitude <= 0.000025f)
            {
                pendingDisplacementTimer = 0f;
            }
            EnforceArenaPlayableBounds();
        }
    }

    /// <summary>
    /// Zero-GC forward Physics.CapsuleCastNonAlloc against solid environment/wall layers.
    /// Clamps any fast horizontal movement step (Dash, Dodge, Melee Lunge, Counter Dash) strictly short of wall hits
    /// so the player can NEVER clip or tunnel through thin walls or corners.
    /// </summary>
    private Vector3 ClampHorizontalStepAgainstWalls(Vector3 horizontalStep, out bool hitBlockingWall)
    {
        hitBlockingWall = false;
        if (controller == null) return horizontalStep;

        horizontalStep.y = 0f;
        float stepDistance = horizontalStep.magnitude;
        if (stepDistance <= 0.0001f) return Vector3.zero;

        Vector3 dir = horizontalStep / stepDistance;

        Vector3 scale = transform.lossyScale;
        float horizScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float vertScale = Mathf.Abs(scale.y);
        if (horizScale < 0.001f) horizScale = 1f;
        if (vertScale < 0.001f) vertScale = 1f;

        float radius = Mathf.Max(0.08f, controller.radius * horizScale);
        float castRadius = Mathf.Max(0.05f, radius - 0.03f);
        float height = Mathf.Max(radius * 2f, controller.height * vertScale);

        Vector3 worldCenter = transform.TransformPoint(controller.center);
        float halfHeight = height * 0.5f;
        float bottomLift = Mathf.Max(controller.stepOffset * vertScale, 0.18f);
        float bottomY = (worldCenter.y - halfHeight) + Mathf.Max(castRadius, bottomLift);
        float topY = (worldCenter.y + halfHeight) - castRadius;
        if (topY < bottomY)
        {
            topY = bottomY;
        }

        Vector3 pointBottom = new Vector3(worldCenter.x, bottomY, worldCenter.z);
        Vector3 pointTop = new Vector3(worldCenter.x, topY, worldCenter.z);

        float skin = Mathf.Max(0.02f, dashWallStopSkin);
        float castDistance = stepDistance + skin;

        int hitCount = Physics.CapsuleCastNonAlloc(
            pointBottom,
            pointTop,
            castRadius,
            dir,
            dashWallHits,
            castDistance,
            dashWallLayers,
            QueryTriggerInteraction.Ignore);

        float closestWallDist = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = dashWallHits[i];
            Collider col = hit.collider;
            if (col == null || col == controller) continue;
            if (col.transform.IsChildOf(transform)) continue;
            if (col.CompareTag("Player") || col.CompareTag("Enemy")) continue;

            // Ignore walkable floors / gentle ramps; only walls and solid vertical obstacles block dashes
            if (hit.normal.y >= wallNormalMaxY) continue;

            // Ignore walls behind the dash direction so a player standing flush against a wall can freely dash away from it
            if (Vector3.Dot(hit.normal, dir) >= -0.05f) continue;

            if (hit.distance < closestWallDist)
            {
                closestWallDist = hit.distance;
                hitBlockingWall = true;
            }
        }

        if (!hitBlockingWall)
        {
            return horizontalStep;
        }

        float allowedDistance = Mathf.Max(0f, closestWallDist - skin);
        return dir * Mathf.Min(stepDistance, allowedDistance);
    }

    /// <summary>
    /// Enforces a hard XZ playable-arena bounds clamp when an ArenaPlayableBounds exists in the scene
    /// (e.g., The Action classroom floor edges with a 0.5m inward margin) so NO dash, knockback, or lunge
    /// can ever move the player outside the floor.
    /// </summary>
    private void EnforceArenaPlayableBounds()
    {
        ArenaPlayableBounds bounds = ArenaPlayableBounds.ActiveBounds;
        if (bounds == null) return;

        Vector3 currentPos = transform.position;
        Vector3 clampedPos = bounds.ClampPositionXZ(currentPos, out bool wasClamped);
        if (!wasClamped) return;

        bool wasEnabled = controller != null && controller.enabled;
        if (wasEnabled) controller.enabled = false;
        transform.position = clampedPos;
        if (wasEnabled) controller.enabled = true;

        if (pendingDisplacementTimer > 0f)
        {
            pendingDisplacementTimer = 0f;
        }
    }

    private void VerifyNotFallenIntoVoid()
    {
        if (!preventFallingThroughMap) return;
        if (transform.position.y >= lastSafeGroundY - voidRescueDropThreshold) return;

        // Only rescue if there truly is no floor beneath the player (allows legitimate downhill ramps/stairs)
        if (!Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, 4.0f, groundSafetyLayers, QueryTriggerInteraction.Ignore))
        {
            bool wasEnabled = controller != null && controller.enabled;
            if (wasEnabled) controller.enabled = false;

            Vector3 rescuePos = lastSafePosition;
            rescuePos.y = lastSafeGroundY + 0.1f;
            if (ArenaPlayableBounds.ActiveBounds != null)
            {
                rescuePos = ArenaPlayableBounds.ActiveBounds.ClampPositionXZ(rescuePos, out _);
            }
            transform.position = rescuePos;
            verticalVelocity = 0f;
            isDodging = false;
            pendingDisplacementTimer = 0f;

            if (wasEnabled) controller.enabled = true;
        }
    }

    private void ComputeVerticalVelocity()
    {
        if (controller != null && controller.isGrounded)
        {
            verticalVelocity = -2.0f;
        }
        else
        {
            verticalVelocity = Mathf.Max(maxFallSpeed, verticalVelocity + gravityAcceleration * Time.deltaTime);
        }
    }

    private void UpdateAnimatorParameters(Vector3 currentWorldVelocity)
    {
        if (animator == null) return;

        float inputMag = Mathf.Clamp01(moveInput.magnitude);
        float targetSpeed = (CanMove && !isDodging && inputMag >= 0.01f) ? (inputMag * moveSpeedMultiplier) : 0f;

        float targetX = 0f;
        float targetY = 0f;

        if (targetSpeed > 0f && currentWorldVelocity.sqrMagnitude >= 0.001f)
        {
            Vector3 localDir = transform.InverseTransformDirection(currentWorldVelocity.normalized) * targetSpeed;
            targetX = Mathf.Abs(localDir.x) >= 0.01f ? localDir.x : 0f;
            targetY = Mathf.Abs(localDir.z) >= 0.01f ? localDir.z : 0f;
        }

        float dt = Time.deltaTime;
        PlayerAnimID.SafeSetBool(animator, PlayerAnimID.IsMoving, IsMoving);
        PlayerAnimID.SafeSetFloat(animator, PlayerAnimID.Speed, targetSpeed, animatorMoveDampTime, dt);
        PlayerAnimID.SafeSetFloat(animator, PlayerAnimID.X, targetX, animatorMoveDampTime, dt);
        PlayerAnimID.SafeSetFloat(animator, PlayerAnimID.Y, targetY, animatorMoveDampTime, dt);
    }

    private Vector3 ComputeMovementVelocity()
    {
        float inputMag = Mathf.Clamp01(moveInput.magnitude);
        if (inputMag < 0.01f) return Vector3.zero;

        Vector2 inputNorm = moveInput / inputMag;

        Vector3 camFwd = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
        Vector3 camRight = cameraTransform != null ? cameraTransform.right : Vector3.right;
        camFwd.y = 0f;
        camRight.y = 0f;
        if (camFwd.sqrMagnitude > 0.0001f) camFwd.Normalize(); else camFwd = Vector3.forward;
        if (camRight.sqrMagnitude > 0.0001f) camRight.Normalize(); else camRight = Vector3.right;

        Vector3 moveDir = (camFwd * inputNorm.y + camRight * inputNorm.x);
        if (moveDir.sqrMagnitude > 0.0001f) moveDir.Normalize();

        if (playerLockOn != null && playerLockOn.IsLockedOn && playerLockOn.CurrentTarget != null)
        {
            Vector3 dirToTarget = playerLockOn.CurrentTarget.position - transform.position;
            dirToTarget.y = 0f;
            if (dirToTarget.sqrMagnitude > 0.001f)
            {
                float t = 1f - Mathf.Exp(-lockOnFacingSpeed * Time.deltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dirToTarget), t);
            }
        }
        else if (moveDir.sqrMagnitude > 0.001f)
        {
            float targetAngle = Mathf.Atan2(moveDir.x, moveDir.z) * Mathf.Rad2Deg;
            float angle = Mathf.SmoothDampAngle(transform.eulerAngles.y, targetAngle, ref currentYawVelocity, rotationSmoothTime);
            transform.rotation = Quaternion.Euler(0f, angle, 0f);
        }

        // Preserve analog stick magnitude so light stick tilts actually walk instead of foot-sliding at 100% run speed!
        return moveDir * (moveSpeed * inputMag * moveSpeedMultiplier);
    }

    private Vector3 ComputeDodgeVelocity()
    {
        dodgeTimer -= Time.deltaTime;
        if (dodgeTimer <= 0f)
        {
            isDodging = false;
            cooldownTimer = dodgeCooldown;
            stateMachine?.ReturnToLocomotionIfState(PlayerStateType.Dash);
            return Vector3.zero;
        }

        return dodgeDirection * dodgeSpeed;
    }

    public void PerformDodge()
    {
        TryPerformDodge();
    }

    /// <summary>
    /// Immediately terminates an active dodge (e.g. when Dash transitions directly into Counter-Riposte).
    /// </summary>
    public void CancelDodge()
    {
        if (!isDodging) return;
        isDodging = false;
        dodgeTimer = 0f;
        cooldownTimer = Mathf.Max(cooldownTimer, dodgeCooldown);
    }

    public bool TryPerformDodge()
    {
        if (isDodging || cooldownTimer > 0f) return false;
        if (Time.timeScale <= 0.01f) return false;
        if (!CursorFocusService.IsGameplayInputAllowed) return false;
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (stateMachine != null && !stateMachine.CanTransitionTo(PlayerStateType.Dash)) return false;

        if (stamina != null && !stamina.HasEnoughStamina(dodgeStaminaCost)) return false;
        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Dash)) return false;
        if (stamina != null) stamina.TryConsumeStamina(dodgeStaminaCost);

        pendingDisplacementTimer = 0f;

        Vector2 currentMove = inputReader != null ? inputReader.MoveInput : moveInput;
        if (currentMove.sqrMagnitude > 0.01f)
        {
            Vector2 norm = currentMove.normalized;
            Vector3 camFwd = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
            Vector3 camRight = cameraTransform != null ? cameraTransform.right : Vector3.right;
            camFwd.y = 0f;
            camRight.y = 0f;
            if (camFwd.sqrMagnitude > 0.0001f) camFwd.Normalize(); else camFwd = Vector3.forward;
            if (camRight.sqrMagnitude > 0.0001f) camRight.Normalize(); else camRight = Vector3.right;

            dodgeDirection = (camFwd * norm.y + camRight * norm.x).normalized;
            transform.rotation = Quaternion.LookRotation(dodgeDirection);
        }
        else
        {
            dodgeDirection = transform.forward;
        }

        isDodging = true;
        dodgeTimer = dodgeDuration;

        AudioManager.PlaySFX(AudioKeys.Combat_Dodge, transform.position);

        if (animator != null)
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Dodge);

        return true;
    }

    public void SetExternalInvincible(bool invincible)
    {
        externalInvincible = invincible;
    }

    public void WarpToPositionAndLookAt(Vector3 targetPosition, Vector3 lookAtWorldPoint)
    {
        isDodging = false;
        pendingDisplacementTimer = 0f;

        bool wasEnabled = controller != null && controller.enabled;
        if (wasEnabled) controller.enabled = false;

        if (ArenaPlayableBounds.ActiveBounds != null)
        {
            targetPosition = ArenaPlayableBounds.ActiveBounds.ClampPositionXZ(targetPosition, out _);
        }

        transform.position = targetPosition;
        lastSafeGroundY = targetPosition.y;
        lastSafePosition = targetPosition;

        Vector3 lookDir = lookAtWorldPoint - targetPosition;
        lookDir.y = 0f;
        if (lookDir.sqrMagnitude > 0.001f)
        {
            transform.rotation = Quaternion.LookRotation(lookDir.normalized);
        }

        if (wasEnabled) controller.enabled = true;
    }
}
