using UnityEngine;

/// <summary>
/// DataSystem: Fast Striker Plug-In Module (e.g., Hikari).
/// - Stacking Momentum attack speed (+5% per hit up to 3 stacks, decays after 3.5s).
/// - Extended gap-close lunge on Opening Hit 1.
/// - Perfect Dodge grants bonus stamina and empowers the next Counter-Slash with extra speed & damage.
/// </summary>
[CreateAssetMenu(fileName = "ArchetypeModule_FastStriker", menuName = "StellaClash/Combat/Modules/Fast Striker Module", order = 20)]
public class StrikerModule_SO : MeleeArchetypeModule_SO
{
    [Header("Fast Striker Tuning")]
    [Tooltip("Bonus attack speed multiplier added per confirmed melee hit (stacks up to maxMomentumStacks).")]
    [Range(0f, 0.15f)] public float speedBonusPerStack = 0.05f;

    [Tooltip("Maximum Momentum stacks.")]
    [Range(1, 6)] public int maxMomentumStacks = 3;

    [Tooltip("Seconds without landing a hit before Momentum stacks decay.")]
    [Min(1f)] public float momentumDecaySeconds = 3.5f;

    [Tooltip("Extra gap-close lunge distance (meters) added to Combo Hit 1.")]
    [Min(0f)] public float hit1BonusLunge = 0.35f;

    [Tooltip("Bonus stamina restored on top of base Perfect Dodge refund.")]
    [Min(0f)] public float perfectDodgeExtraStamina = 12f;

    [Tooltip("Bonus damage multiplier applied to Counter-Attacks after a Perfect Dodge.")]
    [Min(1.0f)] public float shadowCounterDamageMultiplier = 1.25f;

    public override IMeleeArchetypeModule CreateRuntimeModule() => new RuntimeStrikerModule(this);

    private sealed class RuntimeStrikerModule : MeleeArchetypeModuleBase
    {
        private readonly StrikerModule_SO cfg;
        private int momentumStacks;
        private float momentumTimer;
        private bool shadowCounterEmpowered;

        public RuntimeStrikerModule(StrikerModule_SO config)
        {
            cfg = config;
        }

        public override void Tick(float deltaTime)
        {
            if (momentumStacks > 0)
            {
                momentumTimer -= deltaTime;
                if (momentumTimer <= 0f)
                {
                    momentumStacks = 0;
                }
            }
        }

        public override void OnComboStepBegin(int stepIndex, ref MeleeStepRuntimeParams stepParams)
        {
            stepParams.animSpeed *= 1f + (momentumStacks * cfg.speedBonusPerStack);
            if (stepIndex == 0)
            {
                stepParams.lungeDistance += cfg.hit1BonusLunge;
            }
        }

        public override void ModifyOutgoingDamage(ref DamageInfo info)
        {
            if (shadowCounterEmpowered && info.kind == AttackKind.CounterRiposte)
            {
                info.damage *= cfg.shadowCounterDamageMultiplier;
                shadowCounterEmpowered = false;
            }
        }

        public override void OnHitConfirmed(in DamageInfo info, in DamageResult result)
        {
            if (result.outcome == DamageOutcome.Hit || result.outcome == DamageOutcome.Killed)
            {
                momentumStacks = Mathf.Min(cfg.maxMomentumStacks, momentumStacks + 1);
                momentumTimer = cfg.momentumDecaySeconds;
            }
        }

        public override void OnPerfectDodge(in DamageInfo incomingAttack)
        {
            shadowCounterEmpowered = true;
            momentumStacks = cfg.maxMomentumStacks;
            momentumTimer = cfg.momentumDecaySeconds;

            if (Context?.Stamina != null && cfg.perfectDodgeExtraStamina > 0f)
            {
                Context.Stamina.AddStamina(cfg.perfectDodgeExtraStamina);
            }
        }

        public override void OnReset()
        {
            momentumStacks = 0;
            momentumTimer = 0f;
            shadowCounterEmpowered = false;
        }
    }
}
