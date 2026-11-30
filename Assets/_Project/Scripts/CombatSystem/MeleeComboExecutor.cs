using UnityEngine;

/// <summary>
/// CombatSystem: Universal Melee Core & Strategy Module Runner (Zero-GC Hot Path).
/// - Executes shared melee fundamentals: data-driven combo steps from MeleeCombatProfile_SO,
///   smooth Lock-On / soft-target gap-close lunges, Hyper-Armor state, and plug-in IMeleeArchetypeModule hooks.
/// - Zero if/switch archetype branching inside PlayerCombat: new melee archetypes plug in via SO!
/// </summary>
public class MeleeComboExecutor : MonoBehaviour
{
    [Header("1. Data-Driven Melee Core Profile")]
    [Tooltip("Universal melee combo chain, lunge distances, speed, and hit radius multipliers.")]
    [SerializeField] private MeleeCombatProfile_SO meleeProfile;

    [Tooltip("Optional plug-in Archetype Module SO (Fast Striker, Heavy Bruiser, Parry Specialist).")]
    [SerializeField] private MeleeArchetypeModule_SO archetypeModuleAsset;

    private PlayerCombatContext combatContext;
    private IMeleeArchetypeModule activeModule;
    private MeleeStepRuntimeParams activeStepParams;
    private bool hasActiveStep;

    private readonly Collider[] softTargetBuffer = new Collider[16];

    public MeleeCombatProfile_SO Profile => meleeProfile;
    public IMeleeArchetypeModule ActiveModule => activeModule;
    public bool HasActiveHyperArmor => hasActiveStep && activeStepParams.grantsHyperArmor;
    public float ActiveHyperArmorDR => HasActiveHyperArmor ? activeStepParams.hyperArmorDamageReduction : 0f;
    public MeleeStepRuntimeParams CurrentStepParams => activeStepParams;
    public int ComboStepCount => meleeProfile != null ? meleeProfile.StepCount : 3;
    public float ComboResetTimeout => meleeProfile != null ? meleeProfile.comboResetTimeout : 1.25f;
    public float BaseSafetyWatchdog => meleeProfile != null ? meleeProfile.baseSafetyWatchdog : 1.48f;

    public void InitializeContext(PlayerCombatContext ctx)
    {
        combatContext = ctx;
        RebuildRuntimeModule();
    }

    public void ApplyCharacterProfiles(MeleeCombatProfile_SO profile, MeleeArchetypeModule_SO moduleSO, Color themeColor)
    {
        if (profile != null) meleeProfile = profile;
        if (moduleSO != null) archetypeModuleAsset = moduleSO;
        if (combatContext != null) combatContext.ThemeColor = themeColor;
        RebuildRuntimeModule();
    }

    private void RebuildRuntimeModule()
    {
        activeModule?.OnReset();
        activeModule = archetypeModuleAsset != null ? archetypeModuleAsset.CreateRuntimeModule() : null;
        if (activeModule != null && combatContext != null)
        {
            activeModule.Initialize(combatContext);
        }
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        activeModule?.Tick(Time.deltaTime);
    }

    /// <summary>
    /// Computes runtime step params for comboStep (1-based: 1..N), invokes archetype hooks,
    /// and applies smooth gap-close lunge toward Lock-On or nearest frontal target.
    /// </summary>
    public MeleeStepRuntimeParams BeginComboStep(
        int oneBasedStep,
        float baseAttackRadius,
        LayerMask enemyLayers,
        Transform lockOnTarget,
        CharacterCombatArchetype fallbackArchetype)
    {
        int zeroIdx = Mathf.Max(0, oneBasedStep - 1);
        MeleeComboStepData stepData = meleeProfile != null
            ? meleeProfile.GetStep(zeroIdx)
            : BuildFallbackStepData(zeroIdx, fallbackArchetype);

        float resolvedBaseRadius = meleeProfile != null ? meleeProfile.baseAttackRadius : baseAttackRadius;

        activeStepParams = new MeleeStepRuntimeParams
        {
            stepIndex = zeroIdx,
            animSpeed = stepData.animSpeed,
            damageMultiplier = stepData.damageMultiplier,
            staggerMultiplier = stepData.staggerMultiplier,
            hitRadius = resolvedBaseRadius * stepData.radiusMultiplier,
            lungeDistance = stepData.lungeDistance,
            lungeDuration = stepData.lungeDuration,
            grantsHyperArmor = stepData.grantsHyperArmor,
            hyperArmorDamageReduction = stepData.hyperArmorDamageReduction
        };

        // Fallback archetype tuning ONLY when no custom MeleeArchetypeModule_SO is assigned yet
        if (activeModule == null && fallbackArchetype == CharacterCombatArchetype.HeavyBreaker)
        {
            activeStepParams.animSpeed *= 0.88f;
            activeStepParams.hitRadius *= 1.45f;
            activeStepParams.staggerMultiplier *= 1.6f;
            if (zeroIdx >= 2)
            {
                activeStepParams.grantsHyperArmor = true;
                activeStepParams.hyperArmorDamageReduction = 0.35f;
            }
        }

        // Plug-in Strategy Extension Hook (Zero-GC)
        activeModule?.OnComboStepBegin(zeroIdx, ref activeStepParams);
        hasActiveStep = true;

        // Smooth Lock-On / Soft-Target Gap-Close Lunge (replaces 1-frame teleport snap!)
        ApplySmoothGapClose(lockOnTarget, enemyLayers, activeStepParams.lungeDistance, activeStepParams.lungeDuration);

        return activeStepParams;
    }

    public CombatSkillPattern_SO GetStepPattern(int oneBasedStep)
    {
        if (meleeProfile == null) return null;
        return meleeProfile.GetStep(Mathf.Max(0, oneBasedStep - 1)).optionalStepPattern;
    }

    public float GetStepShakeForce(int oneBasedStep, float fallbackNormal, float fallbackHeavy)
    {
        if (meleeProfile != null)
            return meleeProfile.GetStep(Mathf.Max(0, oneBasedStep - 1)).cameraShakeForce;
        return oneBasedStep >= 3 ? fallbackHeavy : fallbackNormal;
    }

    public float GetStepHitStop(int oneBasedStep, float fallbackDuration)
    {
        if (meleeProfile != null)
            return meleeProfile.GetStep(Mathf.Max(0, oneBasedStep - 1)).hitStopDuration;
        return fallbackDuration;
    }

    public void EndComboStep()
    {
        hasActiveStep = false;
    }

    public void ModifyOutgoingDamage(ref DamageInfo info)
    {
        activeModule?.ModifyOutgoingDamage(ref info);
    }

    public void NotifyHitConfirmed(in DamageInfo info, in DamageResult result)
    {
        activeModule?.OnHitConfirmed(in info, in result);
    }

    public void NotifyPerfectDodge(in DamageInfo incomingAttack)
    {
        activeModule?.OnPerfectDodge(in incomingAttack);
    }

    public void NotifyPerfectParry(in DamageInfo incomingAttack)
    {
        activeModule?.OnPerfectParry(in incomingAttack);
    }

    public void NotifySurrounded(int nearbyCount)
    {
        activeModule?.OnSurroundedAlert(nearbyCount);
    }

    private void ApplySmoothGapClose(Transform lockOnTarget, LayerMask enemyLayers, float desiredLunge, float duration)
    {
        if (combatContext == null || combatContext.Movement == null || desiredLunge <= 0.05f) return;

        float maxMagnet = meleeProfile != null ? meleeProfile.maxMagnetRange : 5.5f;
        float minStopDist = meleeProfile != null ? meleeProfile.minStopDistanceFromTarget : 1.35f;

        Transform target = lockOnTarget != null ? lockOnTarget : FindNearestFrontalTarget(maxMagnet, enemyLayers);
        Vector3 lungeDir = transform.forward;
        float finalDistance = desiredLunge;

        if (target != null)
        {
            Vector3 toTarget = target.position - transform.position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;

            if (dist > 0.05f)
            {
                lungeDir = toTarget / dist;
                transform.rotation = Quaternion.LookRotation(lungeDir, Vector3.up);
            }

            if (dist <= minStopDist)
            {
                finalDistance = 0f;
            }
            else if (dist <= maxMagnet)
            {
                // Magnetic gap-close up to target's safe standoff edge, capped at 1.8x base lunge
                finalDistance = Mathf.Min(dist - minStopDist, desiredLunge * 1.8f);
            }
        }

        if (finalDistance > 0.05f)
        {
            combatContext.Movement.StartCombatDisplacement(lungeDir, finalDistance, duration);
        }
    }

    private Transform FindNearestFrontalTarget(float range, LayerMask enemyLayers)
    {
        int count = Physics.OverlapSphereNonAlloc(transform.position, range, softTargetBuffer, enemyLayers);
        Transform best = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider col = softTargetBuffer[i];
            if (col == null || col.transform.root == transform.root) continue;

            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null) dmg = col.GetComponent<IDamageable>();
            if (dmg == null || dmg.IsDead) continue;

            Transform candidate = (dmg is MonoBehaviour mb) ? mb.transform : col.transform;
            Vector3 toCand = candidate.position - transform.position;
            toCand.y = 0f;
            float dist = toCand.magnitude;
            if (dist < 0.1f) continue;

            float angle = Vector3.Angle(transform.forward, toCand / dist);
            if (angle <= 75f)
            {
                float score = dist + (angle * 0.03f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
        }
        return best;
    }

    private static MeleeComboStepData BuildFallbackStepData(int zeroIdx, CharacterCombatArchetype arch)
    {
        bool isFinisher = zeroIdx >= 2;
        return new MeleeComboStepData
        {
            stepLabel = $"Fallback Hit {zeroIdx + 1}",
            animSpeed = arch == CharacterCombatArchetype.HeavyBreaker ? 0.92f : 1.22f,
            damageMultiplier = isFinisher ? 1.4f : (zeroIdx == 1 ? 1.12f : 1.0f),
            staggerMultiplier = isFinisher ? 1.5f : 1.0f,
            radiusMultiplier = isFinisher ? 1.25f : 1.0f,
            lungeDistance = isFinisher ? 0.8f : 0.55f,
            lungeDuration = 0.11f,
            cameraShakeForce = isFinisher ? 0.45f : 0.08f,
            hitStopDuration = isFinisher ? 0.06f : 0.045f,
            grantsHyperArmor = false,
            hyperArmorDamageReduction = 0f
        };
    }
}
