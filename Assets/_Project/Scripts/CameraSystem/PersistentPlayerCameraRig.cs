using System;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraSystem: Build-Proof Persistent Cross-Stage Player Camera Rig (DontDestroyOnLoad Singleton).
/// - Survives across all combat stages without being destroyed.
/// - Cleanly sleeps in non-combat UI scenes (MainMenu, The Lobby, StageMap) with failsafe disabling of child cameras.
/// - Drives CinemachineOrbitalFollow with 100% FPS-independent Mouse Delta (no deltaTime bug / no 0.2s smoothing)
///   AND deadzone-filtered Gamepad Right Stick with independent Mouse/Gamepad sensitivity & Y-inversion.
/// - Dynamically binds to any spawned character once per stage (no double-bind camera pop).
/// </summary>
[DefaultExecutionOrder(-200)]
public class PersistentPlayerCameraRig : MonoBehaviour
{
    public static PersistentPlayerCameraRig Instance { get; private set; }

    [Header("1. Rig Container & Core References")]
    [Tooltip("Child container holding Main Camera, CM_FreeLook, CM_LockOn, and CM_Execution. Toggled off in non-combat UI scenes.")]
    [SerializeField] private GameObject rigContent;

    [Tooltip("The persistent URP Main Camera with CinemachineBrain and AudioListener.")]
    [SerializeField] private Camera mainCamera;

    [Tooltip("The primary Third-Person FreeLook / Orbital CinemachineCamera.")]
    [SerializeField] private CinemachineCamera freeLookCamera;

    [Tooltip("Optional Lock-On CinemachineCamera used when PlayerLockOn locks onto an enemy.")]
    [SerializeField] private CinemachineCamera lockOnCamera;

    [Tooltip("Optional CinemachineTargetGroup populated by PlayerLockOn during lock-on.")]
    [SerializeField] private CinemachineTargetGroup targetGroup;

    [Tooltip("Optional legacy CinemachineInputAxisController on CM_FreeLook (disabled automatically when Unified Look Driver is active).")]
    [SerializeField] private CinemachineInputAxisController inputAxisController;

    [Header("2. Scene Lifecycle Settings")]
    [Tooltip("Scenes where this combat camera rig will sleep (RigContent disabled) so UI/Menu cameras run without conflict.")]
    [SerializeField] private string[] nonCombatSceneNames = new string[]
    {
        "MainMenu",
        "The Lobby",
        "StageMap",
        "chaBUild"
    };

    [Tooltip("Automatically disable any duplicate Camera, AudioListener, or CinemachineCamera found in combat stage scenes.")]
    [SerializeField] private bool autoDisableDuplicateSceneCameras = true;

    [Header("3. Dynamic Player Binding Settings")]
    [Tooltip("Tag used as a fallback search if a player is already spawned when a combat stage loads.")]
    [SerializeField] private string playerTag = "Player";

    [Tooltip("Preferred child Transform name on the player to track (e.g., CameraTarget). Auto-created if missing on future characters.")]
    [SerializeField] private string cameraTargetChildName = "CameraTarget";

    [Tooltip("Local Y height used when auto-creating a CameraTarget child on a character prefab that doesn't have one.")]
    [SerializeField] private float defaultTargetHeightOffset = 1.45f;

    [Header("4. Stage Entry Camera Snap Settings")]
    [Tooltip("Distance behind the newly spawned player to snap the camera on bind (prevents fly-in from previous stage coordinates).")]
    [SerializeField] private float initialSnapBackDistance = 4.5f;

    [Tooltip("Vertical offset above CameraTarget when snapping the camera behind a newly spawned player.")]
    [SerializeField] private float initialSnapUpOffset = 1.2f;

    [Header("5. Build-Proof Cross-Input Look Settings (FPS-Independent)")]
    [Tooltip("Use unified FPS-independent Mouse + Gamepad look driver reading PlayerInputReader (disables legacy package-asset axis controller).")]
    [SerializeField] private bool useUnifiedInputDriver = true;

    [Tooltip("Automatically scale look sensitivity from GameProgressionManager.")]
    [SerializeField] private bool syncMouseSensitivity = true;

    [Tooltip("Base mouse rotation in degrees per pixel at 1.0x sensitivity (strictly FPS-independent).")]
    [SerializeField] private float mouseDegreesPerPixel = 0.14f;

    [Tooltip("Base gamepad right-stick horizontal speed in degrees/sec at 1.0x sensitivity.")]
    [SerializeField] private float gamepadYawDegPerSec = 170f;

    [Tooltip("Base gamepad right-stick vertical speed in degrees/sec at 1.0x sensitivity.")]
    [SerializeField] private float gamepadPitchDegPerSec = 115f;

    [Tooltip("Response curve exponent for gamepad right stick (>1 gives finer precision near center).")]
    [Range(1.0f, 2.5f)]
    [SerializeField] private float gamepadResponseExponent = 1.45f;

    [Tooltip("Minimum allowed sensitivity multiplier.")]
    [SerializeField] private float minSensitivityMultiplier = 0.2f;

    [Tooltip("Maximum allowed sensitivity multiplier.")]
    [SerializeField] private float maxSensitivityMultiplier = 3.0f;

    private float[] cachedBaseAxisGains;
    private bool baseAxisGainsCached;
    private CinemachineOrbitalFollow cachedOrbitalFollow;
    private PlayerInputReader boundInputReader;
    private Transform currentPlayerRoot;
    private Transform currentCameraTarget;
    private bool isCombatSceneActive;
    private GameProgressionManager subscribedProgressionManager;

    private float activeMouseSensitivity = 1.0f;
    private float activeGamepadSensitivity = 1.0f;
    private bool invertLookY = false;
    private float nextBindVerifyUnscaledTime = 0f;

    public Camera MainCamera => mainCamera;
    public CinemachineCamera FreeLookCamera => freeLookCamera;
    public CinemachineCamera LockOnCamera => lockOnCamera;
    public CinemachineTargetGroup TargetGroup => targetGroup;
    public Transform CurrentPlayerRoot => currentPlayerRoot;
    public bool IsCombatSceneActive => isCombatSceneActive;

    public event Action<Transform> OnPlayerBound;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    public static void BindPlayer(Transform playerRoot)
    {
        if (Instance != null)
        {
            Instance.BindToPlayer(playerRoot);
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (transform.parent != null)
        {
            transform.SetParent(null, false);
        }

        DontDestroyOnLoad(gameObject);

        ResolveInternalReferences();
        CacheBaseAxisGains();
        ConfigureLookDriverMode();

        SceneManager.sceneLoaded += OnSceneLoaded;
        PlayerMovement.OnPlayerSpawned += HandlePlayerSpawned;

        EvaluateSceneState(SceneManager.GetActiveScene());
    }

    private void Start()
    {
        SubscribeToProgressionManager();
        SyncSensitivityFromProgression();
    }

    private void OnDestroy()
    {
        if (Instance != this) return;

        SceneManager.sceneLoaded -= OnSceneLoaded;
        PlayerMovement.OnPlayerSpawned -= HandlePlayerSpawned;

        if (subscribedProgressionManager != null)
        {
            subscribedProgressionManager.OnProgressionChanged -= HandleProgressionChanged;
            subscribedProgressionManager = null;
        }

        Instance = null;
    }

    private void Update()
    {
        if (!useUnifiedInputDriver || !isCombatSceneActive) return;
        if (cachedOrbitalFollow == null || freeLookCamera == null || !freeLookCamera.isActiveAndEnabled) return;
        if (lockOnCamera != null && lockOnCamera.gameObject.activeInHierarchy) return;
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed || !CursorFocusService.IsApplicationFocused) return;

        PlayerInputReader input = boundInputReader != null ? boundInputReader : PlayerInputReader.ActiveInstance;
        if (input == null) return;

        float yawDelta = 0f;
        float pitchDelta = 0f;
        float ySign = invertLookY ? 1f : -1f;

        // 1. Mouse Delta: strictly pixel-displacement (NEVER multiply by Time.deltaTime -> 100% FPS-independent!)
        if (Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 mDelta = input.MouseLookDelta;
            if (mDelta.sqrMagnitude > 0.0001f)
            {
                float scale = mouseDegreesPerPixel * activeMouseSensitivity;
                yawDelta += mDelta.x * scale;
                pitchDelta += mDelta.y * scale * ySign;
            }
        }

        // 2. Gamepad Right Stick: rate-based * Time.deltaTime with smooth precision response curve
        Vector2 stick = input.GamepadLookStick;
        if (stick.sqrMagnitude > 0.0001f)
        {
            float mag = stick.magnitude;
            float curvedMag = Mathf.Pow(Mathf.Clamp01(mag), gamepadResponseExponent);
            Vector2 shaped = (stick / mag) * curvedMag;
            float dt = Time.deltaTime;
            yawDelta += shaped.x * gamepadYawDegPerSec * activeGamepadSensitivity * dt;
            pitchDelta += shaped.y * gamepadPitchDegPerSec * activeGamepadSensitivity * dt * ySign;
        }

        if (Mathf.Abs(yawDelta) > 0.0001f)
        {
            float nextYaw = cachedOrbitalFollow.HorizontalAxis.Value + yawDelta;
            if (cachedOrbitalFollow.HorizontalAxis.Wrap)
            {
                nextYaw = WrapAngle180(nextYaw);
            }
            else
            {
                nextYaw = Mathf.Clamp(nextYaw, cachedOrbitalFollow.HorizontalAxis.Range.x, cachedOrbitalFollow.HorizontalAxis.Range.y);
            }
            cachedOrbitalFollow.HorizontalAxis.Value = nextYaw;
        }

        if (Mathf.Abs(pitchDelta) > 0.0001f)
        {
            float nextPitch = cachedOrbitalFollow.VerticalAxis.Value + pitchDelta;
            cachedOrbitalFollow.VerticalAxis.Value = Mathf.Clamp(
                nextPitch,
                cachedOrbitalFollow.VerticalAxis.Range.x,
                cachedOrbitalFollow.VerticalAxis.Range.y);
        }
    }

    private void LateUpdate()
    {
        // Zero-GC self-healing camera bind guard: only runs when Follow / TrackingTarget is missing in a combat scene
        if (!isCombatSceneActive) return;

        bool needsRebind = currentPlayerRoot == null
            || currentCameraTarget == null
            || (freeLookCamera != null && freeLookCamera.Target.TrackingTarget == null)
            || (lockOnCamera != null && lockOnCamera.Target.TrackingTarget == null && !lockOnCamera.gameObject.activeInHierarchy);

        if (!needsRebind) return;
        if (Time.unscaledTime < nextBindVerifyUnscaledTime) return;
        nextBindVerifyUnscaledTime = Time.unscaledTime + 0.15f;

        if (currentPlayerRoot != null)
        {
            BindToPlayer(currentPlayerRoot);
        }
        else
        {
            TryFindAndBindExistingPlayer();
        }
    }

    private static float WrapAngle180(float angle)
    {
        angle %= 360f;
        if (angle > 180f) angle -= 360f;
        else if (angle < -180f) angle += 360f;
        return angle;
    }

    private void ConfigureLookDriverMode()
    {
        if (inputAxisController != null)
        {
            inputAxisController.enabled = !useUnifiedInputDriver;
        }
    }

    // =========================================================================
    // 1. SCENE LIFECYCLE & DUPLICATE CAMERA PROTECTION
    // =========================================================================

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;

        EvaluateSceneState(scene);
    }

    private void EvaluateSceneState(Scene scene)
    {
        bool isNonCombat = IsNonCombatScene(scene.name);
        isCombatSceneActive = !isNonCombat;
        nextBindVerifyUnscaledTime = 0f;

        if (isNonCombat)
        {
            UnbindPlayer();
            SetRigActive(false);
            return;
        }

        // Preserve player if StagePlayerSpawner.Awake() already spawned & bound it for THIS exact scene before sceneLoaded fired!
        bool alreadyBoundForThisScene = currentPlayerRoot != null && currentPlayerRoot.gameObject.scene == scene;
        if (!alreadyBoundForThisScene)
        {
            UnbindPlayer();
        }

        SetRigActive(true);

        if (autoDisableDuplicateSceneCameras)
        {
            DisableDuplicateSceneCameras();
        }

        SubscribeToProgressionManager();
        SyncSensitivityFromProgression();

        if (alreadyBoundForThisScene)
        {
            EnsureBoundToPlayer(currentPlayerRoot);
        }
        else
        {
            TryFindAndBindExistingPlayer();
        }
    }

    private bool IsNonCombatScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName) || nonCombatSceneNames == null) return false;

        for (int i = 0; i < nonCombatSceneNames.Length; i++)
        {
            if (!string.IsNullOrEmpty(nonCombatSceneNames[i]) &&
                string.Equals(sceneName, nonCombatSceneNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void SetRigActive(bool active)
    {
        if (rigContent != null && rigContent != gameObject)
        {
            rigContent.SetActive(active);
        }

        // Failsafe: ensure main camera & virtual cameras are toggled even if prefab hierarchy wasn't reparented yet
        if (mainCamera != null && mainCamera.gameObject != gameObject &&
            (rigContent == null || !mainCamera.transform.IsChildOf(rigContent.transform)))
        {
            mainCamera.gameObject.SetActive(active);
        }

        if (freeLookCamera != null && freeLookCamera.gameObject != gameObject &&
            (rigContent == null || !freeLookCamera.transform.IsChildOf(rigContent.transform)))
        {
            freeLookCamera.gameObject.SetActive(active);
        }

        if (lockOnCamera != null && lockOnCamera.gameObject != gameObject)
        {
            lockOnCamera.gameObject.SetActive(false);
        }
    }

    private void DisableDuplicateSceneCameras()
    {
        Camera[] sceneCameras = FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
        for (int i = 0; i < sceneCameras.Length; i++)
        {
            Camera cam = sceneCameras[i];
            if (cam == null || cam.transform.IsChildOf(transform)) continue;
            if (cam.targetTexture != null) continue;
            cam.gameObject.SetActive(false);
        }

        AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            if (listener == null || listener.transform.IsChildOf(transform)) continue;
            listener.enabled = false;
        }

        CinemachineCamera[] cmCameras = FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Exclude);
        for (int i = 0; i < cmCameras.Length; i++)
        {
            CinemachineCamera cmCam = cmCameras[i];
            if (cmCam == null || cmCam.transform.IsChildOf(transform)) continue;
            cmCam.gameObject.SetActive(false);
        }
    }

    // =========================================================================
    // 2. DYNAMIC MULTI-CHARACTER AUTO-BINDING
    // =========================================================================

    private void HandlePlayerSpawned(Transform playerRoot)
    {
        if (!isCombatSceneActive || playerRoot == null) return;
        BindToPlayer(playerRoot);
    }

    private void TryFindAndBindExistingPlayer()
    {
        if (currentPlayerRoot != null) return;

        if (StagePlayerSpawner.CurrentPlayer != null)
        {
            BindToPlayer(StagePlayerSpawner.CurrentPlayer.transform);
            return;
        }

        PlayerMovement existingMovement = FindAnyObjectByType<PlayerMovement>();
        if (existingMovement != null)
        {
            BindToPlayer(existingMovement.transform);
            return;
        }

        if (!string.IsNullOrEmpty(playerTag))
        {
            GameObject taggedPlayer = GameObject.FindWithTag(playerTag);
            if (taggedPlayer != null)
            {
                BindToPlayer(taggedPlayer.transform);
            }
        }
    }

    /// <summary>
    /// Guarantees CM_FreeLook and CM_LockOn are actively bound to the specified player without unnecessary camera pop.
    /// </summary>
    public void EnsureBoundToPlayer(Transform playerRoot)
    {
        if (playerRoot == null) return;

        bool targetsValid = currentPlayerRoot == playerRoot
            && currentCameraTarget != null
            && isCombatSceneActive
            && (freeLookCamera == null || (freeLookCamera.Target.TrackingTarget != null && freeLookCamera.gameObject.activeInHierarchy))
            && (lockOnCamera == null || lockOnCamera.Target.TrackingTarget != null || lockOnCamera.gameObject.activeInHierarchy);

        if (targetsValid) return;

        BindToPlayer(playerRoot);
    }

    public void BindToPlayer(Transform playerRoot)
    {
        if (playerRoot == null) return;

        if (freeLookCamera == null || mainCamera == null)
        {
            ResolveInternalReferences();
        }

        bool targetsIntact = currentCameraTarget != null
            && (freeLookCamera == null || freeLookCamera.Target.TrackingTarget != null)
            && (lockOnCamera == null || lockOnCamera.Target.TrackingTarget != null);

        // Prevent redundant double-bind (sceneLoaded + PlayerMovement.Start) from re-snapping the camera while targets are already valid!
        if (currentPlayerRoot == playerRoot && isCombatSceneActive && targetsIntact)
        {
            return;
        }

        if (!isCombatSceneActive)
        {
            isCombatSceneActive = true;
            SetRigActive(true);
            if (autoDisableDuplicateSceneCameras)
            {
                DisableDuplicateSceneCameras();
            }
        }

        Transform targetTransform = ResolveOrCreateCameraTarget(playerRoot);

        currentPlayerRoot = playerRoot;
        currentCameraTarget = targetTransform;
        boundInputReader = playerRoot.GetComponent<PlayerInputReader>();

        if (freeLookCamera != null)
        {
            freeLookCamera.Target.TrackingTarget = targetTransform;
            freeLookCamera.Target.CustomLookAtTarget = false;
            freeLookCamera.Target.LookAtTarget = null;
            freeLookCamera.gameObject.SetActive(true);

            Vector3 backDir = playerRoot.forward.sqrMagnitude > 0.001f ? playerRoot.forward : Vector3.forward;
            Vector3 snapPos = targetTransform.position - (backDir * initialSnapBackDistance) + (Vector3.up * initialSnapUpOffset);
            Vector3 lookDir = targetTransform.position - snapPos;
            Quaternion snapRot = lookDir.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                : playerRoot.rotation;

            freeLookCamera.ForceCameraPosition(snapPos, snapRot);

            if (cachedOrbitalFollow != null)
            {
                float initialYaw = Mathf.Atan2(backDir.x, backDir.z) * Mathf.Rad2Deg;
                cachedOrbitalFollow.HorizontalAxis.Value = WrapAngle180(initialYaw);
                cachedOrbitalFollow.VerticalAxis.Value = Mathf.Clamp(17.5f, cachedOrbitalFollow.VerticalAxis.Range.x, cachedOrbitalFollow.VerticalAxis.Range.y);
            }
        }

        if (targetGroup != null)
        {
            targetGroup.Targets.Clear();
        }

        if (lockOnCamera != null)
        {
            lockOnCamera.Target.TrackingTarget = targetTransform;
            lockOnCamera.Target.CustomLookAtTarget = false;
            lockOnCamera.Target.LookAtTarget = null;
            lockOnCamera.gameObject.SetActive(false);
        }

        if (playerRoot.TryGetComponent<PlayerMovement>(out var movement) && mainCamera != null)
        {
            movement.SetCameraTransform(mainCamera.transform);
        }

        if (playerRoot.TryGetComponent<PlayerLockOn>(out var lockOn))
        {
            lockOn.BindCameraRig(mainCamera, freeLookCamera, lockOnCamera, targetGroup);
        }

        if (playerRoot.TryGetComponent<PlayerStateMachine>(out var stateMachine) && mainCamera != null)
        {
            stateMachine.SetMainCamera(mainCamera);
        }

        ConfigureLookDriverMode();
        SyncSensitivityFromProgression();
        OnPlayerBound?.Invoke(playerRoot);
    }

    public void UnbindPlayer()
    {
        currentPlayerRoot = null;
        currentCameraTarget = null;
        boundInputReader = null;

        if (targetGroup != null)
        {
            targetGroup.Targets.Clear();
        }

        if (freeLookCamera != null)
        {
            freeLookCamera.Target.TrackingTarget = null;
            freeLookCamera.Target.LookAtTarget = null;
        }

        if (lockOnCamera != null)
        {
            lockOnCamera.Target.TrackingTarget = null;
            lockOnCamera.Target.LookAtTarget = null;
            lockOnCamera.gameObject.SetActive(false);
        }
    }

    private Transform ResolveOrCreateCameraTarget(Transform playerRoot)
    {
        if (!string.IsNullOrEmpty(cameraTargetChildName))
        {
            Transform existingTarget = FindChildRecursive(playerRoot, cameraTargetChildName);
            if (existingTarget != null) return existingTarget;
        }

        GameObject pivotObj = new GameObject(string.IsNullOrEmpty(cameraTargetChildName) ? "CameraTarget" : cameraTargetChildName);
        pivotObj.transform.SetParent(playerRoot, false);
        pivotObj.transform.localPosition = new Vector3(0f, defaultTargetHeightOffset, 0f);
        pivotObj.transform.localRotation = Quaternion.identity;
        return pivotObj.transform;
    }

    private static Transform FindChildRecursive(Transform parent, string targetName)
    {
        int childCount = parent.childCount;
        for (int i = 0; i < childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return child;
            }

            if (child.childCount > 0)
            {
                Transform nested = FindChildRecursive(child, targetName);
                if (nested != null) return nested;
            }
        }

        return null;
    }

    // =========================================================================
    // 3. LIVE MOUSE & GAMEPAD SENSITIVITY SYNC
    // =========================================================================

    private void SubscribeToProgressionManager()
    {
        if (!syncMouseSensitivity) return;

        GameProgressionManager mgr = GameProgressionManager.Instance;
        if (mgr == null || mgr == subscribedProgressionManager) return;

        if (subscribedProgressionManager != null)
        {
            subscribedProgressionManager.OnProgressionChanged -= HandleProgressionChanged;
        }

        subscribedProgressionManager = mgr;
        subscribedProgressionManager.OnProgressionChanged += HandleProgressionChanged;
    }

    private void HandleProgressionChanged()
    {
        SyncSensitivityFromProgression();
    }

    private void SyncSensitivityFromProgression()
    {
        if (!syncMouseSensitivity) return;

        float mouseSens = subscribedProgressionManager != null
            ? subscribedProgressionManager.MouseSensitivity
            : 1.0f;
        float padSens = subscribedProgressionManager != null
            ? subscribedProgressionManager.GamepadSensitivity
            : mouseSens;
        invertLookY = subscribedProgressionManager != null && subscribedProgressionManager.InvertLookY;

        ApplyMouseSensitivity(mouseSens);
        ApplyGamepadSensitivity(padSens);
    }

    public void ApplyMouseSensitivity(float sensitivityMultiplier)
    {
        float clamped = Mathf.Clamp(sensitivityMultiplier, minSensitivityMultiplier, maxSensitivityMultiplier);
        activeMouseSensitivity = clamped;

        if (useUnifiedInputDriver || inputAxisController == null || inputAxisController.Controllers == null) return;

        if (!baseAxisGainsCached)
        {
            CacheBaseAxisGains();
        }

        var controllers = inputAxisController.Controllers;
        int count = Mathf.Min(controllers.Count, cachedBaseAxisGains != null ? cachedBaseAxisGains.Length : 0);

        for (int i = 0; i < count; i++)
        {
            if (controllers[i] == null || controllers[i].Input == null) continue;
            // Never scale Orbit Scale / Zoom with Look sensitivity
            if (!string.IsNullOrEmpty(controllers[i].Name) &&
                controllers[i].Name.IndexOf("Scale", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }
            controllers[i].Input.Gain = cachedBaseAxisGains[i] * clamped;
        }
    }

    public void ApplyGamepadSensitivity(float sensitivityMultiplier)
    {
        activeGamepadSensitivity = Mathf.Clamp(sensitivityMultiplier, minSensitivityMultiplier, maxSensitivityMultiplier);
    }

    private void CacheBaseAxisGains()
    {
        if (baseAxisGainsCached) return;

        if (inputAxisController == null || inputAxisController.Controllers == null)
        {
            cachedBaseAxisGains = Array.Empty<float>();
            return;
        }

        var controllers = inputAxisController.Controllers;
        int count = controllers.Count;
        cachedBaseAxisGains = new float[count];

        for (int i = 0; i < count; i++)
        {
            cachedBaseAxisGains[i] = (controllers[i] != null && controllers[i].Input != null)
                ? controllers[i].Input.Gain
                : 1.0f;
        }
        baseAxisGainsCached = true;
    }

    // =========================================================================
    // 4. INTERNAL REFERENCE AUTO-RESOLUTION
    // =========================================================================

    private void ResolveInternalReferences()
    {
        if ((rigContent == null || rigContent == gameObject) && transform.childCount > 0)
        {
            Transform foundRig = transform.Find("RigContent");
            if (foundRig == null) foundRig = transform.Find("Rig Content");
            rigContent = foundRig != null ? foundRig.gameObject : transform.GetChild(0).gameObject;
        }

        if (mainCamera == null)
        {
            mainCamera = GetComponentInChildren<Camera>(true);
        }

        if (freeLookCamera == null || lockOnCamera == null)
        {
            CinemachineCamera[] childCams = GetComponentsInChildren<CinemachineCamera>(true);
            for (int i = 0; i < childCams.Length; i++)
            {
                CinemachineCamera cm = childCams[i];
                if (cm == null) continue;

                if (freeLookCamera == null && cm.name.IndexOf("FreeLook", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    freeLookCamera = cm;
                }
                else if (lockOnCamera == null && cm.name.IndexOf("LockOn", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    lockOnCamera = cm;
                }
            }

            if (freeLookCamera == null && childCams.Length > 0)
            {
                freeLookCamera = childCams[0];
            }
        }

        if (freeLookCamera != null)
        {
            cachedOrbitalFollow = freeLookCamera.GetComponent<CinemachineOrbitalFollow>();
        }

        if (targetGroup == null)
        {
            targetGroup = GetComponentInChildren<CinemachineTargetGroup>(true);
        }

        if (inputAxisController == null && freeLookCamera != null)
        {
            inputAxisController = freeLookCamera.GetComponent<CinemachineInputAxisController>();
        }

        if (inputAxisController == null)
        {
            inputAxisController = GetComponentInChildren<CinemachineInputAxisController>(true);
        }
    }
}
