using System;
using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CombatSystem: Player Health, Active Defense Routing & Anti-Stunlock Guard (Zero-GC Hot Path).
/// - Routes DamageInfo through PlayerDefenseController (Perfect Dodge -> Perfect Parry -> Guard) and
///   MeleeComboExecutor Hyper-Armor before deducting HP.
/// - Implements Consecutive-Hit Anti-Stunlock Protection (grants Escape I-Frames & suppresses HitStagger
///   if struck repeatedly in a short window while surrounded).
/// - Null-safe GameProgressionManager access for standalone test scenes.
/// </summary>
[RequireComponent(typeof(CinemachineImpulseSource))]
public class PlayerHealth : MonoBehaviour, IDamageable
{
    public const string StarDustPrefKey = GameProgressionManager.StarDustPrefKey;
    public const string ShatteredCorePrefKey = GameProgressionManager.ShatteredCorePrefKey;

    private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorPropId = Shader.PropertyToID("_Color");
    private static readonly WaitForSeconds FlashIntervalWait = new WaitForSeconds(0.1f);

    [Header("Health Settings (Synced with Vitality Boost Upgrade)")]
    [Tooltip("Base Max HP before Hub Vitality Boost upgrades (overridden by CharacterData_SO / Lobby).")]
    [SerializeField] private float baseMaxHealth = 100f;
    [Tooltip("Invulnerability duration after taking damage (seconds).")]
    [SerializeField] private float hurtInvincibleDuration = 0.6f;
    [Tooltip("Camera impulse shake intensity on player hurt.")]
    [SerializeField] private float hurtShakeForce = 0.6f;

    [Header("Economy Variables (Phase 6 - No Inventory)")]
    [SerializeField] private int starDust = 0;
    [SerializeField] private int shatteredCore = 0;

    [Header("Visual References")]
    [SerializeField] private Renderer playerRenderer;
    [SerializeField] private Animator animator;

    private float effectiveMaxHealth;

    public float CurrentHealth { get; private set; }
    public float MaxHealth => effectiveMaxHealth;
    public bool IsDead { get; private set; } = false;

    public int StarDust => starDust;
    public int ShatteredCore => shatteredCore;

    public int StageStarDustEarned { get; private set; } = 0;
    public int StageShatteredCoreEarned { get; private set; } = 0;

    public event Action<float, float> OnHealthChanged;
    public event Action<int, int> OnCurrencyChanged;
    public event Action OnPlayerHurt;
    public event Action OnDeath;
    public event Action OnPlayerDeath;

    private CinemachineImpulseSource impulseSource;
    private PlayerCombat playerCombat;
    private PlayerMovement cachedMovement;
    private PlayerLockOn cachedLockOn;
    private AnimVFXController cachedAnimVfx;
    private PlayerStateMachine stateMachine;
    private PlayerDefenseController defenseController;
    private MeleeComboExecutor meleeExecutor;
    private MaterialPropertyBlock propBlock;
    private Coroutine hurtInvincibleCoroutine;

    private bool isHurtInvincible = false;
    private Color defaultColor = Color.white;
    private bool hasBaseColorProp;
    private bool hasColorProp;

    // Anti-Stunlock consecutive hit tracking
    private int consecutiveHitCount = 0;
    private float lastHitReceivedTime = -10f;

    // Zero-GC Status Effect & Buff Timers (Slow / Burn / Speed Buff)
    private float slowStatusTimer;
    private float slowSpeedMultiplier = 1f;
    private float burnStatusTimer;
    private float burnDamagePerSecond;
    private float burnTickAccumulator;
    private float speedBuffTimer;
    private float speedBuffMultiplier = 1f;

    public bool IsSlowed => slowStatusTimer > 0f;
    public bool IsBurning => burnStatusTimer > 0f;

    private void Awake()
    {
        impulseSource = GetComponent<CinemachineImpulseSource>();
        playerCombat = GetComponent<PlayerCombat>();
        cachedMovement = GetComponent<PlayerMovement>();
        cachedLockOn = GetComponent<PlayerLockOn>();
        cachedAnimVfx = GetComponent<AnimVFXController>();
        stateMachine = GetComponent<PlayerStateMachine>();
        if (stateMachine == null) stateMachine = gameObject.AddComponent<PlayerStateMachine>();
        defenseController = GetComponent<PlayerDefenseController>();
        meleeExecutor = GetComponent<MeleeComboExecutor>();
        propBlock = new MaterialPropertyBlock();

        if (playerRenderer == null)
            playerRenderer = GetComponentInChildren<Renderer>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        CacheRendererColorProperties();

        var prog = GameProgressionManager.Instance;
        float charBaseHp = (prog != null && prog.HasSelectedCharacter) ? prog.SelectedCharacterBaseHp : baseMaxHealth;
        float bonusHp = prog != null ? prog.BonusMaxHealth : 0f;
        effectiveMaxHealth = Mathf.Max(10f, charBaseHp + bonusHp);
        CurrentHealth = effectiveMaxHealth;

        starDust = prog != null ? prog.StarDust : 0;
        shatteredCore = prog != null ? prog.ShatteredCore : 0;
        StageStarDustEarned = 0;
        StageShatteredCoreEarned = 0;
    }

    public void ConfigureVisualsAndBaseHp(Animator targetAnimator, Renderer targetRenderer, float targetBaseHp)
    {
        if (targetAnimator != null) animator = targetAnimator;
        if (targetRenderer != null)
        {
            playerRenderer = targetRenderer;
            CacheRendererColorProperties();
        }
        if (targetBaseHp > 0f)
        {
            baseMaxHealth = targetBaseHp;
            var prog = GameProgressionManager.Instance;
            effectiveMaxHealth = Mathf.Max(10f, baseMaxHealth + (prog != null ? prog.BonusMaxHealth : 0f));
            CurrentHealth = effectiveMaxHealth;
        }
    }

    private void CacheRendererColorProperties()
    {
        hasBaseColorProp = false;
        hasColorProp = false;
        defaultColor = Color.white;

        if (playerRenderer == null) return;
        Material shared = playerRenderer.sharedMaterial;
        if (shared == null) return;

        hasBaseColorProp = shared.HasProperty(BaseColorPropId);
        hasColorProp = shared.HasProperty(ColorPropId);

        if (hasBaseColorProp)
            defaultColor = shared.GetColor(BaseColorPropId);
        else if (hasColorProp)
            defaultColor = shared.GetColor(ColorPropId);
    }

    private void ApplyTintColor(Color tint)
    {
        if (playerRenderer == null || (!hasBaseColorProp && !hasColorProp)) return;
        playerRenderer.GetPropertyBlock(propBlock);
        if (hasBaseColorProp) propBlock.SetColor(BaseColorPropId, tint);
        if (hasColorProp) propBlock.SetColor(ColorPropId, tint);
        playerRenderer.SetPropertyBlock(propBlock);
    }

    public void TakeDamage(float amount, Vector3 hitPoint)
    {
        DamageInfo fallbackInfo = DamageInfo.CreateBasic(
            amount,
            hitPoint,
            null,
            1f,
            AttackKind.EnemyMelee,
            DefenseFlags.StandardMelee);
        ReceiveDamage(in fallbackInfo);
    }

    public DamageResult ReceiveDamage(in DamageInfo info)
    {
        if (IsDead || info.damage <= 0f)
            return DamageResult.Ignored;

        if (isHurtInvincible && (info.flags & DefenseFlags.IgnoreIFrames) == 0)
            return new DamageResult { outcome = DamageOutcome.Invulnerable, finalHealthDamage = 0f };

        if (playerCombat != null && playerCombat.IsUsingSkill && (info.flags & DefenseFlags.IgnoreIFrames) == 0)
            return new DamageResult { outcome = DamageOutcome.Invulnerable, finalHealthDamage = 0f };

        // 1. Evaluate Active Defense (Perfect Dodge -> Perfect Parry -> Standard Guard -> Guard Break)
        float finalDamage = info.damage;
        bool suppressStagger = false;
        DamageOutcome resolvedOutcome = DamageOutcome.Hit;

        if (defenseController != null)
        {
            if (defenseController.EvaluateIncomingAttack(in info, out DamageResult defRes, out float remDmg, out bool noStagger))
            {
                return defRes;
            }
            finalDamage = remDmg;
            suppressStagger = noStagger;
            if (defRes.outcome == DamageOutcome.Blocked)
            {
                resolvedOutcome = DamageOutcome.Blocked;
            }
        }
        else if (cachedMovement != null && cachedMovement.IsInvincible && (info.flags & DefenseFlags.IgnoreIFrames) == 0)
        {
            return new DamageResult { outcome = DamageOutcome.Invulnerable, finalHealthDamage = 0f };
        }

        // 2. Hyper-Armor / Poise check (e.g., Heavy Bruiser Finisher)
        if (resolvedOutcome == DamageOutcome.Hit && meleeExecutor != null && meleeExecutor.HasActiveHyperArmor)
        {
            finalDamage *= (1f - meleeExecutor.ActiveHyperArmorDR);
            suppressStagger = true;
        }

        if (playerCombat != null)
            playerCombat.EnterCombatState();

        // 3. Apply HP deduction (Sandbox God Mode allows Parry/Dodge/Guard testing while blocking HP loss & death)
        if (ShowcaseSandboxController.IsSandboxGodModeActive)
        {
            finalDamage = 0f;
            CurrentHealth = effectiveMaxHealth;
            OnHealthChanged?.Invoke(CurrentHealth, effectiveMaxHealth);
            return new DamageResult { outcome = resolvedOutcome, finalHealthDamage = 0f };
        }

        CurrentHealth = Mathf.Max(0f, CurrentHealth - finalDamage);
        OnHealthChanged?.Invoke(CurrentHealth, effectiveMaxHealth);

        if (resolvedOutcome == DamageOutcome.Hit)
        {
            OnPlayerHurt?.Invoke();
            if (impulseSource != null)
                impulseSource.GenerateImpulse(hurtShakeForce);
        }

        if (CurrentHealth <= 0f)
        {
            Die();
            return new DamageResult { outcome = DamageOutcome.Killed, finalHealthDamage = finalDamage };
        }

        // 4. Anti-Stunlock Guard: consecutive hits within window grant Escape Poise + extended I-Frames
        float invincibilityDuration = hurtInvincibleDuration;
        if (resolvedOutcome == DamageOutcome.Hit)
        {
            DefenseProfile_SO defProf = defenseController != null ? defenseController.Profile : null;
            float stunlockWin = defProf != null ? defProf.antiStunlockWindow : 2.0f;
            int stunlockThresh = defProf != null ? defProf.antiStunlockHitThreshold : 2;
            float escapeIFrames = defProf != null ? defProf.antiStunlockEscapeIFrames : 0.90f;

            if (Time.time - lastHitReceivedTime <= stunlockWin)
                consecutiveHitCount++;
            else
                consecutiveHitCount = 1;

            lastHitReceivedTime = Time.time;

            if (consecutiveHitCount >= stunlockThresh)
            {
                // Anti-Stunlock Escape Poise: no stagger lockout + extended I-Frames so player can Dodge/Guard out!
                suppressStagger = true;
                invincibilityDuration = Mathf.Max(hurtInvincibleDuration, escapeIFrames);
                consecutiveHitCount = 0;
            }

            AudioManager.PlayUI(AudioKeys.Combat_PlayerHurt);
            if (!suppressStagger)
            {
                stateMachine?.TriggerHitStagger();
                if (animator != null)
                    PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Hurt);
            }

            if (hurtInvincibleCoroutine != null)
                StopCoroutine(hurtInvincibleCoroutine);
            hurtInvincibleCoroutine = StartCoroutine(HurtInvincibleRoutine(invincibilityDuration));
        }

        return new DamageResult { outcome = resolvedOutcome, finalHealthDamage = finalDamage };
    }

    private IEnumerator HurtInvincibleRoutine(float duration)
    {
        isHurtInvincible = true;
        float elapsed = 0f;

        while (elapsed < duration && !IsDead)
        {
            ApplyTintColor(Color.red);
            yield return FlashIntervalWait;
            if (IsDead) break;

            ApplyTintColor(Color.white);
            yield return FlashIntervalWait;
            elapsed += 0.2f;
        }

        if (!IsDead)
        {
            ApplyTintColor(defaultColor);
        }

        isHurtInvincible = false;
        hurtInvincibleCoroutine = null;
    }

    public void HealPercentage(float percent)
    {
        if (IsDead || percent <= 0f) return;
        float healAmount = effectiveMaxHealth * (percent / 100f);
        CurrentHealth = Mathf.Min(effectiveMaxHealth, CurrentHealth + healAmount);
        OnHealthChanged?.Invoke(CurrentHealth, effectiveMaxHealth);
    }

    public void AddStarDust(int amount)
    {
        if (amount <= 0) return;
        StageStarDustEarned += amount;
        var prog = GameProgressionManager.Instance;
        if (prog != null)
        {
            prog.AddStarDust(amount);
            starDust = prog.StarDust;
            shatteredCore = prog.ShatteredCore;
        }
        else
        {
            starDust += amount;
        }
        AudioManager.PlayUI(AudioKeys.Reward_StarDust);
        OnCurrencyChanged?.Invoke(starDust, shatteredCore);
    }

    public void AddShatteredCore(int amount)
    {
        if (amount <= 0) return;
        StageShatteredCoreEarned += amount;
        var prog = GameProgressionManager.Instance;
        if (prog != null)
        {
            prog.AddShatteredCore(amount);
            starDust = prog.StarDust;
            shatteredCore = prog.ShatteredCore;
        }
        else
        {
            shatteredCore += amount;
        }
        AudioManager.PlayUI(AudioKeys.Reward_Core);
        OnCurrencyChanged?.Invoke(starDust, shatteredCore);
    }

    private void Die()
    {
        if (IsDead) return;
        IsDead = true;
        isHurtInvincible = false;

        if (hurtInvincibleCoroutine != null)
        {
            StopCoroutine(hurtInvincibleCoroutine);
            hurtInvincibleCoroutine = null;
        }

        AudioManager.PlayUI(AudioKeys.Combat_PlayerDeath);
        AudioManager.PlayEndScreenStinger(false);

        defenseController?.StopGuarding();
        playerCombat?.CancelCombat();
        cachedAnimVfx?.StopAllActiveVFX();

        stateMachine?.TriggerDeathState();
        if (animator != null)
            PlayerAnimID.SafeSetTrigger(animator, PlayerAnimID.Dead);

        if (cachedMovement != null) cachedMovement.CanMove = false;
        if (cachedLockOn != null) cachedLockOn.UnlockTarget();

        ApplyTintColor(Color.gray);

        OnDeath?.Invoke();
        OnPlayerDeath?.Invoke();
    }

    private void Update()
    {
        if (IsDead || Time.timeScale <= 0.01f) return;

        float dt = Time.deltaTime;
        bool speedChanged = false;

        if (slowStatusTimer > 0f)
        {
            slowStatusTimer -= dt;
            if (slowStatusTimer <= 0f)
            {
                slowStatusTimer = 0f;
                slowSpeedMultiplier = 1f;
                speedChanged = true;
            }
        }

        if (speedBuffTimer > 0f)
        {
            speedBuffTimer -= dt;
            if (speedBuffTimer <= 0f)
            {
                speedBuffTimer = 0f;
                speedBuffMultiplier = 1f;
                speedChanged = true;
            }
        }

        if (speedChanged && cachedMovement != null)
        {
            cachedMovement.MoveSpeedMultiplier = Mathf.Clamp(slowSpeedMultiplier * speedBuffMultiplier, 0.25f, 2.0f);
        }

        if (burnStatusTimer > 0f)
        {
            burnStatusTimer -= dt;
            burnTickAccumulator += dt;
            if (burnTickAccumulator >= 0.5f)
            {
                burnTickAccumulator -= 0.5f;
                if (!ShowcaseSandboxController.IsSandboxGodModeActive && !IsDead)
                {
                    float tickDmg = Mathf.Max(1f, burnDamagePerSecond * 0.5f);
                    CurrentHealth = Mathf.Max(0f, CurrentHealth - tickDmg);
                    OnHealthChanged?.Invoke(CurrentHealth, effectiveMaxHealth);
                    if (CurrentHealth <= 0f)
                    {
                        Die();
                        return;
                    }
                }
            }
            if (burnStatusTimer <= 0f)
            {
                burnStatusTimer = 0f;
                burnDamagePerSecond = 0f;
                burnTickAccumulator = 0f;
            }
        }
    }

    /// <summary>
    /// Zero-GC IDamageable Status Effect receiver (Slow / Burn).
    /// </summary>
    public void ApplyStatusEffect(in StatusEffectInfo effect)
    {
        if (IsDead || effect.type == StatusEffectType.None || effect.duration <= 0f) return;

        if (effect.type == StatusEffectType.Slow)
        {
            slowSpeedMultiplier = Mathf.Min(slowSpeedMultiplier, Mathf.Clamp(effect.magnitude, 0.25f, 0.95f));
            slowStatusTimer = Mathf.Max(slowStatusTimer, effect.duration);
            if (cachedMovement != null)
            {
                cachedMovement.MoveSpeedMultiplier = Mathf.Clamp(slowSpeedMultiplier * speedBuffMultiplier, 0.25f, 2.0f);
            }
        }
        else if (effect.type == StatusEffectType.Burn)
        {
            burnDamagePerSecond = Mathf.Max(burnDamagePerSecond, Mathf.Max(1f, effect.magnitude));
            burnStatusTimer = Mathf.Max(burnStatusTimer, effect.duration);
        }
    }

    /// <summary>
    /// Temporary movement speed boost invoked by BuffPotionSO.ApplyEffect().
    /// </summary>
    public void ApplyTemporarySpeedBuff(float multiplier, float durationSeconds)
    {
        if (IsDead || durationSeconds <= 0f) return;
        speedBuffMultiplier = Mathf.Clamp(multiplier, 1.0f, 1.8f);
        speedBuffTimer = Mathf.Max(speedBuffTimer, durationSeconds);
        if (cachedMovement != null)
        {
            cachedMovement.MoveSpeedMultiplier = Mathf.Clamp(slowSpeedMultiplier * speedBuffMultiplier, 0.25f, 2.0f);
        }
    }

    public void RestartStage()
    {
        Time.timeScale = 1.0f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }
}
