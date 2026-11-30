using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Active control scheme tracked automatically on any device input for seamless KB+M <-> Gamepad hot-swap.
/// </summary>
public enum InputControlSchemeType
{
    KeyboardMouse = 0,
    Gamepad = 1
}

/// <summary>
/// MovementSystem: Centralized, Zero-GC Cross-Input Reader & Action Buffer.
/// - Single owner of InputSystem_Actions (eliminates disposal races and duplicate raw device polling).
/// - Separates Mouse Look Delta (pixel-displacement, zero deltaTime bug) from Gamepad Right Stick (deadzone + rate).
/// - Provides a 0.18s HoYoverse-style input buffer for Attack, Dodge, Guard/Parry, Skill, and Shockwave Break.
/// - Full Gamepad parity: Move, Look, Attack, Dodge, Guard/Parry, Skill, Lock-On, Lock Switch, Pause, and UI Advance/Cancel.
/// </summary>
[DefaultExecutionOrder(-190)]
public class PlayerInputReader : MonoBehaviour
{
    public static PlayerInputReader ActiveInstance { get; private set; }

    [Header("1. Analog Deadzones & Buffer")]
    [Tooltip("Radial inner deadzone for left movement stick to prevent drift.")]
    [Range(0.05f, 0.35f)]
    [SerializeField] private float moveStickDeadzone = 0.14f;

    [Tooltip("Radial inner deadzone for right camera stick.")]
    [Range(0.05f, 0.35f)]
    [SerializeField] private float lookStickDeadzone = 0.15f;

    [Tooltip("Duration (seconds) that pressed combat inputs remain buffered so rapid actions never drop.")]
    [Range(0.05f, 0.35f)]
    [SerializeField] private float inputBufferDuration = 0.18f;

    [Header("2. Right-Click Binding Option")]
    [Tooltip("When true, Right Mouse Button triggers Active Skill instead of Guard/Parry (legacy mode). Default false so RMB = Guard/Parry.")]
    [SerializeField] private bool rightClickAsSkill = false;

    private InputSystem_Actions generatedActions;

    // Dedicated zero-GC supplemental actions so InputSystem_Actions.cs never drifts out of sync
    private InputAction mouseLookAction;
    private InputAction gamepadLookAction;
    private InputAction attackButtonAction;
    private InputAction dodgeButtonAction;
    private InputAction skillButtonAction;
    private InputAction guardButtonAction;
    private InputAction shockwaveButtonAction;
    private InputAction lockOnButtonAction;
    private InputAction lockSwitchNextAction;
    private InputAction lockSwitchPrevAction;
    private InputAction mouseScrollAction;
    private InputAction pauseButtonAction;
    private InputAction uiAdvanceAction;
    private InputAction uiCancelAction;

    // Frame-sampled continuous inputs
    private Vector2 moveInput;
    private Vector2 mouseLookDelta;
    private Vector2 gamepadLookStick;
    private float mouseScrollDeltaY;
    private bool isGuardHeld;

    // Input buffer expiry timestamps (unscaled so buffer works through hit-stop!)
    private float attackBufferUntil = -10f;
    private float dodgeBufferUntil = -10f;
    private float skillBufferUntil = -10f;
    private float guardBufferUntil = -10f;
    private float shockwaveBufferUntil = -10f;

    // Right-stick flick state for Lock-On target switching on Gamepad
    private bool rightStickSwitchReady = true;

    public InputSystem_Actions RawActions => generatedActions;
    public InputControlSchemeType CurrentScheme { get; private set; } = InputControlSchemeType.KeyboardMouse;

    public Vector2 MoveInput => moveInput;
    public Vector2 MouseLookDelta => mouseLookDelta;
    public Vector2 GamepadLookStick => gamepadLookStick;
    public float MouseScrollDeltaY => mouseScrollDeltaY;
    public bool IsGuardHeld => isGuardHeld;

    public bool HasBufferedAttack => Time.unscaledTime <= attackBufferUntil;
    public bool HasBufferedDodge => Time.unscaledTime <= dodgeBufferUntil;
    public bool HasBufferedSkill => Time.unscaledTime <= skillBufferUntil;
    public bool HasBufferedGuard => Time.unscaledTime <= guardBufferUntil;
    public bool HasBufferedShockwave => Time.unscaledTime <= shockwaveBufferUntil;

    public event Action OnAttackPressed;
    public event Action OnDodgePressed;
    public event Action OnSkillPressed;
    public event Action OnGuardPressed;
    public event Action OnGuardReleased;
    public event Action OnShockwavePressed;
    public event Action OnLockOnPressed;
    public event Action<int> OnLockTargetSwitch;
    public static event Action OnPausePressedGlobal;
    public static event Action OnUIAdvancePressedGlobal;
    public static event Action OnUICancelPressedGlobal;
    public static event Action<InputControlSchemeType> OnControlSchemeChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ActiveInstance = null;
        OnPausePressedGlobal = null;
        OnUIAdvancePressedGlobal = null;
        OnUICancelPressedGlobal = null;
        OnControlSchemeChanged = null;
    }

    private void Awake()
    {
        ActiveInstance = this;
        BuildInputActions();
    }

    private void BuildInputActions()
    {
        generatedActions = new InputSystem_Actions();

        // Separate Mouse Delta vs Gamepad Stick for 100% FPS-independent camera rotation
        mouseLookAction = new InputAction("MouseLook", InputActionType.Value, expectedControlType: "Vector2");
        mouseLookAction.AddBinding("<Pointer>/delta");

        gamepadLookAction = new InputAction("GamepadLook", InputActionType.Value, expectedControlType: "Vector2");
        gamepadLookAction.AddBinding("<Gamepad>/rightStick");

        // Combat Actions (KB+M + Gamepad full parity)
        attackButtonAction = new InputAction("CombatAttack", InputActionType.Button);
        attackButtonAction.AddBinding("<Mouse>/leftButton");
        attackButtonAction.AddBinding("<Keyboard>/j");
        attackButtonAction.AddBinding("<Gamepad>/buttonWest");
        attackButtonAction.AddBinding("<Gamepad>/rightTrigger");

        dodgeButtonAction = new InputAction("CombatDodge", InputActionType.Button);
        dodgeButtonAction.AddBinding("<Keyboard>/leftShift");
        dodgeButtonAction.AddBinding("<Keyboard>/space");
        dodgeButtonAction.AddBinding("<Gamepad>/buttonEast");

        skillButtonAction = new InputAction("CombatSkill", InputActionType.Button);
        skillButtonAction.AddBinding("<Keyboard>/e");
        skillButtonAction.AddBinding("<Keyboard>/f");
        skillButtonAction.AddBinding("<Gamepad>/buttonNorth");
        if (rightClickAsSkill)
        {
            skillButtonAction.AddBinding("<Mouse>/rightButton");
        }

        guardButtonAction = new InputAction("CombatGuard", InputActionType.Button);
        if (!rightClickAsSkill)
        {
            guardButtonAction.AddBinding("<Mouse>/rightButton");
        }
        guardButtonAction.AddBinding("<Keyboard>/k");
        guardButtonAction.AddBinding("<Gamepad>/leftShoulder");
        guardButtonAction.AddBinding("<Gamepad>/leftTrigger");

        shockwaveButtonAction = new InputAction("CombatShockwave", InputActionType.Button);
        shockwaveButtonAction.AddBinding("<Keyboard>/r");
        shockwaveButtonAction.AddBinding("<Gamepad>/rightShoulder");

        // Lock-On & Target Switching (KB+M + Gamepad)
        lockOnButtonAction = new InputAction("CombatLockOn", InputActionType.Button);
        lockOnButtonAction.AddBinding("<Mouse>/middleButton");
        lockOnButtonAction.AddBinding("<Keyboard>/tab");
        lockOnButtonAction.AddBinding("<Keyboard>/q");
        lockOnButtonAction.AddBinding("<Gamepad>/rightStickPress");

        lockSwitchNextAction = new InputAction("LockSwitchNext", InputActionType.Button);
        lockSwitchNextAction.AddBinding("<Keyboard>/c");
        lockSwitchNextAction.AddBinding("<Mouse>/forwardButton");
        lockSwitchNextAction.AddBinding("<Gamepad>/dpad/right");

        lockSwitchPrevAction = new InputAction("LockSwitchPrev", InputActionType.Button);
        lockSwitchPrevAction.AddBinding("<Keyboard>/z");
        lockSwitchPrevAction.AddBinding("<Mouse>/backButton");
        lockSwitchPrevAction.AddBinding("<Gamepad>/dpad/left");

        mouseScrollAction = new InputAction("MouseScrollY", InputActionType.Value, expectedControlType: "Vector2");
        mouseScrollAction.AddBinding("<Mouse>/scroll");

        // Pause & UI Overlay Parity (works even while Time.timeScale == 0!)
        pauseButtonAction = new InputAction("GlobalPause", InputActionType.Button);
        pauseButtonAction.AddBinding("<Keyboard>/escape");
        pauseButtonAction.AddBinding("<Gamepad>/start");

        uiAdvanceAction = new InputAction("UIAdvance", InputActionType.Button);
        uiAdvanceAction.AddBinding("<Keyboard>/space");
        uiAdvanceAction.AddBinding("<Keyboard>/enter");
        uiAdvanceAction.AddBinding("<Gamepad>/buttonSouth");

        uiCancelAction = new InputAction("UICancel", InputActionType.Button);
        uiCancelAction.AddBinding("<Keyboard>/escape");
        uiCancelAction.AddBinding("<Gamepad>/buttonEast");
    }

    private void OnEnable()
    {
        if (generatedActions == null) BuildInputActions();

        generatedActions.Player.Enable();
        EnableAndSubscribeAll();
    }

    private void OnDisable()
    {
        DisableAndUnsubscribeAll();
        generatedActions?.Player.Disable();
        ClearAllBuffers();
        isGuardHeld = false;
        moveInput = Vector2.zero;
        mouseLookDelta = Vector2.zero;
        gamepadLookStick = Vector2.zero;
    }

    private void OnDestroy()
    {
        if (ActiveInstance == this) ActiveInstance = null;

        DisableAndUnsubscribeAll();
        mouseLookAction?.Dispose();
        gamepadLookAction?.Dispose();
        attackButtonAction?.Dispose();
        dodgeButtonAction?.Dispose();
        skillButtonAction?.Dispose();
        guardButtonAction?.Dispose();
        shockwaveButtonAction?.Dispose();
        lockOnButtonAction?.Dispose();
        lockSwitchNextAction?.Dispose();
        lockSwitchPrevAction?.Dispose();
        mouseScrollAction?.Dispose();
        pauseButtonAction?.Dispose();
        uiAdvanceAction?.Dispose();
        uiCancelAction?.Dispose();

        generatedActions?.Dispose();
        generatedActions = null;
    }

    private void EnableAndSubscribeAll()
    {
        mouseLookAction.Enable();
        gamepadLookAction.Enable();
        mouseScrollAction.Enable();

        attackButtonAction.performed += HandleAttackPerformed;
        dodgeButtonAction.performed += HandleDodgePerformed;
        skillButtonAction.performed += HandleSkillPerformed;
        guardButtonAction.started += HandleGuardStarted;
        guardButtonAction.canceled += HandleGuardCanceled;
        shockwaveButtonAction.performed += HandleShockwavePerformed;
        lockOnButtonAction.performed += HandleLockOnPerformed;
        lockSwitchNextAction.performed += HandleLockSwitchNext;
        lockSwitchPrevAction.performed += HandleLockSwitchPrev;
        pauseButtonAction.performed += HandlePausePerformed;
        uiAdvanceAction.performed += HandleUIAdvancePerformed;
        uiCancelAction.performed += HandleUICancelPerformed;

        attackButtonAction.Enable();
        dodgeButtonAction.Enable();
        skillButtonAction.Enable();
        guardButtonAction.Enable();
        shockwaveButtonAction.Enable();
        lockOnButtonAction.Enable();
        lockSwitchNextAction.Enable();
        lockSwitchPrevAction.Enable();
        pauseButtonAction.Enable();
        uiAdvanceAction.Enable();
        uiCancelAction.Enable();
    }

    private void DisableAndUnsubscribeAll()
    {
        if (attackButtonAction == null) return;

        attackButtonAction.performed -= HandleAttackPerformed;
        dodgeButtonAction.performed -= HandleDodgePerformed;
        skillButtonAction.performed -= HandleSkillPerformed;
        guardButtonAction.started -= HandleGuardStarted;
        guardButtonAction.canceled -= HandleGuardCanceled;
        shockwaveButtonAction.performed -= HandleShockwavePerformed;
        lockOnButtonAction.performed -= HandleLockOnPerformed;
        lockSwitchNextAction.performed -= HandleLockSwitchNext;
        lockSwitchPrevAction.performed -= HandleLockSwitchPrev;
        pauseButtonAction.performed -= HandlePausePerformed;
        uiAdvanceAction.performed -= HandleUIAdvancePerformed;
        uiCancelAction.performed -= HandleUICancelPerformed;

        mouseLookAction.Disable();
        gamepadLookAction.Disable();
        mouseScrollAction.Disable();
        attackButtonAction.Disable();
        dodgeButtonAction.Disable();
        skillButtonAction.Disable();
        guardButtonAction.Disable();
        shockwaveButtonAction.Disable();
        lockOnButtonAction.Disable();
        lockSwitchNextAction.Disable();
        lockSwitchPrevAction.Disable();
        pauseButtonAction.Disable();
        uiAdvanceAction.Disable();
        uiCancelAction.Disable();
    }

    private void Update()
    {
        if (generatedActions == null) return;

        // 1. Sample Move with radial deadzone while preserving analog walk/run magnitude!
        Vector2 rawMove = generatedActions.Player.Move.ReadValue<Vector2>();
        moveInput = ApplyRadialDeadzone(rawMove, moveStickDeadzone, 0.95f);

        // 2. Sample Mouse Delta & Gamepad Look independently
        mouseLookDelta = mouseLookAction.ReadValue<Vector2>();
        Vector2 rawStick = gamepadLookAction.ReadValue<Vector2>();
        gamepadLookStick = ApplyRadialDeadzone(rawStick, lookStickDeadzone, 0.92f);
        mouseScrollDeltaY = mouseScrollAction.ReadValue<Vector2>().y;

        // 3. Auto-detect active device smoothly on movement/look
        if (mouseLookDelta.sqrMagnitude > 1.5f)
        {
            SetActiveScheme(InputControlSchemeType.KeyboardMouse);
        }
        else if (gamepadLookStick.sqrMagnitude > 0.04f)
        {
            SetActiveScheme(InputControlSchemeType.Gamepad);
        }
        else if (rawMove.sqrMagnitude > 0.04f && generatedActions.Player.Move.activeControl != null)
        {
            TrackDevice(generatedActions.Player.Move.activeControl.device);
        }

        // 4. Gamepad Right-Stick horizontal flick for Lock-On target switching
        if (Mathf.Abs(gamepadLookStick.x) >= 0.78f && Mathf.Abs(gamepadLookStick.y) < 0.55f)
        {
            if (rightStickSwitchReady && CursorFocusService.IsGameplayInputAllowed)
            {
                rightStickSwitchReady = false;
                OnLockTargetSwitch?.Invoke(gamepadLookStick.x > 0f ? 1 : -1);
            }
        }
        else if (Mathf.Abs(gamepadLookStick.x) <= 0.30f)
        {
            rightStickSwitchReady = true;
        }
    }

    // =========================================================================
    // INPUT BUFFER CONSUMERS (ZERO-GC)
    // =========================================================================

    public bool ConsumeBufferedAttack()
    {
        if (!HasBufferedAttack) return false;
        attackBufferUntil = -10f;
        return true;
    }

    public bool ConsumeBufferedDodge()
    {
        if (!HasBufferedDodge) return false;
        dodgeBufferUntil = -10f;
        return true;
    }

    public bool ConsumeBufferedSkill()
    {
        if (!HasBufferedSkill) return false;
        skillBufferUntil = -10f;
        return true;
    }

    public bool ConsumeBufferedGuard()
    {
        if (!HasBufferedGuard) return false;
        guardBufferUntil = -10f;
        return true;
    }

    public bool ConsumeBufferedShockwave()
    {
        if (!HasBufferedShockwave) return false;
        shockwaveBufferUntil = -10f;
        return true;
    }

    public void ClearAllBuffers()
    {
        attackBufferUntil = -10f;
        dodgeBufferUntil = -10f;
        skillBufferUntil = -10f;
        guardBufferUntil = -10f;
        shockwaveBufferUntil = -10f;
    }

    // =========================================================================
    // ACTION CALLBACKS
    // =========================================================================

    private void HandleAttackPerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        // Guard + Attack shortcut triggers Emergency 360 Shockwave Break!
        if (isGuardHeld)
        {
            shockwaveBufferUntil = Time.unscaledTime + inputBufferDuration;
            OnShockwavePressed?.Invoke();
            return;
        }

        attackBufferUntil = Time.unscaledTime + inputBufferDuration;
        OnAttackPressed?.Invoke();
    }

    private void HandleDodgePerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        dodgeBufferUntil = Time.unscaledTime + inputBufferDuration;
        OnDodgePressed?.Invoke();
    }

    private void HandleSkillPerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        skillBufferUntil = Time.unscaledTime + inputBufferDuration;
        OnSkillPressed?.Invoke();
    }

    private void HandleGuardStarted(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        isGuardHeld = true;
        guardBufferUntil = Time.unscaledTime + inputBufferDuration;
        OnGuardPressed?.Invoke();
    }

    private void HandleGuardCanceled(InputAction.CallbackContext ctx)
    {
        if (!isGuardHeld) return;
        isGuardHeld = false;
        OnGuardReleased?.Invoke();
    }

    private void HandleShockwavePerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        shockwaveBufferUntil = Time.unscaledTime + inputBufferDuration;
        OnShockwavePressed?.Invoke();
    }

    private void HandleLockOnPerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        OnLockOnPressed?.Invoke();
    }

    private void HandleLockSwitchNext(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        OnLockTargetSwitch?.Invoke(1);
    }

    private void HandleLockSwitchPrev(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (Time.timeScale <= 0.01f) return;

        OnLockTargetSwitch?.Invoke(-1);
    }

    private void HandlePausePerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        OnPausePressedGlobal?.Invoke();
    }

    private void HandleUIAdvancePerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        OnUIAdvancePressedGlobal?.Invoke();
    }

    private void HandleUICancelPerformed(InputAction.CallbackContext ctx)
    {
        TrackDevice(ctx.control?.device);
        OnUICancelPressedGlobal?.Invoke();
    }

    private void TrackDevice(InputDevice device)
    {
        if (device == null) return;
        if (device is Gamepad)
            SetActiveScheme(InputControlSchemeType.Gamepad);
        else if (device is Keyboard || device is Mouse)
            SetActiveScheme(InputControlSchemeType.KeyboardMouse);
    }

    private void SetActiveScheme(InputControlSchemeType scheme)
    {
        if (CurrentScheme == scheme) return;
        CurrentScheme = scheme;
        OnControlSchemeChanged?.Invoke(scheme);
    }

    private static Vector2 ApplyRadialDeadzone(Vector2 input, float minDeadzone, float maxDeadzone)
    {
        float mag = input.magnitude;
        if (mag <= minDeadzone) return Vector2.zero;

        float remapped = Mathf.Clamp01((mag - minDeadzone) / Mathf.Max(0.001f, maxDeadzone - minDeadzone));
        return (input / mag) * remapped;
    }
}
