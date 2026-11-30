using System;
using UnityEngine;

/// <summary>
/// DataSystem: Single combo step configuration shared across melee characters via MeleeCombatProfile_SO.
/// </summary>
[Serializable]
public struct MeleeComboStepData
{
    [Tooltip("Display label for Inspector clarity (e.g., Hit 1 - Quick Cross).")]
    public string stepLabel;

    [Tooltip("Animator playback speed during this combo step.")]
    [Min(0.4f)] public float animSpeed;

    [Tooltip("Damage multiplier relative to Effective Base ATK.")]
    [Min(0.2f)] public float damageMultiplier;

    [Tooltip("Boss/Elite Stagger multiplier for this step.")]
    [Min(0.5f)] public float staggerMultiplier;

    [Tooltip("Hitbox radius multiplier relative to base melee attackRadius.")]
    [Min(0.5f)] public float radiusMultiplier;

    [Tooltip("Smooth forward gap-close lunge distance (meters) when swinging.")]
    [Min(0f)] public float lungeDistance;

    [Tooltip("Duration (seconds) over which the forward lunge eases out.")]
    [Min(0.02f)] public float lungeDuration;

    [Tooltip("Camera impulse shake force when this step lands.")]
    [Min(0f)] public float cameraShakeForce;

    [Tooltip("Hit-stop duration (seconds) when this step lands.")]
    [Min(0f)] public float hitStopDuration;

    [Tooltip("If true, grants Hyper-Armor (Poise) during this step.")]
    public bool grantsHyperArmor;

    [Tooltip("Damage reduction fraction (0-0.8) while Hyper-Armor is active on this step.")]
    [Range(0f, 0.8f)] public float hyperArmorDamageReduction;

    [Tooltip("Optional CombatSkillPattern_SO emitted on this step (e.g., SlashWaveCrescent on Finisher).")]
    public CombatSkillPattern_SO optionalStepPattern;
}

/// <summary>
/// DataSystem: Universal Melee Core Profile ScriptableObject.
/// Shared by all melee characters (Fast Striker, Heavy Bruiser, Parry Specialist) so core combo feel,
/// gap-close, input buffering, and safety timings stay data-driven and zero-duplication.
/// </summary>
[CreateAssetMenu(fileName = "MeleeProfile_Default", menuName = "StellaClash/Combat/Melee Combat Profile", order = 10)]
public class MeleeCombatProfile_SO : ScriptableObject
{
    [Header("1. Combo Chain Steps (Default 3-Hit HoYoverse Rhythm)")]
    [Tooltip("Ordered combo steps (Index 0 = Hit 1, Index 1 = Hit 2, Index 2 = Hit 3 Finisher).")]
    public MeleeComboStepData[] comboSteps = new MeleeComboStepData[]
    {
        new MeleeComboStepData
        {
            stepLabel = "Hit 1 - Quick Opening",
            animSpeed = 1.20f,
            damageMultiplier = 1.0f,
            staggerMultiplier = 1.0f,
            radiusMultiplier = 1.0f,
            lungeDistance = 0.55f,
            lungeDuration = 0.11f,
            cameraShakeForce = 0.08f,
            hitStopDuration = 0.04f,
            grantsHyperArmor = false,
            hyperArmorDamageReduction = 0f
        },
        new MeleeComboStepData
        {
            stepLabel = "Hit 2 - Follow-Up Hook",
            animSpeed = 1.24f,
            damageMultiplier = 1.12f,
            staggerMultiplier = 1.1f,
            radiusMultiplier = 1.05f,
            lungeDistance = 0.65f,
            lungeDuration = 0.11f,
            cameraShakeForce = 0.12f,
            hitStopDuration = 0.045f,
            grantsHyperArmor = false,
            hyperArmorDamageReduction = 0f
        },
        new MeleeComboStepData
        {
            stepLabel = "Hit 3 - Heavy Finisher",
            animSpeed = 1.12f,
            damageMultiplier = 1.45f,
            staggerMultiplier = 1.55f,
            radiusMultiplier = 1.25f,
            lungeDistance = 0.85f,
            lungeDuration = 0.13f,
            cameraShakeForce = 0.42f,
            hitStopDuration = 0.065f,
            grantsHyperArmor = false,
            hyperArmorDamageReduction = 0.25f
        }
    };

    [Header("2. Universal Gap-Close & Combo Rhythm")]
    [Tooltip("Maximum distance (meters) from a target where Lock-On / soft-target gap-close magnet activates.")]
    [Min(1.5f)] public float maxMagnetRange = 5.5f;

    [Tooltip("Minimum stop distance from target center so lunges never clip inside enemy capsules.")]
    [Min(0.5f)] public float minStopDistanceFromTarget = 1.35f;

    [Tooltip("Seconds without attacking before the combo step resets back to Hit 1.")]
    [Min(0.4f)] public float comboResetTimeout = 1.25f;

    [Tooltip("Base safety watchdog timeout (scaled by animator speed) if an animation lacks an 'end' event.")]
    [Min(0.4f)] public float baseSafetyWatchdog = 1.48f;

    [Tooltip("Base melee hit sphere radius (meters) when no collider bounds override it.")]
    [Min(0.4f)] public float baseAttackRadius = 1.05f;

    public int StepCount => comboSteps != null && comboSteps.Length > 0 ? comboSteps.Length : 3;

    public MeleeComboStepData GetStep(int zeroBasedIndex)
    {
        if (comboSteps == null || comboSteps.Length == 0)
        {
            return new MeleeComboStepData
            {
                stepLabel = "Fallback Step",
                animSpeed = 1.15f,
                damageMultiplier = zeroBasedIndex >= 2 ? 1.4f : 1.0f,
                staggerMultiplier = zeroBasedIndex >= 2 ? 1.4f : 1.0f,
                radiusMultiplier = 1.0f,
                lungeDistance = 0.5f,
                lungeDuration = 0.11f,
                cameraShakeForce = zeroBasedIndex >= 2 ? 0.4f : 0.08f,
                hitStopDuration = 0.045f
            };
        }

        int idx = Mathf.Clamp(zeroBasedIndex, 0, comboSteps.Length - 1);
        return comboSteps[idx];
    }

    private void OnValidate()
    {
        maxMagnetRange = Mathf.Max(1.5f, maxMagnetRange);
        minStopDistanceFromTarget = Mathf.Max(0.5f, minStopDistanceFromTarget);
        comboResetTimeout = Mathf.Max(0.4f, comboResetTimeout);
        baseSafetyWatchdog = Mathf.Max(0.4f, baseSafetyWatchdog);
        baseAttackRadius = Mathf.Max(0.4f, baseAttackRadius);

        if (comboSteps != null)
        {
            for (int i = 0; i < comboSteps.Length; i++)
            {
                comboSteps[i].animSpeed = Mathf.Max(0.4f, comboSteps[i].animSpeed);
                comboSteps[i].damageMultiplier = Mathf.Max(0.2f, comboSteps[i].damageMultiplier);
                comboSteps[i].staggerMultiplier = Mathf.Max(0.5f, comboSteps[i].staggerMultiplier);
                comboSteps[i].radiusMultiplier = Mathf.Max(0.5f, comboSteps[i].radiusMultiplier);
                comboSteps[i].lungeDuration = Mathf.Max(0.02f, comboSteps[i].lungeDuration);
            }
        }
    }
}
