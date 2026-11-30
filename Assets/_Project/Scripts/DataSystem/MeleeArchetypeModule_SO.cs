using UnityEngine;

/// <summary>
/// DataSystem: Abstract Strategy Factory ScriptableObject for pluggable melee archetype extensions.
/// Attach any subclass (StrikerModule_SO, HeavyBruiserModule_SO, ParrySpecialistModule_SO) to CharacterData_SO
/// to extend melee combat mechanics without touching core scripts or creating a God Object.
/// </summary>
public abstract class MeleeArchetypeModule_SO : ScriptableObject
{
    [Header("Module Metadata")]
    [Tooltip("Human-readable archetype module name for UI/debug telemetry.")]
    public string moduleDisplayName = "Archetype Module";

    [TextArea(2, 3)]
    public string moduleSummary = "Plug-in melee extension hooks.";

    /// <summary>
    /// Instantiates one lightweight, pre-allocated runtime module per player instance in Awake().
    /// </summary>
    public abstract IMeleeArchetypeModule CreateRuntimeModule();
}

/// <summary>
/// Base helper class with empty virtual hooks so concrete archetype modules only override what they need.
/// </summary>
public abstract class MeleeArchetypeModuleBase : IMeleeArchetypeModule
{
    protected PlayerCombatContext Context { get; private set; }

    public virtual void Initialize(PlayerCombatContext ctx) => Context = ctx;
    public virtual void Tick(float deltaTime) { }
    public virtual void OnComboStepBegin(int stepIndex, ref MeleeStepRuntimeParams stepParams) { }
    public virtual void ModifyOutgoingDamage(ref DamageInfo info) { }
    public virtual void OnHitConfirmed(in DamageInfo info, in DamageResult result) { }
    public virtual void OnPerfectDodge(in DamageInfo incomingAttack) { }
    public virtual void OnPerfectParry(in DamageInfo incomingAttack) { }
    public virtual void OnSurroundedAlert(int nearbyEnemyCount) { }
    public virtual void OnReset() { }
}
