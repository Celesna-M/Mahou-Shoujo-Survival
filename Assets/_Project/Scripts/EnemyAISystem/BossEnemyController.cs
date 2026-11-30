using UnityEngine;

/// <summary>
/// EnemyAISystem: Concrete Boss Enemy Subclass demonstrating OOP Inheritance & Polymorphism over EnemyController.
/// - Inherits full NavMeshAgent + FSM (EnemyStateMachine) combat pipeline from EnemyController.
/// - Overrides incoming damage scaling (armored while posture unbroken, vulnerable during Stagger Break)
///   and Phase 2 Enrage feedback.
/// </summary>
public class BossEnemyController : EnemyController
{
    [Header("Boss Subclass Modifiers (OOP Polymorphism)")]
    [Tooltip("Damage multiplier while the Boss's Stagger gauge is still unbroken (e.g., 0.85 = 15% posture armor).")]
    [Range(0.5f, 1.0f)] [SerializeField] private float unbrokenArmorMultiplier = 0.85f;

    [Tooltip("Bonus damage multiplier while the Boss is Stagger-Broken / Stunned.")]
    [Range(1.0f, 2.0f)] [SerializeField] private float stunnedVulnerabilityMultiplier = 1.35f;

    protected override float ComputeIncomingDamageMultiplier(in DamageInfo info)
    {
        return IsStunned ? stunnedVulnerabilityMultiplier : unbrokenArmorMultiplier;
    }

    protected override void OnEnterEnragedPhase()
    {
        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback(
                "!!",
                "PHASE 2 — ENRAGED!",
                0,
                new Color(1.0f, 0.22f, 0.36f, 1f),
                transform.position + Vector3.up * 2.3f);
        }
    }
}
