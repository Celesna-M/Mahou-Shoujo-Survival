using System;
using UnityEngine;

/// <summary>
/// MovementSystem: 7-State Action FSM (Pre-Allocated Zero-GC Instances).
/// 1. Locomotion : Idle / Walk / Run
/// 2. Attack     : Basic Combo (cancels cleanly into Dash, Guard, or Skill)
/// 3. Skill      : Active Skill (committed Super Armor / Invulnerability)
/// 4. Dash       : Dodge I-Frames (can transition directly into Counter on Perfect Dodge)
/// 5. HitOrDead  : Hit Stagger (with Anti-Stunlock Dodge-Escape after 0.12s) or Death
/// 6. Guard      : Active Guard / Perfect Parry stance (reduced strafe speed)
/// 7. Counter    : Invincible Counter-Riposte / 360 Shockwave Break
/// </summary>
public enum PlayerStateType
{
    Locomotion = 0,
    Attack = 1,
    Skill = 2,
    Dash = 3,
    HitOrDead = 4,
    Guard = 5,
    Counter = 6
}

public interface IPlayerState
{
    PlayerStateType StateType { get; }
    void OnEnter(PlayerStateMachine fsm);
    void OnTick(PlayerStateMachine fsm, float deltaTime);
    void OnExit(PlayerStateMachine fsm);
}

[DefaultExecutionOrder(-120)]
public class PlayerStateMachine : MonoBehaviour
{
    [Header("1. FSM Live State Monitor")]
    [SerializeField] private PlayerStateType currentStateType = PlayerStateType.Locomotion;
    [SerializeField] private bool isDeadState = false;

    [Header("2. Attack State Aim Assist & Anti-Stunlock Hit Stagger Settings")]
    [Tooltip("Exponential facing smoothing toward camera forward during non-locked Attack State.")]
    [SerializeField] private float attackStateTurnSpeed = 7.5f;

    [Tooltip("Base Hit Stagger lockout duration (seconds).")]
    [SerializeField] private float hitStaggerDuration = 0.28f;

    [Tooltip("Minimum elapsed time in HitStagger before player can Dodge/Guard-cancel out (Anti-Stunlock Escape).")]
    [SerializeField] private float hitStaggerEscapeDelay = 0.12f;

    private IPlayerState currentState;
    private readonly LocomotionState locomotionState = new LocomotionState();
    private readonly AttackState attackState = new AttackState();
    private readonly SkillState skillState = new SkillState();
    private readonly DashState dashState = new DashState();
    private readonly HitOrDeadState hitOrDeadState = new HitOrDeadState();
    private readonly GuardState guardState = new GuardState();
    private readonly CounterState counterState = new CounterState();

    private PlayerMovement playerMovement;
    private PlayerCombat playerCombat;
    private PlayerHealth playerHealth;
    private PlayerLockOn playerLockOn;
    private PlayerDefenseController playerDefense;
    private Camera mainCam;

    private float hitStaggerTimer = 0f;
    private float hitStaggerElapsed = 0f;
    private float pendingHitStaggerOverride = -1f;

    public PlayerStateType CurrentStateType => currentStateType;
    public bool IsDead => isDeadState;
    public bool IsInLocomotion => currentStateType == PlayerStateType.Locomotion;
    public bool IsInAttack => currentStateType == PlayerStateType.Attack;
    public bool IsInSkill => currentStateType == PlayerStateType.Skill;
    public bool IsInDash => currentStateType == PlayerStateType.Dash;
    public bool IsInHitOrDead => currentStateType == PlayerStateType.HitOrDead;
    public bool IsInGuard => currentStateType == PlayerStateType.Guard;
    public bool IsInCounter => currentStateType == PlayerStateType.Counter;

    public float AttackStateTurnSpeed => attackStateTurnSpeed;
    public PlayerMovement Movement => playerMovement;
    public PlayerCombat Combat => playerCombat;
    public PlayerHealth Health => playerHealth;
    public PlayerLockOn LockOn => playerLockOn;
    public PlayerDefenseController Defense => playerDefense;
    public Camera MainCamera => mainCam;

    public void SetMainCamera(Camera cam)
    {
        if (cam != null) mainCam = cam;
    }

    public event Action<PlayerStateType, PlayerStateType> OnStateChanged;

    private void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
        playerCombat = GetComponent<PlayerCombat>();
        playerHealth = GetComponent<PlayerHealth>();
        playerLockOn = GetComponent<PlayerLockOn>();
        playerDefense = GetComponent<PlayerDefenseController>();
        mainCam = (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
            ? PersistentPlayerCameraRig.Instance.MainCamera
            : Camera.main;

        currentState = locomotionState;
        currentStateType = PlayerStateType.Locomotion;
        currentState.OnEnter(this);
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        currentState?.OnTick(this, Time.deltaTime);
    }

    // =========================================================================
    // STRICT STATE TRANSITION GATEKEEPER
    // =========================================================================

    public bool CanTransitionTo(PlayerStateType targetState, bool forceDead = false)
    {
        if (isDeadState) return false;
        if (forceDead) return true;

        switch (targetState)
        {
            case PlayerStateType.Locomotion:
                return currentStateType != PlayerStateType.Locomotion;

            case PlayerStateType.Attack:
                return currentStateType == PlayerStateType.Locomotion
                    || currentStateType == PlayerStateType.Attack
                    || currentStateType == PlayerStateType.Guard;

            case PlayerStateType.Skill:
                return currentStateType == PlayerStateType.Locomotion
                    || currentStateType == PlayerStateType.Attack
                    || currentStateType == PlayerStateType.Guard;

            case PlayerStateType.Dash:
                // Dodge cancels Locomotion, Attack, Guard, OR escapes HitStagger after 0.12s (Anti-Stunlock!)
                if (currentStateType == PlayerStateType.HitOrDead)
                    return hitStaggerElapsed >= hitStaggerEscapeDelay;

                return currentStateType == PlayerStateType.Locomotion
                    || currentStateType == PlayerStateType.Attack
                    || currentStateType == PlayerStateType.Guard;

            case PlayerStateType.Guard:
                if (currentStateType == PlayerStateType.HitOrDead)
                    return hitStaggerElapsed >= hitStaggerEscapeDelay;

                return currentStateType == PlayerStateType.Locomotion
                    || currentStateType == PlayerStateType.Attack;

            case PlayerStateType.Counter:
                return currentStateType == PlayerStateType.Locomotion
                    || currentStateType == PlayerStateType.Attack
                    || currentStateType == PlayerStateType.Guard
                    || currentStateType == PlayerStateType.Dash;

            case PlayerStateType.HitOrDead:
                return currentStateType != PlayerStateType.Dash
                    && currentStateType != PlayerStateType.Skill
                    && currentStateType != PlayerStateType.Counter;

            default:
                return false;
        }
    }

    public bool TryTransitionTo(PlayerStateType targetState, bool forceDead = false)
    {
        if (!CanTransitionTo(targetState, forceDead)) return false;

        PlayerStateType previous = currentStateType;
        if (forceDead) isDeadState = true;

        // Exit previous state and update currentStateType BEFORE cancelling combat
        // so CancelCombat() -> ReturnToLocomotionIfState(Attack) never re-entrantly mutates the transition!
        currentState?.OnExit(this);
        currentStateType = targetState;
        currentState = ResolveStateObject(targetState);

        if ((targetState == PlayerStateType.Dash || targetState == PlayerStateType.HitOrDead ||
             targetState == PlayerStateType.Guard || targetState == PlayerStateType.Counter) &&
            (previous == PlayerStateType.Attack || previous == PlayerStateType.Skill))
        {
            playerCombat?.CancelCombat();
        }

        if (targetState == PlayerStateType.HitOrDead && !isDeadState)
        {
            hitStaggerTimer = pendingHitStaggerOverride > 0f ? pendingHitStaggerOverride : hitStaggerDuration;
            hitStaggerElapsed = 0f;
            pendingHitStaggerOverride = -1f;
        }

        currentState.OnEnter(this);
        OnStateChanged?.Invoke(previous, currentStateType);
        return true;
    }

    public void TriggerHitStagger(float customDuration = -1f)
    {
        pendingHitStaggerOverride = customDuration;
        TryTransitionTo(PlayerStateType.HitOrDead, false);
        pendingHitStaggerOverride = -1f;
    }

    public void TriggerDeathState()
    {
        TryTransitionTo(PlayerStateType.HitOrDead, true);
    }

    public void ReturnToLocomotionIfState(PlayerStateType expectedCurrent)
    {
        if (!isDeadState && currentStateType == expectedCurrent)
        {
            TryTransitionTo(PlayerStateType.Locomotion);
        }
    }

    public void TickHitStaggerTimer(float dt)
    {
        if (isDeadState) return;
        hitStaggerElapsed += dt;
        hitStaggerTimer -= dt;
        if (hitStaggerTimer <= 0f)
        {
            TryTransitionTo(PlayerStateType.Locomotion);
        }
    }

    private IPlayerState ResolveStateObject(PlayerStateType type)
    {
        switch (type)
        {
            case PlayerStateType.Attack: return attackState;
            case PlayerStateType.Skill: return skillState;
            case PlayerStateType.Dash: return dashState;
            case PlayerStateType.HitOrDead: return hitOrDeadState;
            case PlayerStateType.Guard: return guardState;
            case PlayerStateType.Counter: return counterState;
            default: return locomotionState;
        }
    }

    // =========================================================================
    // 7 CONCRETE FSM STATES (ZERO-GC PRE-ALLOCATED INSTANCES)
    // =========================================================================

    private sealed class LocomotionState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Locomotion;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null)
            {
                fsm.Movement.CanMove = true;
                fsm.Movement.MoveSpeedMultiplier = 1.0f;
            }
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime) { }
        public void OnExit(PlayerStateMachine fsm) { }
    }

    private sealed class AttackState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Attack;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null) fsm.Movement.CanMove = false;
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime)
        {
            if (fsm.LockOn != null && fsm.LockOn.IsLockedOn) return;

            if (fsm.MainCamera != null)
            {
                Vector3 camForward = fsm.MainCamera.transform.forward;
                camForward.y = 0f;
                if (camForward.sqrMagnitude > 0.01f)
                {
                    Quaternion desiredRot = Quaternion.LookRotation(camForward.normalized);
                    float t = 1f - Mathf.Exp(-fsm.AttackStateTurnSpeed * deltaTime);
                    fsm.transform.rotation = Quaternion.Slerp(fsm.transform.rotation, desiredRot, t);
                }
            }
        }

        public void OnExit(PlayerStateMachine fsm) { }
    }

    private sealed class SkillState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Skill;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null) fsm.Movement.CanMove = false;
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime) { }
        public void OnExit(PlayerStateMachine fsm) { }
    }

    private sealed class DashState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Dash;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null) fsm.Movement.CanMove = false;
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime) { }

        public void OnExit(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null)
            {
                fsm.Movement.CancelDodge();
                if (!fsm.IsDead) fsm.Movement.CanMove = true;
            }
        }
    }

    private sealed class HitOrDeadState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.HitOrDead;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null) fsm.Movement.CanMove = false;
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime)
        {
            fsm.TickHitStaggerTimer(deltaTime);
        }

        public void OnExit(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null && !fsm.IsDead) fsm.Movement.CanMove = true;
        }
    }

    private sealed class GuardState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Guard;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null)
            {
                fsm.Movement.CanMove = true;
            }
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime) { }

        public void OnExit(PlayerStateMachine fsm)
        {
            if (fsm.Defense != null)
            {
                fsm.Defense.StopGuarding(returnToLocomotion: false);
            }
            if (fsm.Movement != null)
            {
                fsm.Movement.MoveSpeedMultiplier = 1.0f;
            }
        }
    }

    private sealed class CounterState : IPlayerState
    {
        public PlayerStateType StateType => PlayerStateType.Counter;

        public void OnEnter(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null)
            {
                fsm.Movement.CanMove = false;
                fsm.Movement.MoveSpeedMultiplier = 1.0f;
            }
        }

        public void OnTick(PlayerStateMachine fsm, float deltaTime) { }

        public void OnExit(PlayerStateMachine fsm)
        {
            if (fsm.Movement != null && !fsm.IsDead) fsm.Movement.CanMove = true;
        }
    }
}
