using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// CombatSystem: HoYoverse / ZZZ-Style Active Defense, Retaliation & Anti-Gank Controller (Zero-GC).
/// - Standard Guard (Hold RMB / LB): Frontal DR + Stamina block + Guard Break protection.
/// - Perfect Parry / Deflect (Tap Guard within 0.22s): 0 damage, Stamina refund, Hit-Stop,
///   attacker Stagger burst/interrupt, Counter-Riposte window, and auto-360 Shockwave when surrounded.
/// - Perfect Dodge / Vital View: Intercepts hits during Dodge I-Frames -> slow-mo, stamina refund, Counter-Slash window.
/// - Manual 360 Anti-Gank Shockwave Break (Guard + Attack or [R] / RB): Pushes surrounding Shibahu waves safely on NavMesh.
/// </summary>
public class PlayerDefenseController : MonoBehaviour
{
    [Header("1. Defense & Anti-Gank Profile")]
    [Tooltip("ScriptableObject controlling Guard, Perfect Parry, Perfect Dodge, Counter-Attack, and 360 Shockwave.")]
    [SerializeField] private DefenseProfile_SO defenseProfile;

    [Tooltip("LayerMask used when scanning enemies for Counter-Attack cleave and 360 Shockwave Break.")]
    [SerializeField] private LayerMask enemyLayers;

    private PlayerInputReader inputReader;
    private PlayerMovement playerMovement;
    private PlayerStamina playerStamina;
    private PlayerHealth playerHealth;
    private PlayerCombat playerCombat;
    private PlayerStateMachine stateMachine;
    private PlayerLockOn playerLockOn;
    private MeleeComboExecutor meleeExecutor;
    private CinemachineImpulseSource impulseSource;
    private Animator animator;

    // Runtime Timers (Zero-GC)
    private bool isGuarding;
    private float guardStartUnscaledTime = -10f;
    private float nextParryEligibleTime = -10f;
    private float nextPerfectDodgeTime = -10f;
    private float bonusParryWindow = 0f;

    private bool isCounterWindowActive;
    private float counterWindowRemaining;
    private Transform lastCounterAttacker;
    private bool isExecutingCounter;
    private float counterLockoutTimer;

    private float nextManualShockwaveTime = -10f;
    private float shockwaveInvincibleTimer;

    // Pre-allocated NonAlloc buffers
    private readonly Collider[] scanBuffer = new Collider[32];
    private readonly HashSet<IDamageable> hitTargets = new HashSet<IDamageable>();

    public DefenseProfile_SO Profile => defenseProfile;
    public bool IsGuarding => isGuarding;
    public bool IsCounterWindowActive => isCounterWindowActive && counterWindowRemaining > 0f;
    public bool IsExecutingCounter => isExecutingCounter;
    public bool IsDefenseInvulnerable => isExecutingCounter || shockwaveInvincibleTimer > 0f;
    public float ShockwaveCooldownRemaining => Mathf.Max(0f, nextManualShockwaveTime - Time.time);

    public event Action<DamageOutcome, Vector3> OnDefenseTriggered;
    public event Action<bool> OnCounterWindowChanged;

    private void Awake()
    {
        inputReader = GetComponent<PlayerInputReader>();
        playerMovement = GetComponent<PlayerMovement>();
        playerStamina = GetComponent<PlayerStamina>();
        playerHealth = GetComponent<PlayerHealth>();
        playerCombat = GetComponent<PlayerCombat>();
        stateMachine = GetComponent<PlayerStateMachine>();
        playerLockOn = GetComponent<PlayerLockOn>();
        meleeExecutor = GetComponent<MeleeComboExecutor>();
        impulseSource = GetComponent<CinemachineImpulseSource>();
        animator = GetComponentInChildren<Animator>(true);

        if (enemyLayers.value == 0)
        {
            int enemyLayer = LayerMask.NameToLayer("Enemy");
            enemyLayers = (enemyLayer != -1) ? (1 << enemyLayer) : ~LayerMask.GetMask("Player", "Ignore Raycast", "UI");
        }
    }

    public void ApplyDefenseProfile(DefenseProfile_SO profile, Animator activeAnim = null)
    {
        if (profile != null) defenseProfile = profile;
        if (activeAnim != null) animator = activeAnim;
    }

    private float bonusParryStaggerBurst;
    private bool shockwaveTriggeredThisParry;

    public void SetBonusParryWindow(float extraSeconds)
    {
        bonusParryWindow = Mathf.Clamp(extraSeconds, 0f, 0.25f);
    }

    public void SetBonusParryStaggerBurst(float extraStagger)
    {
        bonusParryStaggerBurst = Mathf.Max(0f, extraStagger);
    }

    public void ResetParryTapCooldown()
    {
        nextParryEligibleTime = -10f;
    }

    private void OnEnable()
    {
        if (inputReader == null) inputReader = GetComponent<PlayerInputReader>();
        if (inputReader != null)
        {
            inputReader.OnGuardPressed += HandleGuardPressed;
            inputReader.OnGuardReleased += HandleGuardReleased;
            inputReader.OnShockwavePressed += HandleShockwavePressed;
        }
    }

    private void OnDisable()
    {
        if (inputReader != null)
        {
            inputReader.OnGuardPressed -= HandleGuardPressed;
            inputReader.OnGuardReleased -= HandleGuardReleased;
            inputReader.OnShockwavePressed -= HandleShockwavePressed;
        }
        StopGuarding();
        ClearCounterWindow();
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;

        float dt = Time.deltaTime;
        if (shockwaveInvincibleTimer > 0f)
        {
            shockwaveInvincibleTimer -= dt;
        }

        if (isCounterWindowActive)
        {
            counterWindowRemaining -= Time.unscaledDeltaTime;
            if (counterWindowRemaining <= 0f)
            {
                ClearCounterWindow();
            }
        }

        if (isExecutingCounter)
        {
            counterLockoutTimer -= dt;
            if (counterLockoutTimer <= 0f)
            {
                isExecutingCounter = false;
                stateMachine?.ReturnToLocomotionIfState(PlayerStateType.Counter);
            }
        }

        // Guard hold maintenance & buffered guard entry
        if (inputReader != null)
        {
            if (inputReader.HasBufferedGuard && !isGuarding)
            {
                if (TryBeginGuard())
                {
                    inputReader.ConsumeBufferedGuard();
                }
            }
            else if (isGuarding && (!inputReader.IsGuardHeld || !CursorFocusService.IsGameplayInputAllowed || (playerHealth != null && playerHealth.IsDead)))
            {
                StopGuarding();
            }

            if (inputReader.HasBufferedShockwave)
            {
                if (TryTriggerManualShockwave())
                {
                    inputReader.ConsumeBufferedShockwave();
                }
            }
        }
    }

    // =========================================================================
    // 1. GUARD & PARRY INPUT
    // =========================================================================

    private void HandleGuardPressed()
    {
        TryBeginGuard();
    }

    private void HandleGuardReleased()
    {
        StopGuarding();
    }

    private void HandleShockwavePressed()
    {
        TryTriggerManualShockwave();
    }

    public bool TryBeginGuard()
    {
        if (defenseProfile != null && !defenseProfile.enableGuardAndParry) return false;
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (playerCombat != null && playerCombat.IsUsingSkill) return false;
        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Guard)) return false;

        isGuarding = true;
        guardStartUnscaledTime = Time.unscaledTime;

        if (playerMovement != null)
        {
            float moveMult = defenseProfile != null ? defenseProfile.guardMoveSpeedMultiplier : 0.42f;
            playerMovement.MoveSpeedMultiplier = moveMult;
        }

        if (animator != null)
        {
            PlayerAnimID.SafeSetBool(animator, PlayerAnimID.IsGuarding, true);
        }

        return true;
    }

    public void StopGuarding(bool returnToLocomotion = true)
    {
        if (!isGuarding) return;
        isGuarding = false;

        if (playerMovement != null)
        {
            playerMovement.MoveSpeedMultiplier = 1.0f;
        }

        if (animator != null)
        {
            PlayerAnimID.SafeSetBool(animator, PlayerAnimID.IsGuarding, false);
        }

        if (returnToLocomotion)
        {
            stateMachine?.ReturnToLocomotionIfState(PlayerStateType.Guard);
        }
    }

    // =========================================================================
    // 2. INCOMING DAMAGE INTERCEPTOR (PERFECT DODGE -> PERFECT PARRY -> GUARD)
    // =========================================================================

    /// <summary>
    /// Called by PlayerHealth.ReceiveDamage() BEFORE applying HP damage.
    /// Returns true if the attack was completely negated (Perfect Dodge / Perfect Parry / Counter Invuln),
    /// or false with modifiedDamage if Guard reduced it (or unblocked hit).
    /// </summary>
    public bool EvaluateIncomingAttack(in DamageInfo info, out DamageResult result, out float remainingDamage, out bool suppressHitStagger)
    {
        result = DamageResult.Ignored;
        remainingDamage = info.damage;
        suppressHitStagger = false;

        // 0. Invulnerability during Counter-Riposte / Shockwave Break
        if (IsDefenseInvulnerable && (info.flags & DefenseFlags.IgnoreIFrames) == 0)
        {
            result = new DamageResult { outcome = DamageOutcome.Invulnerable, finalHealthDamage = 0f };
            remainingDamage = 0f;
            return true;
        }

        // 1. PERFECT DODGE / VITAL VIEW CHECK (HoYoverse / ZZZ Style!)
        if (playerMovement != null && playerMovement.IsDodging && (info.flags & DefenseFlags.IgnoreIFrames) == 0)
        {
            float dodgeWin = defenseProfile != null ? defenseProfile.perfectDodgeWindow : 0.20f;
            float dodgeCd = defenseProfile != null ? defenseProfile.perfectDodgeCooldown : 0.75f;

            if (playerMovement.DodgeElapsed <= dodgeWin && Time.unscaledTime >= nextPerfectDodgeTime)
            {
                nextPerfectDodgeTime = Time.unscaledTime + dodgeCd;
                TriggerPerfectDodge(in info);
                result = new DamageResult { outcome = DamageOutcome.PerfectDodged, finalHealthDamage = 0f };
                remainingDamage = 0f;
                return true;
            }

            if (playerMovement.IsInvincible)
            {
                result = new DamageResult { outcome = DamageOutcome.Invulnerable, finalHealthDamage = 0f };
                remainingDamage = 0f;
                return true;
            }
        }

        // 2. ACTIVE GUARD / PERFECT PARRY CHECK
        if (isGuarding && !info.IsUnblockable && IsAttackWithinFrontalGuardArc(info.attackOrigin))
        {
            float parryWindow = (defenseProfile != null ? defenseProfile.perfectParryWindow : 0.22f) + bonusParryWindow;
            float timeSinceGuardPress = Time.unscaledTime - guardStartUnscaledTime;

            // 2A. PERFECT PARRY / DEFLECT!
            if (info.IsParryable && timeSinceGuardPress <= parryWindow && Time.unscaledTime >= nextParryEligibleTime)
            {
                float tapCd = defenseProfile != null ? defenseProfile.parryTapCooldown : 0.30f;
                nextParryEligibleTime = Time.unscaledTime + tapCd;

                TriggerPerfectParry(in info);
                result = new DamageResult { outcome = DamageOutcome.PerfectParried, finalHealthDamage = 0f };
                remainingDamage = 0f;
                return true;
            }

            // 2B. STANDARD GUARD BLOCK
            if (info.IsBlockable)
            {
                float dr = defenseProfile != null ? defenseProfile.guardDamageReduction : 0.75f;
                float stamBase = defenseProfile != null ? defenseProfile.guardStaminaCostBase : 16f;
                float stamPerDmg = defenseProfile != null ? defenseProfile.guardStaminaCostPerDamage : 0.35f;
                float stamCost = stamBase + (info.damage * stamPerDmg);

                bool staminaHeld = playerStamina == null || playerStamina.TryConsumeStamina(stamCost);
                if (staminaHeld)
                {
                    remainingDamage = Mathf.Max(0f, info.damage * (1f - dr));
                    suppressHitStagger = true;

                    Color blockCol = new Color(0.45f, 0.85f, 1.0f, 1f);
                    UniversalVFXManager.SpawnAtPoint(VFXEventType.MeleeHit, info.hitPoint, transform.rotation, null, blockCol, 1.15f);
                    AudioManager.PlaySFX(AudioKeys.Combat_GuardBlock, transform.position, 0.9f);
                    if (impulseSource != null) impulseSource.GenerateImpulse(0.18f);

                    result = new DamageResult { outcome = DamageOutcome.Blocked, finalHealthDamage = remainingDamage };
                    OnDefenseTriggered?.Invoke(DamageOutcome.Blocked, info.hitPoint);
                    return false;
                }
                else
                {
                    // Guard Break at 0 Stamina!
                    StopGuarding();
                    float breakDur = defenseProfile != null ? defenseProfile.guardBreakStaggerDuration : 0.55f;
                    stateMachine?.TriggerHitStagger(breakDur);
                    remainingDamage = info.damage * 0.85f;
                    suppressHitStagger = true; // Guard break already applied custom stagger duration
                    if (BattleHUD.Instance != null)
                    {
                        BattleHUD.Instance.SpawnFloatingFeedback("!", "GUARD BREAK", 0, new Color(1f, 0.3f, 0.25f), transform.position + Vector3.up * 2.1f, "");
                    }
                    return false;
                }
            }
        }

        return false;
    }

    private bool IsAttackWithinFrontalGuardArc(Vector3 attackOrigin)
    {
        Vector3 toAttacker = attackOrigin - transform.position;
        toAttacker.y = 0f;
        if (toAttacker.sqrMagnitude < 0.04f) return true;

        float halfAngle = defenseProfile != null ? defenseProfile.guardFrontalHalfAngle : 105f;
        return Vector3.Angle(transform.forward, toAttacker.normalized) <= halfAngle;
    }

    private void TriggerPerfectParry(in DamageInfo info)
    {
        float refund = defenseProfile != null ? defenseProfile.perfectParryStaminaRefund : 18f;
        float hsDur = defenseProfile != null ? defenseProfile.perfectParryHitStopDuration : 0.075f;
        float hsScale = defenseProfile != null ? defenseProfile.perfectParryHitStopScale : 0.06f;
        float staggerBurst = defenseProfile != null ? defenseProfile.parryAttackerStaggerBurst : 35f;
        float recoil = defenseProfile != null ? defenseProfile.parryAttackerRecoilDistance : 1.25f;

        if (playerStamina != null && refund > 0f)
            playerStamina.AddStamina(refund);

        HitStopManager.Trigger(hsDur, hsScale);
        if (impulseSource != null) impulseSource.GenerateImpulse(0.45f);

        Color goldCol = new Color(1.0f, 0.85f, 0.22f, 1f);
        UniversalVFXManager.SpawnAtPoint(VFXEventType.MeleeHit, info.hitPoint, transform.rotation, null, goldCol, 1.65f);
        AudioManager.PlaySFX(AudioKeys.Combat_Parry, transform.position, 1.0f);

        if (animator != null)
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Parry);

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback("*", "PERFECT PARRY!", 0, goldCol, transform.position + Vector3.up * 2.1f, "");
        }

        // Interrupt / Stagger the parried attacker (single unified call including any archetype bonus burst)
        if (info.attacker != null && info.attacker.TryGetComponent<IParryableAttacker>(out var parryable))
        {
            parryable.OnAttackParried(transform, staggerBurst + bonusParryStaggerBurst, recoil);
        }

        OpenCounterWindow(info.attacker != null ? info.attacker.transform : null);

        // Notify archetype module (e.g., Parry Specialist resets parry CD, Heavy Bruiser fires shockwave)
        shockwaveTriggeredThisParry = false;
        meleeExecutor?.NotifyPerfectParry(in info);

        // Anti-Gank Auto-Shockwave when surrounded by mobs (skip if archetype module already fired one this parry)
        int nearbyCount = CountNearbyEnemies(defenseProfile != null ? defenseProfile.shockwaveRadius : 4.2f);
        int threshold = defenseProfile != null ? defenseProfile.surroundedEnemyThreshold : 2;
        if (nearbyCount >= threshold)
        {
            meleeExecutor?.NotifySurrounded(nearbyCount);
            if (!shockwaveTriggeredThisParry)
            {
                ExecuteShockwaveBurst(transform.position, dealDamage: false);
            }
        }

        OnDefenseTriggered?.Invoke(DamageOutcome.PerfectParried, info.hitPoint);
    }

    private void TriggerPerfectDodge(in DamageInfo info)
    {
        float refund = defenseProfile != null ? defenseProfile.perfectDodgeStaminaRefund : 22f;
        float slowDur = defenseProfile != null ? defenseProfile.perfectDodgeSlowMoDuration : 0.14f;
        float slowScale = defenseProfile != null ? defenseProfile.perfectDodgeSlowMoScale : 0.25f;

        if (playerStamina != null && refund > 0f)
            playerStamina.AddStamina(refund);

        HitStopManager.Trigger(slowDur, slowScale);
        if (impulseSource != null) impulseSource.GenerateImpulse(0.22f);

        Color cyanCol = new Color(0.35f, 0.92f, 1.0f, 1f);
        UniversalVFXManager.SpawnAtPoint(VFXEventType.StatusBurst, transform.position + Vector3.up * 1.0f, transform.rotation, null, cyanCol, 1.35f);
        AudioManager.PlaySFX(AudioKeys.Combat_PerfectDodge, transform.position, 0.95f);

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback(">>", "PERFECT DODGE!", 0, cyanCol, transform.position + Vector3.up * 2.1f, "");
        }

        OpenCounterWindow(info.attacker != null ? info.attacker.transform : null);
        meleeExecutor?.NotifyPerfectDodge(in info);
        OnDefenseTriggered?.Invoke(DamageOutcome.PerfectDodged, info.hitPoint);
    }

    // =========================================================================
    // 3. COUNTER-ATTACK / RIPOSTE EXECUTION
    // =========================================================================

    private void OpenCounterWindow(Transform attacker)
    {
        float win = defenseProfile != null ? defenseProfile.counterAttackWindow : 0.75f;
        isCounterWindowActive = true;
        counterWindowRemaining = win;
        lastCounterAttacker = attacker;
        OnCounterWindowChanged?.Invoke(true);
    }

    private void ClearCounterWindow()
    {
        if (!isCounterWindowActive) return;
        isCounterWindowActive = false;
        counterWindowRemaining = 0f;
        lastCounterAttacker = null;
        OnCounterWindowChanged?.Invoke(false);
    }

    /// <summary>
    /// Invoked by PlayerCombat when the player presses Basic Attack during an active Counter Window.
    /// Executes an invincible gap-closing cleave that punishes Boss posture and scatters nearby mobs.
    /// </summary>
    public bool TryExecuteCounterAttack(float effectiveBaseAtk, Color themeColor)
    {
        if (!IsCounterWindowActive) return false;
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Counter)) return false;

        Transform target = lastCounterAttacker;
        if (target == null && playerLockOn != null) target = playerLockOn.CurrentTarget;

        ClearCounterWindow();
        StopGuarding();

        isExecutingCounter = true;
        counterLockoutTimer = 0.34f;

        float gapDist = defenseProfile != null ? defenseProfile.counterGapCloseDistance : 2.4f;
        if (target != null && playerMovement != null)
        {
            Vector3 toTarget = target.position - transform.position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            if (dist > 0.1f)
            {
                Vector3 dir = toTarget / dist;
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                float moveDist = Mathf.Clamp(dist - 1.35f, 0f, gapDist);
                if (moveDist > 0.1f)
                {
                    playerMovement.StartCombatDisplacement(dir, moveDist, 0.10f);
                }
            }
        }

        if (animator != null)
        {
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Counter);
            // Also trigger Attack if Animator does not yet define a dedicated Counter state
            if (!PlayerAnimID.HasParameter(animator, PlayerAnimID.Counter))
            {
                PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ComboStep, 3);
                PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Attack);
            }
        }

        float dmgMult = defenseProfile != null ? defenseProfile.counterDamageMultiplier : 1.85f;
        float stagMult = defenseProfile != null ? defenseProfile.counterStaggerMultiplier : 2.0f;
        float radius = defenseProfile != null ? defenseProfile.counterHitRadius : 2.8f;

        Vector3 center = transform.position + transform.forward * 1.1f + Vector3.up * 1.0f;
        UniversalVFXManager.SpawnAtPoint(VFXEventType.SkillAoE, center, transform.rotation, null, themeColor, 1.25f);
        AudioManager.PlaySFX(AudioKeys.Combat_CounterSlash, transform.position, 1.0f);

        int count = Physics.OverlapSphereNonAlloc(center, radius, scanBuffer, enemyLayers);
        hitTargets.Clear();
        bool landedAny = false;

        for (int i = 0; i < count; i++)
        {
            Collider col = scanBuffer[i];
            if (col == null || col.transform.root == transform.root) continue;

            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = col.GetComponent<IDamageable>();
            if (dmg == null || dmg.IsDead || !hitTargets.Add(dmg)) continue;

            Vector3 hitPt = VFXAnchorRig.ResolvePosition(col.transform.root, VFXSpawnAnchor.CenterBody);
            DamageInfo counterInfo = DamageInfo.CreateBasic(
                effectiveBaseAtk * dmgMult,
                hitPt,
                gameObject,
                stagMult,
                AttackKind.CounterRiposte,
                DefenseFlags.None);
            counterInfo.knockbackForce = 1.6f;

            meleeExecutor?.ModifyOutgoingDamage(ref counterInfo);
            DamageResult res = dmg.ReceiveDamage(in counterInfo);
            meleeExecutor?.NotifyHitConfirmed(in counterInfo, in res);

            UniversalVFXManager.SpawnAtPoint(VFXEventType.MeleeHit, hitPt, transform.rotation, null, themeColor, 1.5f);
            landedAny = true;
        }

        if (landedAny)
        {
            HitStopManager.Trigger(0.065f, 0.08f);
            if (impulseSource != null) impulseSource.GenerateImpulse(0.55f);
        }

        return true;
    }

    // =========================================================================
    // 4. 360-DEGREE ANTI-GANK SHOCKWAVE PULSE
    // =========================================================================

    public bool TryTriggerManualShockwave()
    {
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (Time.time < nextManualShockwaveTime) return false;
        if (playerCombat != null && playerCombat.IsUsingSkill) return false;

        float stamCost = defenseProfile != null ? defenseProfile.manualShockwaveStaminaCost : 28f;
        if (playerStamina != null && !playerStamina.HasEnoughStamina(stamCost)) return false;

        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Counter)) return false;
        if (playerStamina != null) playerStamina.TryConsumeStamina(stamCost);

        StopGuarding();
        float cd = defenseProfile != null ? defenseProfile.manualShockwaveCooldown : 6.5f;
        nextManualShockwaveTime = Time.time + cd;
        isExecutingCounter = true;
        counterLockoutTimer = 0.28f;
        shockwaveInvincibleTimer = 0.35f;

        if (animator != null)
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Shockwave);

        ExecuteShockwaveBurst(transform.position, dealDamage: true);
        return true;
    }

    /// <summary>
    /// Free defensive shockwave triggered by Perfect Parry when surrounded or by Heavy Bruiser module.
    /// </summary>
    public void TriggerFreeShockwavePulse(Vector3 epicentre)
    {
        shockwaveTriggeredThisParry = true;
        shockwaveInvincibleTimer = Mathf.Max(shockwaveInvincibleTimer, 0.28f);
        ExecuteShockwaveBurst(epicentre, dealDamage: false);
    }

    private void ExecuteShockwaveBurst(Vector3 epicentre, bool dealDamage)
    {
        float radius = defenseProfile != null ? defenseProfile.shockwaveRadius : 4.2f;
        float pushDist = defenseProfile != null ? defenseProfile.shockwaveKnockbackDistance : 2.8f;
        float interruptDur = defenseProfile != null ? defenseProfile.shockwaveMobInterruptDuration : 1.1f;
        float bossStagger = defenseProfile != null ? defenseProfile.shockwaveBossStaggerDamage : 25f;
        float dmgMult = defenseProfile != null ? defenseProfile.shockwaveDamageMultiplier : 0.85f;
        float baseAtk = playerCombat != null ? playerCombat.EffectiveBaseAttack : 24f;

        Color waveCol = new Color(1.0f, 0.78f, 0.28f, 1f);
        UniversalVFXManager.SpawnAtPoint(VFXEventType.GroundShockwave, transform.position + Vector3.up * 0.1f, Quaternion.identity, null, waveCol, 1.45f);
        AudioManager.PlaySFX(AudioKeys.Combat_ShockwaveBreak, transform.position, 1.0f);
        if (impulseSource != null) impulseSource.GenerateImpulse(0.45f);

        int count = Physics.OverlapSphereNonAlloc(epicentre, radius, scanBuffer, enemyLayers);
        hitTargets.Clear();

        for (int i = 0; i < count; i++)
        {
            Collider col = scanBuffer[i];
            if (col == null || col.transform.root == transform.root) continue;

            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = col.GetComponent<IDamageable>();
            if (dmg == null || dmg.IsDead || !hitTargets.Add(dmg)) continue;

            MonoBehaviour mb = dmg as MonoBehaviour;
            if (mb != null && mb.TryGetComponent<IShockwavePushable>(out var pushable))
            {
                pushable.OnShockwaveHit(epicentre, pushDist, interruptDur, bossStagger);
            }

            if (dealDamage)
            {
                Vector3 hitPt = VFXAnchorRig.ResolvePosition(col.transform.root, VFXSpawnAnchor.CenterBody);
                DamageInfo waveInfo = DamageInfo.CreateBasic(
                    baseAtk * dmgMult,
                    hitPt,
                    gameObject,
                    1.35f,
                    AttackKind.ShockwaveBreak,
                    DefenseFlags.None);
                dmg.ReceiveDamage(in waveInfo);
            }
        }
    }

    public int CountNearbyEnemies(float radius)
    {
        int count = Physics.OverlapSphereNonAlloc(transform.position, radius, scanBuffer, enemyLayers);
        hitTargets.Clear();
        int uniqueCount = 0;

        for (int i = 0; i < count; i++)
        {
            Collider col = scanBuffer[i];
            if (col == null || col.transform.root == transform.root) continue;
            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = col.GetComponent<IDamageable>();
            if (dmg != null && !dmg.IsDead && hitTargets.Add(dmg))
            {
                uniqueCount++;
            }
        }

        return uniqueCount;
    }
}
