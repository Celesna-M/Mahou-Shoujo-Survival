using UnityEngine;

/// <summary>
/// DataSystem: Parry Specialist Plug-In Module (Future Duellist Archetype).
/// - Expands Perfect Parry window and resets parry tap cooldown on every successful Deflect (multi-parry chains!).
/// - Deals massive Boss Stagger burst and empowers Riposte damage after any Perfect Parry.
/// </summary>
[CreateAssetMenu(fileName = "ArchetypeModule_ParrySpecialist", menuName = "StellaClash/Combat/Modules/Parry Specialist Module", order = 22)]
public class ParrySpecialistModule_SO : MeleeArchetypeModule_SO
{
    [Header("Parry Specialist Tuning")]
    [Tooltip("Extra seconds added to the base Perfect Parry timing window.")]
    [Range(0f, 0.16f)] public float bonusParryWindowSeconds = 0.08f;

    [Tooltip("Damage multiplier bonus for Counter-Riposte strikes after a Perfect Parry.")]
    [Min(1.0f)] public float riposteDamageBonus = 1.45f;

    [Tooltip("Stagger multiplier bonus on Counter-Riposte strikes.")]
    [Min(1.0f)] public float riposteStaggerBonus = 1.75f;

    [Tooltip("Extra Boss/Elite Stagger burst applied directly on deflect.")]
    [Min(0f)] public float extraDeflectStaggerBurst = 25f;

    public override IMeleeArchetypeModule CreateRuntimeModule() => new RuntimeParrySpecialistModule(this);

    private sealed class RuntimeParrySpecialistModule : MeleeArchetypeModuleBase
    {
        private readonly ParrySpecialistModule_SO cfg;
        private bool riposteEmpowered;

        public RuntimeParrySpecialistModule(ParrySpecialistModule_SO config)
        {
            cfg = config;
        }

        public override void Initialize(PlayerCombatContext ctx)
        {
            base.Initialize(ctx);
            if (ctx?.Defense != null)
            {
                ctx.Defense.SetBonusParryWindow(cfg.bonusParryWindowSeconds);
                ctx.Defense.SetBonusParryStaggerBurst(cfg.extraDeflectStaggerBurst);
            }
        }

        public override void OnPerfectParry(in DamageInfo incomingAttack)
        {
            riposteEmpowered = true;
            if (Context?.Defense != null)
            {
                Context.Defense.ResetParryTapCooldown();
            }
        }

        public override void ModifyOutgoingDamage(ref DamageInfo info)
        {
            if (riposteEmpowered && info.kind == AttackKind.CounterRiposte)
            {
                info.damage *= cfg.riposteDamageBonus;
                info.staggerMultiplier *= cfg.riposteStaggerBonus;
                riposteEmpowered = false;
            }
        }

        public override void OnReset()
        {
            riposteEmpowered = false;
        }
    }
}
