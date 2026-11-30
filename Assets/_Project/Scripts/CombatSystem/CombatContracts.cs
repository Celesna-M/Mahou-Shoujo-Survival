using System;
using UnityEngine;

/// <summary>
/// Categorizes outgoing and incoming combat attacks for defense, telemetry, and archetype hooks.
/// </summary>
public enum AttackKind
{
    BasicMelee = 0,
    Finisher = 1,
    Skill = 2,
    Projectile = 3,
    CounterRiposte = 4,
    ShockwaveBreak = 5,
    EnemyMelee = 6,
    EnemyDash = 7,
    EnemyAoE = 8
}

/// <summary>
/// Bitflags controlling how Guard, Perfect Parry, and Dodge interact with an attack.
/// Gold Telegraph = StandardMelee (Blockable | Parryable).
/// Crimson Telegraph = Unblockable (Dodge Only).
/// </summary>
[Flags]
public enum DefenseFlags
{
    None = 0,
    Blockable = 1 << 0,
    Parryable = 1 << 1,
    Unblockable = 1 << 2,
    IgnoreIFrames = 1 << 3,
    StandardMelee = Blockable | Parryable
}

/// <summary>
/// Outcome returned synchronously by IDamageable.ReceiveDamage so attackers can react immediately
/// (e.g., recoil on PerfectParried or register Vital View on PerfectDodged).
/// </summary>
public enum DamageOutcome
{
    Hit = 0,
    Blocked = 1,
    PerfectParried = 2,
    PerfectDodged = 3,
    Invulnerable = 4,
    Killed = 5,
    Ignored = 6
}

/// <summary>
/// Zero-GC value-type combat payload passed between Player, Enemies, Projectiles, Beams, and Shockwaves.
/// Eliminates concrete EnemyController downcasting and enables directional Guard/Parry/Counter attribution.
/// </summary>
public struct DamageInfo
{
    public float damage;
    public float staggerMultiplier;
    public float knockbackForce;
    public Vector3 hitPoint;
    public Vector3 attackOrigin;
    public Vector3 attackDirection;
    public GameObject attacker;
    public IDamageable attackerDamageable;
    public AttackKind kind;
    public DefenseFlags flags;

    public bool IsUnblockable => (flags & DefenseFlags.Unblockable) != 0;
    public bool IsBlockable => !IsUnblockable && (flags & DefenseFlags.Blockable) != 0;
    public bool IsParryable => !IsUnblockable && (flags & DefenseFlags.Parryable) != 0;

    public static DamageInfo CreateBasic(
        float damage,
        Vector3 hitPoint,
        GameObject attacker = null,
        float staggerMultiplier = 1f,
        AttackKind kind = AttackKind.BasicMelee,
        DefenseFlags flags = DefenseFlags.StandardMelee)
    {
        Vector3 origin = attacker != null ? attacker.transform.position : hitPoint;
        Vector3 dir = hitPoint - origin;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : (attacker != null ? attacker.transform.forward : Vector3.forward);

        IDamageable atkDmg = null;
        if (attacker != null)
        {
            attacker.TryGetComponent(out atkDmg);
        }

        return new DamageInfo
        {
            damage = damage,
            staggerMultiplier = Mathf.Max(0.5f, staggerMultiplier),
            knockbackForce = 0f,
            hitPoint = hitPoint,
            attackOrigin = origin,
            attackDirection = dir,
            attacker = attacker,
            attackerDamageable = atkDmg,
            kind = kind,
            flags = flags
        };
    }
}

/// <summary>
/// Zero-GC synchronous result of ReceiveDamage.
/// </summary>
public struct DamageResult
{
    public DamageOutcome outcome;
    public float finalHealthDamage;
    public bool triggeredStaggerBreak;

    public static DamageResult Ignored => new DamageResult { outcome = DamageOutcome.Ignored, finalHealthDamage = 0f, triggeredStaggerBreak = false };
}

/// <summary>
/// Mutable runtime step parameters passed to IMeleeArchetypeModule.OnComboStepBegin so archetypes
/// can tune speed, radius, lunge, or grant Hyper-Armor (Poise) without branching in core code.
/// </summary>
public struct MeleeStepRuntimeParams
{
    public int stepIndex;
    public float animSpeed;
    public float damageMultiplier;
    public float staggerMultiplier;
    public float hitRadius;
    public float lungeDistance;
    public float lungeDuration;
    public bool grantsHyperArmor;
    public float hyperArmorDamageReduction;
}

/// <summary>
/// Implemented by enemies/bosses that react cleanly when their swing or dash is Perfect Parried.
/// </summary>
public interface IParryableAttacker
{
    void OnAttackParried(Transform defender, float parryStaggerBurst, float recoilDistance);
}

/// <summary>
/// Implemented by enemies/bosses that react to the player's 360-degree Anti-Gank Shockwave Pulse.
/// </summary>
public interface IShockwavePushable
{
    void OnShockwaveHit(Vector3 epicentre, float pushDistance, float interruptStaggerDuration, float bossStaggerDamage);
}

/// <summary>
/// Pre-allocated context object shared once with an archetype's IMeleeArchetypeModule in Awake().
/// </summary>
public sealed class PlayerCombatContext
{
    public Transform Root { get; }
    public PlayerMovement Movement { get; }
    public PlayerStamina Stamina { get; }
    public PlayerHealth Health { get; }
    public PlayerCombat Combat { get; }
    public PlayerDefenseController Defense { get; }
    public PlayerLockOn LockOn { get; }
    public PlayerStateMachine StateMachine { get; }
    public Color ThemeColor { get; set; } = new Color(0.95f, 0.35f, 0.80f, 1f);

    public PlayerCombatContext(
        Transform root,
        PlayerMovement movement,
        PlayerStamina stamina,
        PlayerHealth health,
        PlayerCombat combat,
        PlayerDefenseController defense,
        PlayerLockOn lockOn,
        PlayerStateMachine stateMachine)
    {
        Root = root;
        Movement = movement;
        Stamina = stamina;
        Health = health;
        Combat = combat;
        Defense = defense;
        LockOn = lockOn;
        StateMachine = stateMachine;
    }
}

/// <summary>
/// Strategy interface for pluggable melee character archetypes (Fast Striker, Heavy Bruiser, Parry Specialist).
/// Pre-allocated once per character in Awake() -> strictly Zero-GC in combat hot paths.
/// </summary>
public interface IMeleeArchetypeModule
{
    void Initialize(PlayerCombatContext ctx);
    void Tick(float deltaTime);
    void OnComboStepBegin(int stepIndex, ref MeleeStepRuntimeParams stepParams);
    void ModifyOutgoingDamage(ref DamageInfo info);
    void OnHitConfirmed(in DamageInfo info, in DamageResult result);
    void OnPerfectDodge(in DamageInfo incomingAttack);
    void OnPerfectParry(in DamageInfo incomingAttack);
    void OnSurroundedAlert(int nearbyEnemyCount);
    void OnReset();
}
