using UnityEngine;

/// <summary>
/// EnemyAISystem: Concrete Minion Enemy Subclass demonstrating OOP Inheritance & Polymorphism over EnemyController.
/// - Inherits full NavMeshAgent + FSM (EnemyStateMachine) combat pipeline from EnemyController.
/// - Overrides incoming damage scaling so Burning minions suffer amplified combo damage.
/// </summary>
public class MinionEnemyController : EnemyController
{
    [Header("Minion Subclass Modifiers (OOP Polymorphism)")]
    [Tooltip("Bonus damage multiplier taken while afflicted with Burn status effect.")]
    [Range(1.0f, 1.8f)] [SerializeField] private float burningDamageAmplifier = 1.25f;

    protected override float ComputeIncomingDamageMultiplier(in DamageInfo info)
    {
        return IsBurning ? burningDamageAmplifier : 1.0f;
    }
}
