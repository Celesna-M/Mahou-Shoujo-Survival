using UnityEngine;

/// <summary>
/// CombatSystem: Supported combat status effects routed cleanly through IDamageable.
/// </summary>
public enum StatusEffectType
{
    None = 0,
    Slow = 1,
    Burn = 2
}

/// <summary>
/// CombatSystem: Zero-GC value-type status effect payload (Slow movement reduction or Burn DoT).
/// </summary>
public struct StatusEffectInfo
{
    public StatusEffectType type;
    public float duration;
    public float magnitude; // Slow: speed multiplier (e.g., 0.55 = 45% slow) | Burn: damage per second
    public GameObject source;

    public static StatusEffectInfo CreateSlow(float durationSeconds, float speedMultiplier = 0.55f, GameObject sourceObj = null)
    {
        return new StatusEffectInfo
        {
            type = StatusEffectType.Slow,
            duration = Mathf.Max(0.1f, durationSeconds),
            magnitude = Mathf.Clamp(speedMultiplier, 0.2f, 0.95f),
            source = sourceObj
        };
    }

    public static StatusEffectInfo CreateBurn(float durationSeconds, float damagePerSecond = 8f, GameObject sourceObj = null)
    {
        return new StatusEffectInfo
        {
            type = StatusEffectType.Burn,
            duration = Mathf.Max(0.1f, durationSeconds),
            magnitude = Mathf.Max(1f, damagePerSecond),
            source = sourceObj
        };
    }
}

/// <summary>
/// CombatSystem: Unified Damage & Status Effect Contract (Zero-GC Value-Type + Legacy Backward Compatibility).
/// </summary>
public interface IDamageable
{
    float CurrentHealth { get; }
    float MaxHealth { get; }
    bool IsDead { get; }
    void TakeDamage(float amount, Vector3 hitPoint);

    /// <summary>
    /// Extended zero-GC damage entry point carrying stagger, knockback, attacker attribution,
    /// and Guard/Parry/Unblockable flags. Defaults to TakeDamage for legacy implementers.
    /// </summary>
    DamageResult ReceiveDamage(in DamageInfo info)
    {
        if (IsDead || info.damage <= 0f)
            return DamageResult.Ignored;

        TakeDamage(info.damage, info.hitPoint);
        return new DamageResult
        {
            outcome = IsDead ? DamageOutcome.Killed : DamageOutcome.Hit,
            finalHealthDamage = info.damage,
            triggeredStaggerBreak = false
        };
    }

    /// <summary>
    /// Zero-GC status effect hook (Slow / Burn) supported polymorphically by PlayerHealth and EnemyController subclasses.
    /// </summary>
    void ApplyStatusEffect(in StatusEffectInfo effect) { }
}
