using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// MovementSystem: HoYoverse / ZZZ-Style Build-Proof Lock-On System (Zero-GC Hot Path Edition).
/// - Runs at [DefaultExecutionOrder(200)] so LateUpdate reticle projection executes AFTER CinemachineBrain (zero 1-frame jitter).
/// - Unified KB+M & Gamepad input via PlayerInputReader (Mouse Scroll / C / Z / D-Pad / Right-Stick flick target switching).
/// - Frame-rate-independent exponential smoothing (1 - Exp(-k * dt)) and non-fighting rotation ownership.
/// - Clean OnDisable unlock and cached Comparison delegates (zero GC during target sorting).
/// </summary>
[DefaultExecutionOrder(200)]
public class PlayerLockOn : MonoBehaviour
{
    [Header("1. Detection Settings")]
    [Tooltip("Maximum detection distance for acquiring a Lock-On target.")]
    [SerializeField] private float lockOnRadius = 16f;

    [Tooltip("360-degree close-range threat radius (immediately locks flanking enemies even behind the camera).")]
    [SerializeField] private float closeThreatRadius = 4.5f;

    [Tooltip("Viewport padding around screen edges when checking visible enemies.")]
    [Range(0f, 0.3f)]
    [SerializeField] private float viewportMargin = 0.12f;

    [SerializeField] private LayerMask enemyLayers;
    [SerializeField] private LayerMask obstacleLayers;
    [Tooltip("Chest height offset on target enemies when no CenterBody anchor is available.")]
    [SerializeField] private float targetHeightOffset = 1.2f;

    [Header("2. ZZZ Wide Cinematic Framing & Tracking")]
    [Tooltip("Player facing rotation smoothing toward the locked target when idle/attacking (yielded to PlayerMovement while moving).")]
    [SerializeField] private float playerRotateSmoothing = 12f;

    [Tooltip("Fallback main camera look smoothing when no Cinemachine lockOnCamera is assigned.")]
    [SerializeField] private float cameraFacingSmoothing = 8f;

    [Tooltip("Height offset above Player root for the smooth Lock-On follow anchor.")]
    [SerializeField] private float followAnchorHeight = 1.45f;

    [Tooltip("How smoothly the Lock-On camera orbits behind the Player->Enemy combat axis.")]
    [SerializeField] private float followOrbitSmoothSpeed = 5.5f;

    [Tooltip("Blend weight of the LookAt point between Player chest (0) and Enemy chest (1). ~0.62 gives wide ZZZ framing.")]
    [Range(0.25f, 1.0f)]
    [SerializeField] private float lookAtEnemyWeight = 0.62f;

    [Tooltip("Maximum distance the LookAt point can pull away from the Player so surrounding threats remain readable.")]
    [SerializeField] private float maxLookAtPullDistance = 6.5f;

    [Tooltip("How smoothly the Lock-On LookAt point glides when enemies move or when switching targets.")]
    [SerializeField] private float lookAtSmoothSpeed = 10f;

    [Tooltip("Optional override for CM_LockOn ThirdPersonFollow CameraDistance (leave unchecked to tune directly on CM_LockOn).")]
    [SerializeField] private bool overrideLockOnCameraDistance = false;

    [Tooltip("Lock-On camera distance used when overrideLockOnCameraDistance is enabled.")]
    [SerializeField] private float lockOnCameraDistance = 7.5f;

    [Header("3. UI Lock-On Reticle & Zero-GC Pulse")]
    [Tooltip("Optional pre-placed UI RectTransform reticle. If left empty, one is auto-created using Lock-On Reticle Sprite.")]
    [SerializeField] private RectTransform lockOnUIMarker;

    [Tooltip("Sprite assigned to the auto-generated Lock-On reticle (e.g., ToggleOff_Bright).")]
    [SerializeField] private Sprite lockOnReticleSprite;

    [Tooltip("Size (width, height) in pixels for the auto-generated Lock-On reticle.")]
    [SerializeField] private Vector2 reticleSize = new Vector2(68f, 68f);

    [Tooltip("Tint color applied to the auto-generated Lock-On reticle Image.")]
    [SerializeField] private Color reticleTintColor = Color.white;

    [Tooltip("Minimum pulsing localScale while locked on.")]
    [SerializeField] private float reticleMinScale = 0.85f;

    [Tooltip("Maximum pulsing localScale while locked on.")]
    [SerializeField] private float reticleMaxScale = 1.18f;

    [Tooltip("Pulsing speed (radians/sec) driven by Mathf.Sin in LateUpdate.")]
    [SerializeField] private float reticlePulseSpeed = 5.0f;

    [Header("4. Cinemachine 3 Integration")]
    [SerializeField] private CinemachineCamera freeLookCamera;
    [SerializeField] private CinemachineCamera lockOnCamera;
    [SerializeField] private CinemachineTargetGroup targetGroup;

    private Transform currentTarget;
    private IDamageable currentTargetDamageable;
    private PlayerMovement playerMovement;
    private PlayerInputReader inputReader;
    private PlayerHealth playerHealth;
    private Camera mainCamera;
    private CinemachineOrbitalFollow cachedFreeLookOrbital;
    private CinemachineThirdPersonFollow cachedLockOnFollow;
    private Canvas reticleParentCanvas;
    private RectTransform reticleParentRect;

    // Pre-allocated runtime anchors & cached delegates (Zero-GC)
    private Transform lockOnFollowAnchor;
    private Transform lockOnLookAtAnchor;
    private GameObject autoCreatedReticleCanvas;
    private Image cachedReticleImage;

    private static Sprite cachedFallbackReticleSprite;
    private static Texture2D cachedFallbackReticleTex;

    private readonly List<Transform> detectedTargets = new List<Transform>(16);
    private readonly Collider[] overlapBuffer = new Collider[32];
    private readonly RaycastHit[] losHitBuffer = new RaycastHit[12];
    private Comparison<Transform> cachedPriorityComparison;
    private Comparison<Transform> cachedAngleComparison;

    private float switchCooldown = 0.2f;
    private float switchTimer = 0f;

    public bool IsLockedOn => currentTarget != null;
    public Transform CurrentTarget => currentTarget;
    public Sprite LockOnReticleSprite => lockOnReticleSprite;

    /// <summary>
    /// Recording Clean-HUD hook (F1 in ShowcaseSandbox): hides the Lock-On reticle without breaking lock-on tracking.
    /// </summary>
    public static bool SuppressReticleForRecording { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cachedFallbackReticleSprite = null;
        cachedFallbackReticleTex = null;
        SuppressReticleForRecording = false;
    }

    private void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
        inputReader = GetComponent<PlayerInputReader>();
        playerHealth = GetComponent<PlayerHealth>();
        mainCamera = (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
            ? PersistentPlayerCameraRig.Instance.MainCamera
            : Camera.main;

        cachedPriorityComparison = CompareTargetPriority;
        cachedAngleComparison = CompareTargetAngleClockwise;

        if (enemyLayers.value == 0)
        {
            int enemyLayer = LayerMask.NameToLayer("Enemy");
            enemyLayers = (enemyLayer != -1) ? (1 << enemyLayer) : ~LayerMask.GetMask("Player", "Ignore Raycast", "UI");
        }

        // Ensure Obstacle layer (6) is always respected alongside Default (0)
        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        if (obstacleLayers.value == 0)
        {
            obstacleLayers = (1 << 0) | (obstacleLayer != -1 ? (1 << obstacleLayer) : 0);
        }
        else if (obstacleLayer != -1)
        {
            obstacleLayers |= (1 << obstacleLayer);
        }

        CacheCameraComponents();
        EnsureLockOnAnchors();
        CacheReticleCanvas();

        if (lockOnUIMarker != null)
        {
            lockOnUIMarker.gameObject.SetActive(false);
        }
    }

    private void CacheCameraComponents()
    {
        cachedFreeLookOrbital = freeLookCamera != null ? freeLookCamera.GetComponent<CinemachineOrbitalFollow>() : null;
        cachedLockOnFollow = lockOnCamera != null ? lockOnCamera.GetComponent<CinemachineThirdPersonFollow>() : null;
        if (overrideLockOnCameraDistance && cachedLockOnFollow != null)
        {
            cachedLockOnFollow.CameraDistance = Mathf.Max(2.5f, lockOnCameraDistance);
        }
    }

    private void CacheReticleCanvas()
    {
        if (lockOnUIMarker == null) return;
        reticleParentCanvas = lockOnUIMarker.GetComponentInParent<Canvas>();
        reticleParentRect = lockOnUIMarker.parent as RectTransform;
    }

    private void EnsureLockOnAnchors()
    {
        if (lockOnFollowAnchor == null)
        {
            GameObject followObj = new GameObject("[LockOn_FollowAnchor]");
            lockOnFollowAnchor = followObj.transform;
            lockOnFollowAnchor.SetPositionAndRotation(transform.position + Vector3.up * followAnchorHeight, transform.rotation);
        }

        if (lockOnLookAtAnchor == null)
        {
            GameObject lookObj = new GameObject("[LockOn_LookAtAnchor]");
            lockOnLookAtAnchor = lookObj.transform;
            lockOnLookAtAnchor.position = transform.position + Vector3.up * followAnchorHeight + transform.forward * 3f;
        }
    }

    private void EnsureReticleMarker()
    {
        if (lockOnUIMarker != null)
        {
            if (reticleParentCanvas == null) CacheReticleCanvas();
            EnsureReticleImageValid(lockOnUIMarker);
            return;
        }

        GameObject canvasObj = new GameObject("[LockOn_ReticleCanvas]");
        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;

        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        autoCreatedReticleCanvas = canvasObj;

        GameObject reticleObj = new GameObject("LockOn_Reticle");
        reticleObj.transform.SetParent(canvasObj.transform, false);

        RectTransform rt = reticleObj.AddComponent<RectTransform>();
        Vector2 safeSize = (reticleSize.x > 4f && reticleSize.y > 4f) ? reticleSize : new Vector2(68f, 68f);
        rt.sizeDelta = safeSize;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.localScale = Vector3.one;

        Image img = reticleObj.AddComponent<Image>();
        cachedReticleImage = img;
        img.color = reticleTintColor;
        img.preserveAspect = true;
        img.raycastTarget = false;

        Sprite resolvedSprite = ResolveReticleSprite();
        img.sprite = resolvedSprite;
        // Strict anti-white-square guard: NEVER display an Image with sprite == null
        img.enabled = resolvedSprite != null;

        lockOnUIMarker = rt;
        CacheReticleCanvas();
        lockOnUIMarker.gameObject.SetActive(false);
    }

    private void EnsureReticleImageValid(RectTransform marker)
    {
        if (marker == null) return;

        if (cachedReticleImage == null)
        {
            cachedReticleImage = marker.GetComponent<Image>();
            if (cachedReticleImage == null)
            {
                cachedReticleImage = marker.GetComponentInChildren<Image>(true);
            }
        }

        if (cachedReticleImage != null)
        {
            if (cachedReticleImage.sprite == null)
            {
                cachedReticleImage.sprite = ResolveReticleSprite();
            }
            cachedReticleImage.preserveAspect = true;
            cachedReticleImage.raycastTarget = false;
            cachedReticleImage.enabled = cachedReticleImage.sprite != null;
        }
    }

    private Sprite ResolveReticleSprite()
    {
        if (lockOnReticleSprite != null)
        {
            return lockOnReticleSprite;
        }

        // Inherit the default character's (3.prefab) Lock-On reticle sprite automatically for full roster parity
        CharacterRoster_SO roster = CharacterRoster_SO.LoadDefault();
        if (roster != null && roster.defaultPlayerShellPrefab != null)
        {
            if (roster.defaultPlayerShellPrefab.TryGetComponent<PlayerLockOn>(out var defaultLockOn) &&
                defaultLockOn.lockOnReticleSprite != null)
            {
                lockOnReticleSprite = defaultLockOn.lockOnReticleSprite;
                return lockOnReticleSprite;
            }
        }

        // Safe procedural transparent target ring fallback (eliminates solid white square UI forever)
        lockOnReticleSprite = GetOrCreateFallbackReticleSprite();
        return lockOnReticleSprite;
    }

    private static Sprite GetOrCreateFallbackReticleSprite()
    {
        if (cachedFallbackReticleSprite != null) return cachedFallbackReticleSprite;

        const int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = "FallbackLockOnReticle_Tex";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color32[] pixels = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        float outerR = size * 0.44f;
        float innerR = size * 0.34f;
        float dotR = size * 0.08f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - half;
                float dy = y - half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                float ringAlpha = 0f;
                if (dist >= innerR - 1f && dist <= outerR + 1f)
                {
                    float edgeIn = Mathf.Clamp01(dist - (innerR - 1f));
                    float edgeOut = Mathf.Clamp01((outerR + 1f) - dist);
                    ringAlpha = Mathf.Min(edgeIn, edgeOut);
                }

                float dotAlpha = Mathf.Clamp01(dotR + 1f - dist);
                float alpha = Mathf.Max(ringAlpha, dotAlpha);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);

        cachedFallbackReticleTex = tex;
        cachedFallbackReticleSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f);
        cachedFallbackReticleSprite.name = "FallbackLockOnReticle_Sprite";
        return cachedFallbackReticleSprite;
    }

    public void BindCameraRig(
        Camera cam,
        CinemachineCamera freeLook,
        CinemachineCamera lockOn,
        CinemachineTargetGroup group)
    {
        if (cam != null) mainCamera = cam;
        if (freeLook != null) freeLookCamera = freeLook;
        if (lockOn != null) lockOnCamera = lockOn;
        if (group != null) targetGroup = group;

        CacheCameraComponents();

        if (IsLockedOn)
        {
            UnlockTarget();
        }
        else if (lockOnCamera != null)
        {
            lockOnCamera.gameObject.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (inputReader == null) inputReader = GetComponent<PlayerInputReader>();
        if (inputReader != null)
        {
            inputReader.OnLockOnPressed += HandleLockOnPressed;
            inputReader.OnLockTargetSwitch += HandleTargetSwitchCommand;
        }
    }

    private void Start()
    {
        if (inputReader == null)
        {
            inputReader = GetComponent<PlayerInputReader>();
            if (inputReader != null)
            {
                inputReader.OnLockOnPressed += HandleLockOnPressed;
                inputReader.OnLockTargetSwitch += HandleTargetSwitchCommand;
            }
        }

        if (lockOnCamera != null)
        {
            lockOnCamera.gameObject.SetActive(false);
        }
    }

    private void OnDisable()
    {
        if (inputReader != null)
        {
            inputReader.OnLockOnPressed -= HandleLockOnPressed;
            inputReader.OnLockTargetSwitch -= HandleTargetSwitchCommand;
        }

        if (IsLockedOn)
        {
            UnlockTarget();
        }
    }

    private void OnDestroy()
    {
        if (lockOnFollowAnchor != null) Destroy(lockOnFollowAnchor.gameObject);
        if (lockOnLookAtAnchor != null) Destroy(lockOnLookAtAnchor.gameObject);
        if (autoCreatedReticleCanvas != null) Destroy(autoCreatedReticleCanvas);
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed) return;

        if (playerHealth != null && playerHealth.IsDead)
        {
            if (IsLockedOn) UnlockTarget();
            return;
        }

        if (switchTimer > 0f)
            switchTimer -= Time.deltaTime;

        if (IsLockedOn)
        {
            if (ShouldUnlockTarget())
            {
                FindNextOrUnlock();
                return;
            }

            UpdateLockOnAnchors(Time.deltaTime);
            RotatePlayerTowardsTarget();
            UpdateCameraFacingFallback();
            CheckMouseScrollTargetSwitch();
        }
    }

    private void LateUpdate()
    {
        if (!IsLockedOn) return;
        if (!CursorFocusService.IsGameplayInputAllowed)
        {
            if (lockOnUIMarker != null && lockOnUIMarker.gameObject.activeSelf)
                lockOnUIMarker.gameObject.SetActive(false);
            return;
        }

        // Runs at ExecutionOrder(200) AFTER CinemachineBrain moves MainCamera -> zero 1-frame jitter!
        UpdateUIMarkerPositionAndPulse();
    }

    private void HandleLockOnPressed()
    {
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (playerHealth != null && playerHealth.IsDead) return;

        ToggleLockOn();
    }

    private void HandleTargetSwitchCommand(int switchDir)
    {
        if (!IsLockedOn || switchDir == 0) return;
        TrySwitchTarget(switchDir);
    }

    private void CheckMouseScrollTargetSwitch()
    {
        if (switchTimer > 0f || inputReader == null) return;
        float scroll = inputReader.MouseScrollDeltaY;
        if (scroll > 0.1f) TrySwitchTarget(1);
        else if (scroll < -0.1f) TrySwitchTarget(-1);
    }

    public void ToggleLockOn()
    {
        if (IsLockedOn)
            UnlockTarget();
        else
            FindAndLockBestTarget();
    }

    public void FindAndLockBestTarget()
    {
        ScanCandidates();

        if (detectedTargets.Count == 0)
        {
            UnlockTarget();
            return;
        }

        detectedTargets.Sort(cachedPriorityComparison);
        LockOnto(detectedTargets[0], snapAnchorsFromCamera: true);
    }

    private int CompareTargetPriority(Transform a, Transform b)
    {
        return EvaluateTargetScore(a).CompareTo(EvaluateTargetScore(b));
    }

    private float EvaluateTargetScore(Transform enemy)
    {
        if (enemy == null) return float.MaxValue;

        float distToPlayer = Vector3.Distance(transform.position, enemy.position);
        if (distToPlayer <= closeThreatRadius)
        {
            return distToPlayer;
        }

        if (mainCamera != null)
        {
            Vector3 viewportPos = mainCamera.WorldToViewportPoint(GetTargetChestPosition(enemy));
            if (viewportPos.z > 0f)
            {
                float dx = viewportPos.x - 0.5f;
                float dy = viewportPos.y - 0.5f;
                float distFromCenter = Mathf.Sqrt(dx * dx + dy * dy);
                return 10f + distToPlayer + (distFromCenter * 15f);
            }
        }

        return 50f + distToPlayer;
    }

    private void ScanCandidates()
    {
        detectedTargets.Clear();
        if (mainCamera == null && PersistentPlayerCameraRig.Instance != null)
            mainCamera = PersistentPlayerCameraRig.Instance.MainCamera;

        int count = Physics.OverlapSphereNonAlloc(transform.position, lockOnRadius, overlapBuffer, enemyLayers);

        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];
            if (col == null || col.transform.root == transform.root) continue;

            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = col.GetComponent<IDamageable>();
            if (dmg == null || dmg.IsDead) continue;

            Transform enemy = (dmg is MonoBehaviour mb) ? mb.transform : col.transform.root;
            if (detectedTargets.Contains(enemy)) continue;

            float distToPlayer = Vector3.Distance(transform.position, enemy.position);
            Vector3 targetCenter = GetTargetChestPosition(enemy);

            bool isEligible = false;
            if (distToPlayer <= closeThreatRadius)
            {
                isEligible = true;
            }
            else if (mainCamera != null)
            {
                Vector3 viewportPos = mainCamera.WorldToViewportPoint(targetCenter);
                if (viewportPos.z > 0f &&
                    viewportPos.x >= -viewportMargin && viewportPos.x <= 1f + viewportMargin &&
                    viewportPos.y >= -viewportMargin && viewportPos.y <= 1f + viewportMargin)
                {
                    isEligible = true;
                }
            }

            if (!isEligible) continue;

            Vector3 rayOrigin = transform.position + Vector3.up * followAnchorHeight;
            if (HasLineOfSight(rayOrigin, enemy, targetCenter))
            {
                detectedTargets.Add(enemy);
            }
        }
    }

    private bool HasLineOfSight(Vector3 rayOrigin, Transform enemyRoot, Vector3 targetCenter)
    {
        if (obstacleLayers.value == 0) return true;

        Vector3 toTarget = targetCenter - rayOrigin;
        float dist = toTarget.magnitude;
        if (dist <= 0.2f) return true;

        int hitCount = Physics.RaycastNonAlloc(
            rayOrigin,
            toTarget / dist,
            losHitBuffer,
            dist,
            obstacleLayers,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider hitCol = losHitBuffer[i].collider;
            if (hitCol == null) continue;

            Transform hitTrans = hitCol.transform;
            if (hitTrans == transform || hitTrans.IsChildOf(transform) ||
                hitTrans == enemyRoot || hitTrans.IsChildOf(enemyRoot))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private void LockOnto(Transform target, bool snapAnchorsFromCamera)
    {
        if (target == null)
        {
            UnlockTarget();
            return;
        }

        EnsureLockOnAnchors();
        EnsureReticleMarker();

        currentTarget = target;
        currentTargetDamageable = target.GetComponentInParent<IDamageable>();
        if (currentTargetDamageable == null) currentTargetDamageable = target.GetComponent<IDamageable>();

        Vector3 playerChest = transform.position + Vector3.up * followAnchorHeight;
        Vector3 desiredLookAt = ComputeWeightedLookAtPosition(playerChest, currentTarget);

        if (snapAnchorsFromCamera)
        {
            lockOnFollowAnchor.position = playerChest;

            Vector3 startForward = mainCamera != null ? mainCamera.transform.forward : (currentTarget.position - transform.position);
            startForward.y = 0f;
            if (startForward.sqrMagnitude < 0.001f) startForward = transform.forward;
            lockOnFollowAnchor.rotation = Quaternion.LookRotation(startForward.normalized, Vector3.up);
            lockOnLookAtAnchor.position = desiredLookAt;
        }

        if (overrideLockOnCameraDistance && cachedLockOnFollow != null)
        {
            cachedLockOnFollow.CameraDistance = Mathf.Max(2.5f, lockOnCameraDistance);
        }

        if (lockOnCamera != null)
        {
            lockOnCamera.Target.TrackingTarget = lockOnFollowAnchor;
            lockOnCamera.Target.CustomLookAtTarget = true;
            lockOnCamera.Target.LookAtTarget = lockOnLookAtAnchor;
            lockOnCamera.gameObject.SetActive(true);
        }

        if (targetGroup != null)
        {
            targetGroup.Targets.Clear();
            targetGroup.AddMember(transform, 1f, 1.5f);
            targetGroup.AddMember(currentTarget, 1f, 2.0f);
        }

        if (lockOnUIMarker != null)
        {
            lockOnUIMarker.gameObject.SetActive(true);
            UpdateUIMarkerPositionAndPulse();
        }

        AudioManager.PlayUI(snapAnchorsFromCamera ? AudioKeys.Combat_LockOn : AudioKeys.Combat_LockSwitch);
    }

    public void UnlockTarget()
    {
        bool wasLocked = currentTarget != null;
        currentTarget = null;
        currentTargetDamageable = null;

        if (wasLocked)
        {
            SyncFreeLookCameraToCurrentView();
        }

        if (lockOnUIMarker != null)
        {
            lockOnUIMarker.localScale = Vector3.one;
            lockOnUIMarker.gameObject.SetActive(false);
        }

        if (targetGroup != null)
        {
            targetGroup.Targets.Clear();
        }

        if (lockOnCamera != null)
        {
            lockOnCamera.gameObject.SetActive(false);
        }
    }

    private void SyncFreeLookCameraToCurrentView()
    {
        if (mainCamera == null || cachedFreeLookOrbital == null) return;

        Vector3 camForward = mainCamera.transform.forward;
        Vector3 flatFwd = new Vector3(camForward.x, 0f, camForward.z);
        if (flatFwd.sqrMagnitude > 0.001f)
        {
            float yaw = Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg;
            cachedFreeLookOrbital.HorizontalAxis.Value = yaw;
        }

        float pitch = -Mathf.Asin(Mathf.Clamp(camForward.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
        cachedFreeLookOrbital.VerticalAxis.Value = Mathf.Clamp(
            pitch,
            cachedFreeLookOrbital.VerticalAxis.Range.x,
            cachedFreeLookOrbital.VerticalAxis.Range.y);
    }

    private void UpdateLockOnAnchors(float dt)
    {
        if (currentTarget == null || lockOnFollowAnchor == null || lockOnLookAtAnchor == null) return;

        Vector3 playerChest = transform.position + Vector3.up * followAnchorHeight;
        lockOnFollowAnchor.position = playerChest;

        Vector3 toEnemyFlat = currentTarget.position - transform.position;
        toEnemyFlat.y = 0f;
        if (toEnemyFlat.sqrMagnitude > 0.04f)
        {
            Quaternion targetOrbitRot = Quaternion.LookRotation(toEnemyFlat.normalized, Vector3.up);
            float orbitT = 1f - Mathf.Exp(-followOrbitSmoothSpeed * dt);
            lockOnFollowAnchor.rotation = Quaternion.Slerp(lockOnFollowAnchor.rotation, targetOrbitRot, orbitT);
        }

        Vector3 desiredLookAt = ComputeWeightedLookAtPosition(playerChest, currentTarget);
        float lookT = 1f - Mathf.Exp(-lookAtSmoothSpeed * dt);
        lockOnLookAtAnchor.position = Vector3.Lerp(lockOnLookAtAnchor.position, desiredLookAt, lookT);
    }

    private Vector3 ComputeWeightedLookAtPosition(Vector3 playerChest, Transform enemy)
    {
        Vector3 enemyChest = GetTargetChestPosition(enemy);
        Vector3 offset = (enemyChest - playerChest) * lookAtEnemyWeight;
        float maxPull = Mathf.Max(1.0f, maxLookAtPullDistance);
        if (offset.sqrMagnitude > maxPull * maxPull)
        {
            offset = offset.normalized * maxPull;
        }
        return playerChest + offset;
    }

    private Vector3 GetTargetChestPosition(Transform target)
    {
        if (target == null) return Vector3.zero;
        return target.position + Vector3.up * targetHeightOffset;
    }

    private bool ShouldUnlockTarget()
    {
        if (currentTarget == null || !currentTarget.gameObject.activeInHierarchy) return true;
        if (currentTargetDamageable != null && currentTargetDamageable.IsDead) return true;

        float maxDist = lockOnRadius * 1.35f;
        if ((currentTarget.position - transform.position).sqrMagnitude > maxDist * maxDist) return true;

        return false;
    }

    private void FindNextOrUnlock()
    {
        Transform oldTarget = currentTarget;
        ScanCandidates();
        detectedTargets.Remove(oldTarget);

        if (detectedTargets.Count > 0)
        {
            detectedTargets.Sort(cachedPriorityComparison);
            LockOnto(detectedTargets[0], snapAnchorsFromCamera: false);
        }
        else
        {
            UnlockTarget();
        }
    }

    private void UpdateUIMarkerPositionAndPulse()
    {
        if (lockOnUIMarker == null || currentTarget == null || mainCamera == null) return;

        if (!CursorFocusService.IsGameplayInputAllowed || SuppressReticleForRecording)
        {
            if (lockOnUIMarker.gameObject.activeSelf)
                lockOnUIMarker.gameObject.SetActive(false);
            return;
        }

        Vector3 targetWorldPos = GetTargetChestPosition(currentTarget);
        Vector3 screenPos = mainCamera.WorldToScreenPoint(targetWorldPos);

        if (screenPos.z > 0f)
        {
            if (!lockOnUIMarker.gameObject.activeSelf)
                lockOnUIMarker.gameObject.SetActive(true);

            // Works across ScreenSpaceOverlay AND ScreenSpaceCamera canvases on any resolution / ultrawide monitor
            if (reticleParentCanvas != null && reticleParentCanvas.renderMode != RenderMode.ScreenSpaceOverlay && reticleParentRect != null)
            {
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        reticleParentRect,
                        new Vector2(screenPos.x, screenPos.y),
                        reticleParentCanvas.worldCamera,
                        out Vector2 localPoint))
                {
                    lockOnUIMarker.localPosition = new Vector3(localPoint.x, localPoint.y, 0f);
                }
            }
            else
            {
                lockOnUIMarker.position = screenPos;
            }

            float pulseT = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * reticlePulseSpeed);
            float scale = Mathf.Lerp(reticleMinScale, reticleMaxScale, pulseT);
            lockOnUIMarker.localScale = new Vector3(scale, scale, 1f);
        }
        else if (lockOnUIMarker.gameObject.activeSelf)
        {
            lockOnUIMarker.gameObject.SetActive(false);
        }
    }

    private void RotatePlayerTowardsTarget()
    {
        // Yield rotation to PlayerMovement while dodging or actively moving (eliminates double rotation fight)
        if (playerMovement != null && (playerMovement.IsDodging || playerMovement.IsMoving)) return;

        Vector3 direction = currentTarget.position - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(direction);
            float t = 1f - Mathf.Exp(-playerRotateSmoothing * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
        }
    }

    private void UpdateCameraFacingFallback()
    {
        if (mainCamera == null || lockOnCamera != null) return;

        Vector3 dir = GetTargetChestPosition(currentTarget) - mainCamera.transform.position;
        if (dir.sqrMagnitude > 0.001f)
        {
            Quaternion lookRot = Quaternion.LookRotation(dir);
            float t = 1f - Mathf.Exp(-cameraFacingSmoothing * Time.deltaTime);
            mainCamera.transform.rotation = Quaternion.Slerp(mainCamera.transform.rotation, lookRot, t);
        }
    }

    private void TrySwitchTarget(int switchDir)
    {
        if (switchTimer > 0f || switchDir == 0) return;

        ScanCandidates();
        if (detectedTargets.Count <= 1) return;

        detectedTargets.Sort(cachedAngleComparison);

        int currentIndex = detectedTargets.IndexOf(currentTarget);
        if (currentIndex == -1) currentIndex = 0;

        int newIndex = switchDir > 0
            ? (currentIndex + 1) % detectedTargets.Count
            : (currentIndex - 1 + detectedTargets.Count) % detectedTargets.Count;

        switchTimer = switchCooldown;
        LockOnto(detectedTargets[newIndex], snapAnchorsFromCamera: false);
    }

    private int CompareTargetAngleClockwise(Transform a, Transform b)
    {
        Vector3 dirA = a.position - transform.position;
        Vector3 dirB = b.position - transform.position;
        float angleA = Mathf.Atan2(dirA.x, dirA.z);
        float angleB = Mathf.Atan2(dirB.x, dirB.z);
        return angleA.CompareTo(angleB);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, lockOnRadius);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, closeThreatRadius);
    }
}
