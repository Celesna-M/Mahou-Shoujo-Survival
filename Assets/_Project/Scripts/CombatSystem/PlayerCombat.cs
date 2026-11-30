using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// CombatSystem: Modular Player Combat Orchestrator (Zero-GC Hot Path Edition).
/// - Unified Cross-Input via PlayerInputReader + 0.18s Input Buffer (zero raw Keyboard/Mouse/Gamepad polling).
/// - Delegates Universal Melee combos, smooth gap-close lunges, and Strategy Modules to MeleeComboExecutor.
/// - Routes Counter-Window attacks to PlayerDefenseController.TryExecuteCounterAttack().
/// - Uses zero-GC DamageInfo structs (eliminates EnemyController downcasting) and zero-GC skill timers (no coroutines).
/// </summary>
public class PlayerCombat : MonoBehaviour
{
    [Header("Base")]
    [SerializeField] private bool forceRangedCasterMode = false;
    [Tooltip("Base ATK before Hub Raw Power upgrades (auto-populated from CharacterData_SO).")]
    [SerializeField] private float damage = 24f;
    [Tooltip("Melee 3rd-hit finisher damage multiplier (auto-populated from CharacterData_SO).")]
    [SerializeField] private float heavyFinisherDamageMultiplier = 1.4f;
    [SerializeField] private float attackCooldown = 0.25f;
    [SerializeField] private float combatExitDelay = 4.0f;
    [SerializeField] private LayerMask enemyLayers;

    [Header("Melee")]
    [SerializeField] private Collider[] hitboxes;
    [SerializeField] private Transform attackPoint;
    [SerializeField] private float attackRadius = 0.9f;
    [SerializeField] private float meleeStrikerAnimSpeed = 1.22f;
    [SerializeField] private float meleeStrikerLungeDistance = 0.55f;
    [SerializeField] private float heavyBreakerAnimSpeed = 0.92f;
    [SerializeField] private float heavyBreakerRadiusMultiplier = 1.65f;
    [Tooltip("Stagger damage multiplier for HeavyBreaker / character stagger bonus (auto-populated from CharacterData_SO).")]
    [SerializeField] private float heavyBreakerStaggerMultiplier = 1.6f;

    [Header("Ranged")]
    [SerializeField] private Transform rangedFirePoint;
    [SerializeField] private MagicProjectile magicProjectilePrefab;
    [SerializeField] private float rangedCasterAnimSpeed = 1.12f;
    [SerializeField] private float rangedProjectileSpeed = 30f;
    [Tooltip("Number of projectiles fired on Ranged 3rd-hit finisher.")]
    [SerializeField] private int rangedFinisherProjectileCount = 3;
    [Tooltip("TOTAL damage multiplier of Ranged 3rd-hit finisher (split evenly across finisher projectiles).")]
    [SerializeField] private float rangedFinisherTotalDamageMultiplier = 1.65f;
    [SerializeField] private float rangedSpreadAngle = 16f;
    [SerializeField] private float rangedShotCooldown = 0.16f;
    [SerializeField] private bool useWhiteBlueLightningVFX = false;
    [SerializeField] private GameObject rangedMuzzleCastVFXPrefab;
    [SerializeField] private GameObject rangedImpactVFXPrefab;
    [SerializeField] private GameObject rangedSplashVFXPrefab;

    [Header("Skill")]
    [SerializeField] private bool enableActiveSkill = true;
    [Tooltip("Active Skill cooldown in seconds (auto-populated from CharacterData_SO).")]
    [SerializeField] private float activeSkillBaseCooldown = 5.5f;
    [Tooltip("TOTAL Active Skill burst damage multiplier (e.g. 2.2x Melee AoE / 2.4x Ranged Multi-Tick Beam).")]
    [SerializeField] private float activeSkillDamageMultiplier = 2.4f;
    [Tooltip("Fallback delay before skill impact fires if no Animation Event 'skill'/'OnSkillImpact' triggers earlier.")]
    [SerializeField] private float activeSkillImpactDelay = 0.18f;
    [Tooltip("Active Skill animation lockout duration in seconds.")]
    [SerializeField] private float activeSkillDuration = 0.9f;
    [SerializeField] private float meleeSkillAoERadius = 4.6f;
    [Tooltip("Stagger multiplier for Melee Active Skill AoE.")]
    [SerializeField] private float meleeSkillStaggerMultiplier = 1.8f;
    [SerializeField] private float rangedSkillBeamDuration = 1.0f;
    [SerializeField] private float rangedSkillBeamTickInterval = 0.2f;
    [SerializeField] private float rangedSkillBeamRange = 18f;
    [SerializeField] private float rangedSkillBeamWidth = 0.85f;
    [SerializeField] private GameObject activeSkillVFXPrefab;

    [Header("Patterns")]
    [SerializeField] private CombatSkillPattern_SO[] comboPatterns;
    [SerializeField] private CombatSkillPattern_SO activeSkillPattern;

    [Header("Game Feel")]
    [SerializeField] private float hitStopDuration = 0.045f;
    [SerializeField] private float hitStopTimeScale = 0.1f;
    [SerializeField] private CinemachineImpulseSource impulseSource;
    [SerializeField] private float heavyComboShakeForce = 0.45f;
    [SerializeField] private float normalHitShakeForce = 0.08f;
    [SerializeField] private AudioSource combatAudioSource;
    [SerializeField] private AudioClip swingSfx;
    [SerializeField] private AudioClip hitEnemySfx;
    [SerializeField] private AudioClip heavyFinisherSfx;

    // Cached Runtime Components (Zero GetComponent in Hot Paths)
    private PlayerInputReader inputReader;
    private PlayerMovement playerMovement;
    private PlayerStamina playerStamina;
    private PlayerHealth playerHealth;
    private PlayerStateMachine stateMachine;
    private PlayerLockOn cachedLockOn;
    private AnimVFXController animVfxController;
    private MeleeComboExecutor meleeExecutor;
    private PlayerDefenseController defenseController;
    private CharacterController controller;
    private Animator animator;
    private PlayerCombatContext combatContext;

    // Runtime State (Zero-GC Timers)
    private float lastAttackTime = -999f;
    private float lastRangedShotTime = -999f;
    private float nextSkillReadyTime = 0f;
    private float attackSafetyTimer = 0f;

    private bool isAttacking = false;
    private bool isUsingSkill = false;
    private bool hasTriggeredSkillImpact = false;
    private float skillImpactFallbackTimer = 0f;
    private float skillLockoutRemainingTimer = 0f;
    private bool inCombat = false;
    private float combatTimer = 0f;
    private bool isMeleeHitboxActive = false;
    private int currentHitIndex = 0;
    private int comboStepCounter = 0;

    private readonly HashSet<IDamageable> damagedTargets = new HashSet<IDamageable>();
    private readonly Collider[] hitBuffer = new Collider[32];
    private CombatSkillPattern_SO runtimeRangedBeamPattern;

    public bool InCombat => inCombat;
    public bool IsAttacking => isAttacking;
    public bool IsUsingSkill => isUsingSkill;
    public float EffectiveBaseAttack => GetEffectiveBaseAttack();
    public float ActiveSkillCooldownRemaining => Mathf.Max(0f, nextSkillReadyTime - Time.time);
    public bool IsSkillReady => enableActiveSkill && Time.time >= nextSkillReadyTime && !isUsingSkill;
    public void ResetSkillCooldown() => nextSkillReadyTime = 0f;

    public float ActiveSkillEffectiveCooldown
    {
        get
        {
            float reduction = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.BonusSkillCooldownReduction : 0f;
            return Mathf.Max(1.0f, activeSkillBaseCooldown - reduction);
        }
    }

    public CharacterCombatArchetype GetActiveArchetype()
    {
        if (forceRangedCasterMode) return CharacterCombatArchetype.RangedCaster;
        if (GameProgressionManager.Instance == null) return CharacterCombatArchetype.MeleeStriker;
        return GameProgressionManager.Instance.SelectedCharacterArchetype;
    }

    public bool IsRangedArchetype => GetActiveArchetype() == CharacterCombatArchetype.RangedCaster;

    public void ConfigureVisualReferences(Animator activeAnim, Transform firePointOverride = null, float overrideBaseDamage = -1f)
    {
        if (activeAnim != null) animator = activeAnim;
        if (firePointOverride != null) rangedFirePoint = firePointOverride;
        if (overrideBaseDamage > 0f) damage = overrideBaseDamage;
        SyncBaseAnimatorArchetype();
    }

    public void ApplyCharacterData(CharacterData_SO data)
    {
        if (data == null) return;

        damage = Mathf.Max(1f, data.baseATK);
        attackCooldown = Mathf.Max(0.05f, data.attackCooldown);
        heavyFinisherDamageMultiplier = Mathf.Max(0.5f, data.heavyFinisherDamageMultiplier);
        rangedFinisherProjectileCount = Mathf.Max(1, data.rangedFinisherProjectileCount);
        rangedFinisherTotalDamageMultiplier = Mathf.Max(0.5f, data.rangedFinisherTotalDamageMultiplier);
        heavyBreakerStaggerMultiplier = Mathf.Max(0.5f, data.staggerBonusMultiplier);

        activeSkillBaseCooldown = Mathf.Max(0.5f, data.skillCooldown);
        activeSkillDamageMultiplier = Mathf.Max(0.5f, data.skillDamageMultiplier);
        activeSkillDuration = Mathf.Max(0.2f, data.skillDuration);
        meleeSkillAoERadius = Mathf.Max(0.5f, data.meleeSkillAoERadius);
        rangedSkillBeamDuration = Mathf.Max(0.2f, data.rangedBeamDuration);
        rangedSkillBeamTickInterval = Mathf.Max(0.05f, data.rangedBeamTickInterval);
        rangedSkillBeamRange = Mathf.Max(2f, data.rangedBeamRange);
        rangedSkillBeamWidth = Mathf.Max(0.2f, data.rangedBeamWidth);

        useWhiteBlueLightningVFX = data.useWhiteBlueLightningVFX;
        if (data.comboSkillPatterns != null && data.comboSkillPatterns.Length > 0)
            comboPatterns = data.comboSkillPatterns;
        if (data.activeSkillPattern != null)
            activeSkillPattern = data.activeSkillPattern;

        if (data.customMuzzleVFXPrefab != null) rangedMuzzleCastVFXPrefab = data.customMuzzleVFXPrefab;
        if (data.customImpactVFXPrefab != null) rangedImpactVFXPrefab = data.customImpactVFXPrefab;
        if (data.customActiveSkillVFXPrefab != null) activeSkillVFXPrefab = data.customActiveSkillVFXPrefab;

        EnsureModularComponents();
        meleeExecutor?.ApplyCharacterProfiles(data.meleeProfile, data.meleeArchetypeModule, data.themeColor);
        defenseController?.ApplyDefenseProfile(data.defenseProfile, animator);

        SyncBaseAnimatorArchetype();
    }

    private void Awake()
    {
        inputReader = GetOrAddComponent<PlayerInputReader>();
        playerMovement = GetComponent<PlayerMovement>();
        if (playerMovement == null) playerMovement = GetComponentInParent<PlayerMovement>();
        playerStamina = GetComponent<PlayerStamina>();
        playerHealth = GetComponent<PlayerHealth>();
        if (playerHealth == null) playerHealth = GetComponentInParent<PlayerHealth>();
        stateMachine = GetOrAddComponent<PlayerStateMachine>();
        cachedLockOn = GetComponent<PlayerLockOn>();
        if (cachedLockOn == null) cachedLockOn = GetComponentInParent<PlayerLockOn>();
        animVfxController = GetOrAddComponent<AnimVFXController>();
        controller = GetComponent<CharacterController>();
        if (controller == null) controller = GetComponentInParent<CharacterController>();

        if (combatAudioSource == null) combatAudioSource = GetComponent<AudioSource>();
        if (impulseSource == null) impulseSource = GetComponent<CinemachineImpulseSource>();
        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>(true);
            if (animator == null && playerMovement != null) animator = playerMovement.Animator;
            if (animator == null) animator = GetComponentInParent<Animator>();
        }

        if (attackPoint == null)
        {
            attackPoint = transform.Find("AttackPoint");
            if (attackPoint == null) attackPoint = transform.Find("Hitbox");
        }
        if (rangedFirePoint == null)
        {
            rangedFirePoint = transform.Find("RangedFirePoint");
            if (rangedFirePoint == null) rangedFirePoint = transform.Find("FirePoint");
            if (rangedFirePoint == null) rangedFirePoint = transform.Find("MuzzlePoint");
            if (rangedFirePoint == null) rangedFirePoint = attackPoint;
        }

        SetupMeleeHitboxColliders();

        if (enemyLayers.value == 0)
        {
            int enemyLayer = LayerMask.NameToLayer("Enemy");
            enemyLayers = (enemyLayer != -1) ? (1 << enemyLayer) : ~LayerMask.GetMask("Player", "Ignore Raycast", "UI");
        }

        EnsureModularComponents();
        SetupAnimationEventReceiver();
    }

    private void EnsureModularComponents()
    {
        if (meleeExecutor == null) meleeExecutor = GetOrAddComponent<MeleeComboExecutor>();
        if (defenseController == null) defenseController = GetOrAddComponent<PlayerDefenseController>();

        if (combatContext == null)
        {
            combatContext = new PlayerCombatContext(
                transform,
                playerMovement,
                playerStamina,
                playerHealth,
                this,
                defenseController,
                cachedLockOn,
                stateMachine);
            meleeExecutor.InitializeContext(combatContext);
        }
    }

    private T GetOrAddComponent<T>() where T : Component
    {
        T comp = GetComponent<T>();
        return comp != null ? comp : gameObject.AddComponent<T>();
    }

    private void Start()
    {
        SyncBaseAnimatorArchetype();
    }

    private void OnEnable()
    {
        if (inputReader == null) inputReader = GetComponent<PlayerInputReader>();
        if (inputReader != null)
        {
            inputReader.OnAttackPressed += HandleAttackRequested;
            inputReader.OnSkillPressed += HandleSkillRequested;
        }
    }

    private void OnDisable()
    {
        if (inputReader != null)
        {
            inputReader.OnAttackPressed -= HandleAttackRequested;
            inputReader.OnSkillPressed -= HandleSkillRequested;
        }

        if (isAttacking || isUsingSkill)
        {
            CancelCombat();
        }
    }

    private void OnDestroy()
    {
        if (runtimeRangedBeamPattern != null)
        {
            Destroy(runtimeRangedBeamPattern);
            runtimeRangedBeamPattern = null;
        }
    }

    private void SyncBaseAnimatorArchetype()
    {
        if (animator == null) return;
        PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ArchetypeID, (int)GetActiveArchetype());
    }

    private void SetupMeleeHitboxColliders()
    {
        if (hitboxes == null || hitboxes.Length == 0)
        {
            var foundList = new List<Collider>();
            if (attackPoint != null && attackPoint.TryGetComponent<Collider>(out var col))
                foundList.Add(col);

            Collider[] childCols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < childCols.Length; i++)
            {
                Collider c = childCols[i];
                if (c != null && c != controller &&
                    (c.isTrigger ||
                     c.name.IndexOf("hitbox", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     c.name.IndexOf("attack", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     c.name.IndexOf("weapon", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    if (!foundList.Contains(c)) foundList.Add(c);
                }
            }
            if (foundList.Count > 0) hitboxes = foundList.ToArray();
        }

        if (hitboxes != null)
        {
            for (int i = 0; i < hitboxes.Length; i++)
            {
                if (hitboxes[i] != null)
                {
                    hitboxes[i].isTrigger = true;
                    hitboxes[i].enabled = false;
                    if (hitboxes[i].gameObject != gameObject)
                    {
                        HitboxTriggerForwarder forwarder = hitboxes[i].GetComponent<HitboxTriggerForwarder>();
                        if (forwarder == null) forwarder = hitboxes[i].gameObject.AddComponent<HitboxTriggerForwarder>();
                        forwarder.Initialize(this);
                    }
                }
            }
        }
    }

    private void SetupAnimationEventReceiver()
    {
        var animEventReceiver = GetComponent<PlayerAnimationEvents>();
        if (animEventReceiver == null) animEventReceiver = GetComponentInChildren<PlayerAnimationEvents>(true);
        if (animEventReceiver == null) animEventReceiver = GetComponentInParent<PlayerAnimationEvents>();

        if (animEventReceiver == null)
        {
            var targetGo = (animator != null) ? animator.gameObject : gameObject;
            targetGo.AddComponent<PlayerAnimationEvents>();
        }
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        if (playerHealth != null && playerHealth.IsDead) return;

        HandleCombatStanceTimer();
        UpdateActiveSkillTimers();
        ConsumeBufferedCombatInputs();
        UpdateAttackWatchdog();

        if (!IsRangedArchetype && isMeleeHitboxActive)
        {
            ScanMeleeHitboxAndDealDamage();
        }
    }

    private void HandleAttackRequested()
    {
        if (!CanProcessCombatClick()) return;
        TryExecuteAttackOrCounter();
    }

    private void HandleSkillRequested()
    {
        if (!CursorFocusService.IsGameplayInputAllowed) return;
        TryPerformActiveSkill();
    }

    private void ConsumeBufferedCombatInputs()
    {
        if (inputReader == null) return;

        if (inputReader.HasBufferedSkill && IsSkillReady)
        {
            if (TryPerformActiveSkill())
            {
                inputReader.ConsumeBufferedSkill();
                return;
            }
        }

        if (inputReader.HasBufferedAttack && CanProcessCombatClick())
        {
            if (TryExecuteAttackOrCounter())
            {
                inputReader.ConsumeBufferedAttack();
            }
        }
    }

    private bool CanProcessCombatClick()
    {
        if (!CursorFocusService.IsGameplayInputAllowed) return false;
        if (Cursor.lockState != CursorLockMode.Locked &&
            EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject())
        {
            return false;
        }
        return true;
    }

    private bool TryExecuteAttackOrCounter()
    {
        // Priority 1: Invincible Counter-Riposte / Dodge-Counter when Counter Window is active!
        if (!IsRangedArchetype && defenseController != null && defenseController.IsCounterWindowActive)
        {
            if (defenseController.TryExecuteCounterAttack(GetEffectiveBaseAttack(), ResolveThemeColor()))
            {
                EnterCombatState();
                return true;
            }
        }

        return TryPerformBasicAttack();
    }

    // =========================================================================
    // BASIC ATTACK DISPATCHER (MELEE vs RANGED)
    // =========================================================================

    public void PerformAttack() => TryPerformBasicAttack();
    public void PerformBasicAttack() => TryPerformBasicAttack();

    public bool TryPerformBasicAttack()
    {
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (isUsingSkill) return false;
        if (playerMovement != null && playerMovement.IsDodging) return false;
        if (Time.time < lastAttackTime + attackCooldown) return false;
        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Attack)) return false;

        defenseController?.StopGuarding();

        float resetTimeout = meleeExecutor != null ? meleeExecutor.ComboResetTimeout : 1.15f;
        if (Time.time - lastAttackTime > resetTimeout)
            comboStepCounter = 0;

        int maxSteps = (!IsRangedArchetype && meleeExecutor != null) ? meleeExecutor.ComboStepCount : 3;
        lastAttackTime = Time.time;
        comboStepCounter = (comboStepCounter % maxSteps) + 1;
        isAttacking = true;
        isMeleeHitboxActive = false;
        damagedTargets.Clear();

        EnterCombatState();
        if (playerMovement != null) playerMovement.CanMove = false;

        if (IsRangedArchetype)
            BeginRangedAttack();
        else
            BeginMeleeAttack();

        float activeAnimSpeed = animator != null ? Mathf.Max(0.4f, animator.speed) : 1.0f;
        float baseSafetyWindow = IsRangedArchetype ? 1.10f : (meleeExecutor != null ? meleeExecutor.BaseSafetyWatchdog : 1.48f);
        attackSafetyTimer = Mathf.Clamp(baseSafetyWindow / activeAnimSpeed, 0.55f, 1.95f);
        return true;
    }

    // =========================================================================
    // MELEE (DELEGATED TO MODULAR MELEECOMBOEXECUTOR)
    // =========================================================================

    private void BeginMeleeAttack()
    {
        CharacterCombatArchetype arch = GetActiveArchetype();
        Transform lockTarget = cachedLockOn != null ? cachedLockOn.CurrentTarget : null;

        MeleeStepRuntimeParams stepParams = meleeExecutor != null
            ? meleeExecutor.BeginComboStep(comboStepCounter, attackRadius, enemyLayers, lockTarget, arch)
            : new MeleeStepRuntimeParams
            {
                stepIndex = comboStepCounter - 1,
                animSpeed = (arch == CharacterCombatArchetype.HeavyBreaker) ? heavyBreakerAnimSpeed : meleeStrikerAnimSpeed,
                damageMultiplier = IsHeavyComboFinisher() ? heavyFinisherDamageMultiplier : 1.0f,
                staggerMultiplier = (arch == CharacterCombatArchetype.HeavyBreaker) ? heavyBreakerStaggerMultiplier : 1.0f,
                hitRadius = (arch == CharacterCombatArchetype.HeavyBreaker) ? attackRadius * heavyBreakerRadiusMultiplier : attackRadius,
                lungeDistance = meleeStrikerLungeDistance,
                lungeDuration = 0.11f
            };

        if (animator != null)
        {
            animator.speed = Mathf.Max(0.4f, stepParams.animSpeed);
            PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ComboStep, comboStepCounter);
            PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ArchetypeID, (int)arch);
            PlayerAnimID.SafeResetTrigger(animator, PlayerAnimID.Attack);
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Attack);
        }
    }

    private void OpenMeleeHitbox(int hitIndex)
    {
        currentHitIndex = hitIndex;
        isMeleeHitboxActive = true;
        damagedTargets.Clear();
        PlayCombatSfx(swingSfx, 0.75f, AudioKeys.Combat_Swing);

        if (hitboxes != null && hitboxes.Length > 0)
        {
            if (hitIndex > 0 && hitIndex <= hitboxes.Length)
            {
                int targetIdx = hitIndex - 1;
                for (int i = 0; i < hitboxes.Length; i++)
                    if (hitboxes[i] != null) hitboxes[i].enabled = (i == targetIdx);
            }
            else
            {
                for (int i = 0; i < hitboxes.Length; i++)
                    if (hitboxes[i] != null) hitboxes[i].enabled = true;
            }
        }

        ScanMeleeHitboxAndDealDamage();

        // Optional Melee-Hybrid Pattern (e.g. SlashWaveCrescent on Finisher)
        CombatSkillPattern_SO stepPattern = ResolveComboPattern(comboStepCounter - 1);
        if (stepPattern == null && meleeExecutor != null)
            stepPattern = meleeExecutor.GetStepPattern(comboStepCounter);

        if (stepPattern != null && stepPattern.IsAllowedFor(GetActiveArchetype(), false))
        {
            ExecuteResolvedPattern(stepPattern, GetEffectiveBaseAttack());
        }
    }

    private void ScanMeleeHitboxAndDealDamage()
    {
        Vector3 origin = attackPoint != null
            ? attackPoint.position
            : transform.position + transform.forward * 1.1f + Vector3.up * 1.0f;

        float radius = meleeExecutor != null && meleeExecutor.CurrentStepParams.hitRadius > 0.1f
            ? meleeExecutor.CurrentStepParams.hitRadius
            : ((GetActiveArchetype() == CharacterCombatArchetype.HeavyBreaker) ? attackRadius * heavyBreakerRadiusMultiplier : attackRadius);

        if (hitboxes != null)
        {
            for (int i = 0; i < hitboxes.Length; i++)
            {
                if (hitboxes[i] != null && hitboxes[i].enabled)
                {
                    origin = hitboxes[i].bounds.center;
                    radius = Mathf.Max(hitboxes[i].bounds.extents.x, hitboxes[i].bounds.extents.z, radius);
                    break;
                }
            }
        }

        int count = Physics.OverlapSphereNonAlloc(origin, radius, hitBuffer, enemyLayers);
        for (int i = 0; i < count; i++)
            ApplyMeleeDamageToCollider(hitBuffer[i]);
    }

    public void ProcessHit(Collider other)
    {
        if (IsRangedArchetype || !isMeleeHitboxActive) return;
        ApplyMeleeDamageToCollider(other);
    }

    private void ApplyMeleeDamageToCollider(Collider other)
    {
        if (!isMeleeHitboxActive || other == null || other.transform.root == transform.root) return;

        IDamageable damageable = other.GetComponentInParent<IDamageable>();
        if (damageable == null) damageable = other.GetComponent<IDamageable>();
        if (damageable == null || damageable.IsDead || !damagedTargets.Add(damageable)) return;

        bool isHeavyFinisher = IsHeavyComboFinisher();
        float baseAtk = GetEffectiveBaseAttack();

        float dmgMult = meleeExecutor != null && meleeExecutor.CurrentStepParams.damageMultiplier > 0.1f
            ? meleeExecutor.CurrentStepParams.damageMultiplier
            : (isHeavyFinisher ? heavyFinisherDamageMultiplier : 1.0f);

        float staggerMult = meleeExecutor != null && meleeExecutor.CurrentStepParams.staggerMultiplier > 0.1f
            ? meleeExecutor.CurrentStepParams.staggerMultiplier
            : ((GetActiveArchetype() == CharacterCombatArchetype.HeavyBreaker) ? heavyBreakerStaggerMultiplier : 1.0f);

        Vector3 hitPoint = VFXAnchorRig.ResolvePosition(other.transform.root, VFXSpawnAnchor.CenterBody);
        DamageInfo info = DamageInfo.CreateBasic(
            baseAtk * dmgMult,
            hitPoint,
            gameObject,
            staggerMult,
            isHeavyFinisher ? AttackKind.Finisher : AttackKind.BasicMelee,
            DefenseFlags.StandardMelee);

        meleeExecutor?.ModifyOutgoingDamage(ref info);
        DamageResult result = damageable.ReceiveDamage(in info);
        meleeExecutor?.NotifyHitConfirmed(in info, in result);

        Color meleeColor = ResolveThemeColor();
        UniversalVFXManager.SpawnAtPoint(VFXEventType.MeleeHit, hitPoint, transform.rotation, null, meleeColor, isHeavyFinisher ? 1.35f : 0.95f);
        PlayCombatSfx(
            isHeavyFinisher && heavyFinisherSfx != null ? heavyFinisherSfx : hitEnemySfx,
            isHeavyFinisher ? 1.0f : 0.85f,
            isHeavyFinisher ? AudioKeys.Combat_HeavyHit : AudioKeys.Combat_HitImpact);

        float stepHitStop = meleeExecutor != null ? meleeExecutor.GetStepHitStop(comboStepCounter, hitStopDuration) : hitStopDuration;
        float stepShake = meleeExecutor != null ? meleeExecutor.GetStepShakeForce(comboStepCounter, normalHitShakeForce, heavyComboShakeForce) : (isHeavyFinisher ? heavyComboShakeForce : normalHitShakeForce);

        HitStopManager.Trigger(stepHitStop, hitStopTimeScale);
        if (impulseSource != null && stepShake > 0.001f)
            impulseSource.GenerateImpulse(stepShake);
    }

    // =========================================================================
    // RANGED
    // =========================================================================

    private void BeginRangedAttack()
    {
        if (animator != null)
        {
            animator.speed = rangedCasterAnimSpeed;
            PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ComboStep, comboStepCounter);
            PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ArchetypeID, (int)CharacterCombatArchetype.RangedCaster);
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Attack);
        }

        Transform target = ResolveRangedTarget();
        if (target != null)
        {
            Vector3 flat = target.position - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.LookRotation(flat.normalized);
        }
    }

    private void FireRangedAttack(int customCount, float damageMultiplier, float splashRad)
    {
        if (Time.time < lastRangedShotTime + rangedShotCooldown) return;
        lastRangedShotTime = Time.time;

        CombatSkillPattern_SO stepPattern = ResolveComboPattern(comboStepCounter - 1);
        if (stepPattern != null && stepPattern.IsAllowedFor(GetActiveArchetype(), false))
        {
            ExecuteResolvedPattern(stepPattern, GetEffectiveBaseAttack());
            return;
        }

        PlayCombatSfx(swingSfx, 0.8f, AudioKeys.Combat_RangedCast);

        Vector3 spawnPos = GetFireOrigin();
        Transform lockTarget = ResolveRangedTarget();
        Quaternion baseRot = GetAimRotation(spawnPos, lockTarget);

        float baseAtk = GetEffectiveBaseAttack();
        int count = Mathf.Max(1, customCount);
        float perShotMult = (count > 1) ? (damageMultiplier / count) : damageMultiplier;
        float directDmg = baseAtk * perShotMult;
        float splashDmg = directDmg * 0.5f;

        bool useLightning = useWhiteBlueLightningVFX
            || (GameProgressionManager.Instance != null && GameProgressionManager.Instance.ActiveCharacterData != null && GameProgressionManager.Instance.ActiveCharacterData.useWhiteBlueLightningVFX);

        Color themeColor = useLightning
            ? new Color(0.35f, 0.85f, 1.0f, 1.0f)
            : new Color(0.55f, 0.78f, 1.0f, 1.0f);

        for (int i = 0; i < count; i++)
        {
            float yawOffset = 0f;
            if (count > 1)
            {
                float norm = (float)i / (count - 1) - 0.5f;
                yawOffset = norm * rangedSpreadAngle * 2f;
            }
            Quaternion shotRot = baseRot * Quaternion.Euler(0f, yawOffset, 0f);

            UniversalVFXManager.SpawnProjectile(
                spawnPos,
                shotRot,
                gameObject,
                lockTarget,
                directDmg,
                splashDmg,
                splashRad,
                rangedProjectileSpeed,
                195f,
                magicProjectilePrefab,
                rangedMuzzleCastVFXPrefab,
                rangedImpactVFXPrefab,
                rangedSplashVFXPrefab,
                themeColor,
                useLightning,
                false);
        }
    }

    // =========================================================================
    // ACTIVE SKILL (ZERO-GC TIMER — NO COROUTINE / WAITFORSECONDS ALLOCATION)
    // =========================================================================

    public bool TryPerformActiveSkill()
    {
        if (playerHealth != null && playerHealth.IsDead) return false;
        if (!enableActiveSkill || isUsingSkill) return false;
        if (playerMovement != null && playerMovement.IsDodging) return false;
        if (Time.time < nextSkillReadyTime) return false;
        if (stateMachine != null && !stateMachine.TryTransitionTo(PlayerStateType.Skill)) return false;

        defenseController?.StopGuarding();
        CancelAttackOnly();

        nextSkillReadyTime = Time.time + ActiveSkillEffectiveCooldown;
        isUsingSkill = true;
        hasTriggeredSkillImpact = false;
        EnterCombatState();

        if (playerMovement != null) playerMovement.CanMove = false;

        CombatSkillPattern_SO skillPat = ResolveActiveSkillPattern();
        if (animator != null)
        {
            animator.speed = skillPat != null ? Mathf.Max(0.4f, skillPat.animatorSpeedMultiplier) : 1.15f;
            PlayerAnimID.SafeResetTrigger(animator, PlayerAnimID.Attack);
            int customTrigHash = skillPat != null ? skillPat.GetAnimatorTriggerHash() : 0;
            if (customTrigHash != 0)
                PlayerAnimID.SafeSetTrigger(animator, customTrigHash);
            else
                PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Skill);
        }

        skillImpactFallbackTimer = Mathf.Max(0.05f, activeSkillImpactDelay);
        float totalLockout = activeSkillDuration;
        if (skillPat != null && skillPat.ResolveEffectiveCategory() == SkillDeliveryCategory.Beam)
        {
            totalLockout = Mathf.Max(activeSkillDuration, skillPat.windupOrDelayDuration + (skillPat.activeDuration * 0.75f));
        }
        skillLockoutRemainingTimer = Mathf.Max(skillImpactFallbackTimer + 0.1f, totalLockout);
        return true;
    }

    private void UpdateActiveSkillTimers()
    {
        if (!isUsingSkill) return;

        float dt = Time.deltaTime;
        if (!hasTriggeredSkillImpact)
        {
            skillImpactFallbackTimer -= dt;
            if (skillImpactFallbackTimer <= 0f)
            {
                ExecuteActiveSkillImpact();
            }
        }

        skillLockoutRemainingTimer -= dt;
        if (skillLockoutRemainingTimer <= 0f)
        {
            EndActiveSkillState();
        }
    }

    public void TriggerSkillImpactFromAnim()
    {
        if (isUsingSkill && !hasTriggeredSkillImpact)
            ExecuteActiveSkillImpact();
    }

    private void ExecuteActiveSkillImpact()
    {
        if (hasTriggeredSkillImpact) return;
        hasTriggeredSkillImpact = true;

        float baseAtk = GetEffectiveBaseAttack();

        CombatSkillPattern_SO skillPat = ResolveActiveSkillPattern();
        if (skillPat != null && skillPat.IsAllowedFor(GetActiveArchetype(), false))
        {
            ExecuteResolvedPattern(skillPat, baseAtk);
            if (impulseSource != null && skillPat.shakeIntensity > 0.05f)
                impulseSource.GenerateImpulse(skillPat.shakeIntensity);
            return;
        }

        float skillMult = activeSkillDamageMultiplier;
        PlayCombatSfx(heavyFinisherSfx != null ? heavyFinisherSfx : swingSfx, 1.0f, AudioKeys.Combat_SkillCast);

        if (IsRangedArchetype)
        {
            LaunchFallbackRangedBeamSkill(baseAtk, skillMult);
            if (impulseSource != null) impulseSource.GenerateImpulse(heavyComboShakeForce);
        }
        else
        {
            Vector3 burstCenter = VFXAnchorRig.ResolvePosition(transform, VFXSpawnAnchor.MeleeSwing);
            float finalSkillDmg = baseAtk * skillMult;

            bool useLightning = useWhiteBlueLightningVFX
                || (GameProgressionManager.Instance != null && GameProgressionManager.Instance.ActiveCharacterData != null && GameProgressionManager.Instance.ActiveCharacterData.useWhiteBlueLightningVFX);
            Color skillCol = ResolveThemeColor();

            UniversalVFXManager.SpawnAtPoint(VFXEventType.SkillAoE, burstCenter, transform.rotation, activeSkillVFXPrefab, skillCol, 1.35f, useLightning, false);

            int count = Physics.OverlapSphereNonAlloc(burstCenter, meleeSkillAoERadius, hitBuffer, enemyLayers);
            damagedTargets.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider col = hitBuffer[i];
                if (col == null || col.transform.root == transform.root) continue;
                IDamageable dmgTarget = col.GetComponentInParent<IDamageable>();
                if (dmgTarget == null) dmgTarget = col.GetComponent<IDamageable>();
                if (dmgTarget != null && !dmgTarget.IsDead && damagedTargets.Add(dmgTarget))
                {
                    float skillStaggerMult = Mathf.Max(1.0f, meleeSkillStaggerMultiplier);
                    Vector3 hitPt = col.ClosestPoint(burstCenter);
                    DamageInfo skillInfo = DamageInfo.CreateBasic(
                        finalSkillDmg,
                        hitPt,
                        gameObject,
                        skillStaggerMult,
                        AttackKind.Skill,
                        DefenseFlags.None);
                    meleeExecutor?.ModifyOutgoingDamage(ref skillInfo);
                    DamageResult res = dmgTarget.ReceiveDamage(in skillInfo);
                    meleeExecutor?.NotifyHitConfirmed(in skillInfo, in res);
                }
            }

            HitStopManager.Trigger(hitStopDuration * 1.4f, hitStopTimeScale);
            if (impulseSource != null) impulseSource.GenerateImpulse(heavyComboShakeForce * 1.3f);
        }
    }

    private void LaunchFallbackRangedBeamSkill(float baseAtk, float totalSkillMult)
    {
        if (runtimeRangedBeamPattern == null)
        {
            runtimeRangedBeamPattern = ScriptableObject.CreateInstance<CombatSkillPattern_SO>();
            runtimeRangedBeamPattern.name = "Runtime_RangedBeamSkillFallback";
        }

        bool useLightning = useWhiteBlueLightningVFX
            || (GameProgressionManager.Instance != null && GameProgressionManager.Instance.ActiveCharacterData != null && GameProgressionManager.Instance.ActiveCharacterData.useWhiteBlueLightningVFX);

        runtimeRangedBeamPattern.deliveryCategory = SkillDeliveryCategory.Beam;
        runtimeRangedBeamPattern.patternPreset = CombatPatternPreset.ContinuousChannelBeam;
        runtimeRangedBeamPattern.allowedArchetypes = SkillArchetypeMask.RangedCaster;
        runtimeRangedBeamPattern.windupOrDelayDuration = 0f;
        runtimeRangedBeamPattern.activeDuration = Mathf.Max(0.2f, rangedSkillBeamDuration);
        runtimeRangedBeamPattern.damageTickInterval = Mathf.Max(0.05f, rangedSkillBeamTickInterval);
        runtimeRangedBeamPattern.beamRange = Mathf.Max(2f, rangedSkillBeamRange);
        runtimeRangedBeamPattern.beamWidth = Mathf.Max(0.2f, rangedSkillBeamWidth);
        runtimeRangedBeamPattern.directDamageMultiplier = Mathf.Max(0.5f, totalSkillMult);
        runtimeRangedBeamPattern.splitDamageAcrossDuration = true;
        runtimeRangedBeamPattern.muzzleCastVFXPrefab = rangedMuzzleCastVFXPrefab;
        runtimeRangedBeamPattern.mainBodyVFXPrefab = activeSkillVFXPrefab;
        runtimeRangedBeamPattern.impactVFXPrefab = rangedImpactVFXPrefab;
        runtimeRangedBeamPattern.useWhiteBlueLightningVFX = useLightning;
        runtimeRangedBeamPattern.themeColor = ResolveThemeColor();
        runtimeRangedBeamPattern.visualScale = 1.0f;

        ExecuteResolvedPattern(runtimeRangedBeamPattern, baseAtk);
    }

    private void EndActiveSkillState()
    {
        isUsingSkill = false;
        skillImpactFallbackTimer = 0f;
        skillLockoutRemainingTimer = 0f;
        stateMachine?.ReturnToLocomotionIfState(PlayerStateType.Skill);
        if (animator != null) animator.speed = 1.0f;
        if (playerMovement != null) playerMovement.CanMove = true;
    }

    // =========================================================================
    // PATTERN RESOLUTION HELPERS
    // =========================================================================

    private CombatSkillPattern_SO ResolveComboPattern(int index)
    {
        if (index < 0) return null;
        if (comboPatterns != null && index < comboPatterns.Length && comboPatterns[index] != null)
            return comboPatterns[index];

        var charData = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.ActiveCharacterData : null;
        if (charData != null && charData.comboSkillPatterns != null && index < charData.comboSkillPatterns.Length)
            return charData.comboSkillPatterns[index];

        return null;
    }

    private CombatSkillPattern_SO ResolveActiveSkillPattern()
    {
        if (activeSkillPattern != null) return activeSkillPattern;
        var charData = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.ActiveCharacterData : null;
        return charData != null ? charData.activeSkillPattern : null;
    }

    private void ExecuteResolvedPattern(CombatSkillPattern_SO pattern, float baseAtk)
    {
        string fallbackKey = isUsingSkill ? AudioKeys.Combat_SkillCast : (IsRangedArchetype ? AudioKeys.Combat_RangedCast : AudioKeys.Combat_Swing);
        PlayCombatSfx(pattern.castSfx != null ? pattern.castSfx : swingSfx, 0.9f, fallbackKey);
        Vector3 origin = GetFireOrigin();
        Transform target = ResolveRangedTarget();
        Quaternion aimRot = GetAimRotation(origin, target);

        UniversalVFXManager.ExecuteSkillPattern(pattern, origin, aimRot, gameObject, target, baseAtk, false, 0);
    }

    private Vector3 GetFireOrigin()
    {
        return rangedFirePoint != null
            ? rangedFirePoint.position
            : VFXAnchorRig.ResolvePosition(transform, VFXSpawnAnchor.Muzzle);
    }

    private Quaternion GetAimRotation(Vector3 spawnPos, Transform target)
    {
        if (target != null)
        {
            Vector3 aimDir = (target.position + Vector3.up * 1.0f) - spawnPos;
            if (aimDir.sqrMagnitude > 0.01f)
                return Quaternion.LookRotation(aimDir.normalized);
        }
        return transform.rotation;
    }

    private Transform ResolveRangedTarget()
    {
        if (cachedLockOn != null && cachedLockOn.CurrentTarget != null)
            return cachedLockOn.CurrentTarget;

        int count = Physics.OverlapSphereNonAlloc(transform.position, 18f, hitBuffer, enemyLayers);
        Transform best = null;
        float bestDist = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider c = hitBuffer[i];
            if (c == null || c.transform.root == transform.root) continue;
            IDamageable dmg = c.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = c.GetComponent<IDamageable>();
            if (dmg == null || dmg.IsDead) continue;

            Transform candidate = (dmg is MonoBehaviour mb) ? mb.transform : c.transform;
            Vector3 toEnemy = candidate.position - transform.position;
            toEnemy.y = 0f;
            float dist = toEnemy.magnitude;
            if (dist > 0.2f && Vector3.Angle(transform.forward, toEnemy / dist) <= 65f && dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }
        return best;
    }

    // =========================================================================
    // ANIMATION EVENTS (hit / shoot / end)
    // =========================================================================

    public void hit(int hitIndex = 0)
    {
        if (playerHealth != null && playerHealth.IsDead) return;
        if (IsRangedArchetype)
        {
            bool isFinisher = IsHeavyComboFinisher();
            int shots = isFinisher ? rangedFinisherProjectileCount : 1;
            float totalMult = isFinisher ? rangedFinisherTotalDamageMultiplier : 1.0f;
            FireRangedAttack(shots, totalMult, 3.0f);
        }
        else
        {
            OpenMeleeHitbox(hitIndex);
        }
    }

    public void shoot(int volleyMode = 0)
    {
        if (playerHealth != null && playerHealth.IsDead) return;
        if (!IsRangedArchetype) return;

        bool isFinisher = (volleyMode >= 3 || IsHeavyComboFinisher());
        int shots = isFinisher ? rangedFinisherProjectileCount : 1;
        float totalMult = isFinisher ? rangedFinisherTotalDamageMultiplier : 1.0f;
        FireRangedAttack(shots, totalMult, 3.0f);
    }

    public void end()
    {
        isMeleeHitboxActive = false;
        meleeExecutor?.EndComboStep();

        if (hitboxes != null)
        {
            for (int i = 0; i < hitboxes.Length; i++)
                if (hitboxes[i] != null) hitboxes[i].enabled = false;
        }

        isAttacking = false;
        attackSafetyTimer = 0f;
        if (!isUsingSkill)
        {
            stateMachine?.ReturnToLocomotionIfState(PlayerStateType.Attack);
            if (playerMovement != null && stateMachine != null && stateMachine.IsInLocomotion)
                playerMovement.CanMove = true;
            if (animator != null) animator.speed = 1.0f;
        }
    }

    public void ResetAttack() => end();

    private void CancelAttackOnly()
    {
        attackSafetyTimer = 0f;
        end();
    }

    public void CancelCombat()
    {
        animVfxController?.CancelInterruptibleVFX();
        attackSafetyTimer = 0f;
        skillImpactFallbackTimer = 0f;
        skillLockoutRemainingTimer = 0f;
        isUsingSkill = false;
        end();
        if (animator != null)
        {
            PlayerAnimID.SafeResetTrigger(animator, PlayerAnimID.Attack);
            PlayerAnimID.SafeResetTrigger(animator, PlayerAnimID.Skill);
            PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ComboStep, 0);
        }
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private float GetEffectiveBaseAttack()
    {
        if (GameProgressionManager.Instance != null && GameProgressionManager.Instance.HasSelectedCharacter)
            return GameProgressionManager.Instance.TotalEffectiveAtk;
        return damage + (GameProgressionManager.Instance != null ? GameProgressionManager.Instance.BonusAttackDamage : 0f);
    }

    private Color ResolveThemeColor()
    {
        if (GameProgressionManager.Instance != null && GameProgressionManager.Instance.ActiveCharacterData != null)
            return GameProgressionManager.Instance.ActiveCharacterData.themeColor;
        return new Color(0.95f, 0.35f, 0.80f, 1f);
    }

    private bool IsHeavyComboFinisher() => comboStepCounter >= 3 || currentHitIndex >= 3;

    public void EnterCombatState()
    {
        inCombat = true;
        combatTimer = combatExitDelay;
        PlayerAnimID.SafeSetBool(animator, PlayerAnimID.InCombat, true);
    }

    public void ExitCombatState()
    {
        inCombat = false;
        combatTimer = 0f;
        PlayerAnimID.SafeSetBool(animator, PlayerAnimID.InCombat, false);
        PlayerAnimID.SafeSetInt(animator, PlayerAnimID.ComboStep, 0);
    }

    private void HandleCombatStanceTimer()
    {
        if (!inCombat) return;
        combatTimer -= Time.deltaTime;
        if (combatTimer <= 0f && !isAttacking && !isUsingSkill)
            ExitCombatState();
    }

    private void UpdateAttackWatchdog()
    {
        if (isAttacking && attackSafetyTimer > 0f)
        {
            attackSafetyTimer -= Time.deltaTime;
            if (attackSafetyTimer <= 0f)
            {
                end();
            }
        }

        if (playerMovement == null) return;
        if (playerHealth != null && playerHealth.IsDead) return;
        if (playerMovement.IsDodging) return;
        if (stateMachine != null && !stateMachine.IsInLocomotion) return;

        if (!isAttacking && !isUsingSkill && !playerMovement.CanMove)
            playerMovement.CanMove = true;
    }

    private void PlayCombatSfx(AudioClip clip, float volume = 0.85f, string fallbackLibraryKey = null)
    {
        if (clip != null)
        {
            if (combatAudioSource != null)
            {
                float sfxGain = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.SfxVolume : 1f;
                combatAudioSource.PlayOneShot(clip, volume * sfxGain);
            }
            else
            {
                AudioManager.PlayClip(clip, transform.position, volume);
            }
            return;
        }

        if (!string.IsNullOrEmpty(fallbackLibraryKey))
        {
            AudioManager.PlaySFX(fallbackLibraryKey, transform.position, volume);
        }
    }
}
