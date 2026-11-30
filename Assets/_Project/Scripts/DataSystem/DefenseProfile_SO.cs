using UnityEngine;

/// <summary>
/// DataSystem: Active Defense, Perfect Parry, Perfect Dodge (Vital View), Counter-Attack,
/// Anti-Stunlock, and 360-Degree Anti-Gank Shockwave Configuration.
/// </summary>
[CreateAssetMenu(fileName = "DefenseProfile_Default", menuName = "StellaClash/Combat/Defense & Anti-Gank Profile", order = 11)]
public class DefenseProfile_SO : ScriptableObject
{
    [Header("1. Standard Guard (Hold RMB / LB)")]
    [Tooltip("Enable active Guard & Perfect Parry for this character.")]
    public bool enableGuardAndParry = true;

    [Tooltip("Frontal protection half-angle in degrees (105 deg = 210 deg frontal arc).")]
    [Range(45f, 180f)] public float guardFrontalHalfAngle = 105f;

    [Tooltip("Fraction of incoming damage reduced when holding standard Guard (0.75 = 75% DR).")]
    [Range(0.2f, 0.95f)] public float guardDamageReduction = 0.75f;

    [Tooltip("Base stamina drained on blocking a hit (+ chip scaling).")]
    [Min(0f)] public float guardStaminaCostBase = 16f;

    [Tooltip("Additional stamina cost per point of raw incoming damage.")]
    [Min(0f)] public float guardStaminaCostPerDamage = 0.35f;

    [Tooltip("Movement speed multiplier while holding Guard.")]
    [Range(0.15f, 0.85f)] public float guardMoveSpeedMultiplier = 0.42f;

    [Tooltip("Stagger duration (seconds) if Guard is broken at 0 Stamina.")]
    [Min(0.2f)] public float guardBreakStaggerDuration = 0.55f;

    [Header("2. Perfect Parry / Deflect (Tap Guard Before Impact)")]
    [Tooltip("Timing window (seconds) after pressing Guard that triggers a Perfect Parry.")]
    [Range(0.08f, 0.38f)] public float perfectParryWindow = 0.22f;

    [Tooltip("Stamina refunded when landing a Perfect Parry.")]
    [Min(0f)] public float perfectParryStaminaRefund = 18f;

    [Tooltip("Hit-stop duration (seconds) on Perfect Parry.")]
    [Min(0f)] public float perfectParryHitStopDuration = 0.075f;

    [Tooltip("TimeScale during Perfect Parry hit-stop.")]
    [Range(0.02f, 0.4f)] public float perfectParryHitStopScale = 0.06f;

    [Tooltip("Instant Boss/Elite Stagger damage dealt to attacker on Perfect Parry.")]
    [Min(0f)] public float parryAttackerStaggerBurst = 35f;

    [Tooltip("Recoil pushback (meters) applied to parried melee attacker.")]
    [Min(0f)] public float parryAttackerRecoilDistance = 1.25f;

    [Tooltip("Cooldown before Guard tap can trigger another Perfect Parry (prevents spam, reset by Parry Specialist).")]
    [Min(0f)] public float parryTapCooldown = 0.30f;

    [Header("3. Perfect Dodge / Vital View (HoYoverse Style)")]
    [Tooltip("Window (seconds) from Dodge start that triggers Perfect Dodge when overlapping an attack.")]
    [Range(0.08f, 0.35f)] public float perfectDodgeWindow = 0.20f;

    [Tooltip("Cooldown between Perfect Dodge slow-mo triggers so multi-frame hitboxes only trigger once.")]
    [Min(0.2f)] public float perfectDodgeCooldown = 0.75f;

    [Tooltip("Stamina refunded on Perfect Dodge.")]
    [Min(0f)] public float perfectDodgeStaminaRefund = 22f;

    [Tooltip("Vital View slow-motion duration (unscaled seconds).")]
    [Min(0f)] public float perfectDodgeSlowMoDuration = 0.14f;

    [Tooltip("TimeScale during Perfect Dodge Vital View slow-mo.")]
    [Range(0.05f, 0.6f)] public float perfectDodgeSlowMoScale = 0.25f;

    [Header("4. Counter-Attack / Riposte Window")]
    [Tooltip("Seconds after a Perfect Parry or Perfect Dodge where pressing Attack executes an invincible Counter-Slash.")]
    [Range(0.25f, 1.5f)] public float counterAttackWindow = 0.75f;

    [Tooltip("Damage multiplier of Counter-Attack relative to Effective Base ATK.")]
    [Min(1.0f)] public float counterDamageMultiplier = 1.85f;

    [Tooltip("Stagger damage multiplier of Counter-Attack (huge Boss posture punish).")]
    [Min(1.0f)] public float counterStaggerMultiplier = 2.0f;

    [Tooltip("Invincible cleave radius (meters) of the Counter-Attack slash.")]
    [Min(1.2f)] public float counterHitRadius = 2.8f;

    [Tooltip("Forward gap-close lunge distance (meters) toward the countered attacker.")]
    [Min(0.5f)] public float counterGapCloseDistance = 2.4f;

    [Header("5. Anti-Gank 360 Shockwave & Anti-Stunlock")]
    [Tooltip("Minimum nearby enemies within surroundRadius to auto-trigger a 360 shockwave on Perfect Parry/Counter.")]
    [Min(1)] public int surroundedEnemyThreshold = 2;

    [Tooltip("Radius (meters) used to detect surrounded crowds and deliver 360 Shockwave Knockback.")]
    [Min(2.0f)] public float shockwaveRadius = 4.2f;

    [Tooltip("NavMesh-safe knockback distance (meters) applied to surrounding non-boss mobs.")]
    [Min(0.5f)] public float shockwaveKnockbackDistance = 2.8f;

    [Tooltip("Interrupt/stagger pause duration (seconds) applied to pushed mobs.")]
    [Min(0.2f)] public float shockwaveMobInterruptDuration = 1.1f;

    [Tooltip("Damage multiplier of manual Emergency 360 Shockwave Break relative to Base ATK.")]
    [Min(0.2f)] public float shockwaveDamageMultiplier = 0.85f;

    [Tooltip("Stagger damage dealt to Elite/Boss enemies caught in the 360 Shockwave.")]
    [Min(5f)] public float shockwaveBossStaggerDamage = 25f;

    [Tooltip("Stamina cost of manual Emergency 360 Shockwave Break (Guard + Attack or [R] / RB).")]
    [Min(0f)] public float manualShockwaveStaminaCost = 28f;

    [Tooltip("Cooldown (seconds) for manual Emergency 360 Shockwave Break.")]
    [Min(1.0f)] public float manualShockwaveCooldown = 6.5f;

    [Tooltip("Window (seconds) to count consecutive hits for Anti-Stunlock Escape Poise.")]
    [Min(0.5f)] public float antiStunlockWindow = 2.0f;

    [Tooltip("Hits within antiStunlockWindow that trigger extended Escape I-Frames and zero HitStagger.")]
    [Min(2)] public int antiStunlockHitThreshold = 2;

    [Tooltip("Extended I-Frames duration (seconds) granted when Anti-Stunlock activates.")]
    [Min(0.4f)] public float antiStunlockEscapeIFrames = 0.90f;

    private void OnValidate()
    {
        guardFrontalHalfAngle = Mathf.Clamp(guardFrontalHalfAngle, 45f, 180f);
        guardDamageReduction = Mathf.Clamp(guardDamageReduction, 0.2f, 0.95f);
        perfectParryWindow = Mathf.Clamp(perfectParryWindow, 0.08f, 0.38f);
        perfectDodgeWindow = Mathf.Clamp(perfectDodgeWindow, 0.08f, 0.35f);
        shockwaveRadius = Mathf.Max(2.0f, shockwaveRadius);
        manualShockwaveCooldown = Mathf.Max(1.0f, manualShockwaveCooldown);
    }
}
