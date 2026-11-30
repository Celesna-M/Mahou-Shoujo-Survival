using UnityEngine;

/// <summary>
/// DataSystem: Heavy Bruiser Plug-In Module (e.g., Akane / HeavyBreaker).
/// - Grants Hyper-Armor (Poise + damage reduction) on Combo Finisher (Hit 3).
/// - Widens melee cleave radius and boosts Boss/Elite Stagger break damage.
/// - Emits a Seismic Shockwave pulse on Perfect Parry or Finisher when surrounded.
/// </summary>
[CreateAssetMenu(fileName = "ArchetypeModule_HeavyBruiser", menuName = "StellaClash/Combat/Modules/Heavy Bruiser Module", order = 21)]
public class HeavyBruiserModule_SO : MeleeArchetypeModule_SO
{
    [Header("Heavy Bruiser Tuning")]
    [Tooltip("Animator speed multiplier for heavier, weightier swings.")]
    [Range(0.7f, 1.1f)] public float heavyAnimSpeedMultiplier = 0.88f;

    [Tooltip("Melee cleave radius multiplier across all hits.")]
    [Min(1.0f)] public float cleaveRadiusMultiplier = 1.45f;

    [Tooltip("Boss/Elite Stagger multiplier bonus on all melee hits.")]
    [Min(1.0f)] public float staggerBonusMultiplier = 1.6f;

    [Tooltip("Damage reduction fraction (0-0.7) while Hyper-Armor is active on Combo Hit 3.")]
    [Range(0f, 0.7f)] public float finisherHyperArmorDR = 0.40f;

    [Tooltip("If true, landing a Perfect Parry always triggers a 360-degree Seismic Shockwave regardless of crowd count.")]
    public bool seismicShockwaveOnParry = true;

    public override IMeleeArchetypeModule CreateRuntimeModule() => new RuntimeHeavyBruiserModule(this);

    private sealed class RuntimeHeavyBruiserModule : MeleeArchetypeModuleBase
    {
        private readonly HeavyBruiserModule_SO cfg;

        public RuntimeHeavyBruiserModule(HeavyBruiserModule_SO config)
        {
            cfg = config;
        }

        public override void OnComboStepBegin(int stepIndex, ref MeleeStepRuntimeParams stepParams)
        {
            stepParams.animSpeed *= cfg.heavyAnimSpeedMultiplier;
            stepParams.hitRadius *= cfg.cleaveRadiusMultiplier;
            stepParams.staggerMultiplier *= cfg.staggerBonusMultiplier;

            if (stepIndex >= 2)
            {
                stepParams.grantsHyperArmor = true;
                stepParams.hyperArmorDamageReduction = Mathf.Max(stepParams.hyperArmorDamageReduction, cfg.finisherHyperArmorDR);
            }
        }

        public override void ModifyOutgoingDamage(ref DamageInfo info)
        {
            // BasicMelee & Finisher already received staggerBonusMultiplier in OnComboStepBegin;
            // apply here only for CounterRiposte so stagger is never double-multiplied (1.6x, not 2.56x).
            if (info.kind == AttackKind.CounterRiposte)
            {
                info.staggerMultiplier *= cfg.staggerBonusMultiplier;
            }
        }

        public override void OnPerfectParry(in DamageInfo incomingAttack)
        {
            if (cfg.seismicShockwaveOnParry && Context?.Defense != null)
            {
                Context.Defense.TriggerFreeShockwavePulse(incomingAttack.hitPoint);
            }
        }
    }
}
