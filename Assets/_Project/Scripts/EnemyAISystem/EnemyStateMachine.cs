using System.Collections;
using UnityEngine;

// =========================================================================
// STATE PATTERN CLASSES (PRE-ALLOCATED PER ENEMY — ZERO-GC TRANSITIONS)
// - State-transition hysteresis & minimum dwell times eliminate frame-by-frame
//   Chase <-> OrbitWait <-> Idle flipping and walk-animation stuttering.
// - Throttled NavMesh repathing (0.18s-0.35s) with destination-delta deadzone
//   eliminates per-frame pathfinding spikes and slow braking shuffles.
// - OrbitWaitState integrates with EnemyAttackDirector so waiting mobs circle
//   smoothly around the outer engagement ring while staying in InCombat stance.
// =========================================================================

public abstract class EnemyState
{
    protected EnemyController enemy;
    protected float stateEnterTime;

    public EnemyState(EnemyController enemy)
    {
        this.enemy = enemy;
    }

    public virtual void Enter()
    {
        stateEnterTime = Time.time;
    }

    public abstract void Tick();
    public virtual void Exit() { }

    protected bool HasMetDwellTime(float minDwellSeconds)
    {
        return (Time.time - stateEnterTime) >= minDwellSeconds;
    }
}

public class IdleState : EnemyState
{
    private const float MinIdleDwell = 0.25f;

    public IdleState(EnemyController enemy) : base(enemy) { }

    public override void Enter()
    {
        base.Enter();
        enemy.StopMovement();
    }

    public override void Tick()
    {
        if (!HasMetDwellTime(MinIdleDwell)) return;

        if (enemy.IsPlayerInVision())
        {
            enemy.TransitionTo(enemy.ChaseStateInstance);
        }
    }
}

public class ChaseState : EnemyState
{
    private float nextRepathTime = 0f;
    private Vector3 lastDestination;
    private bool hasIssuedDestination;

    private const float RepathInterval = 0.18f;
    private const float MinChaseDwellBeforeOrbit = 0.30f;
    private const float MinChaseDwellBeforeLostSight = 0.50f;
    private const float MinDestinationDeltaSqr = 0.20f * 0.20f;

    public ChaseState(EnemyController enemy) : base(enemy) { }

    public override void Enter()
    {
        base.Enter();
        nextRepathTime = 0f;
        hasIssuedDestination = false;
        enemy.RestoreCombatStoppingDistance();

        if (enemy.PlayerTransform != null)
        {
            lastDestination = enemy.PlayerTransform.position;
            hasIssuedDestination = true;
            enemy.MoveTo(lastDestination);
            nextRepathTime = Time.time + RepathInterval;
        }
    }

    public override void Tick()
    {
        if (enemy.PlayerTransform == null) return;

        if (enemy.IsPlayerInAttackRange())
        {
            // Request an Anti-Gank Attack Token before entering AttackState; otherwise orbit/strafe cleanly
            EnemyAttackDirector director = EnemyAttackDirector.EnsureInstance();
            float extraLead = 0f;
            if (director == null || director.TryRequestAttackToken(enemy, out extraLead))
            {
                enemy.AttackStateInstance.SetPendingExtraTelegraph(extraLead);
                enemy.TransitionTo(enemy.AttackStateInstance);
                return;
            }

            if (HasMetDwellTime(MinChaseDwellBeforeOrbit))
            {
                enemy.TransitionTo(enemy.OrbitWaitStateInstance);
                return;
            }

            // Still inside minimum chase dwell: face player calmly instead of rapid state ping-pong
            enemy.StopMovement();
            enemy.RotateTowards(enemy.PlayerTransform.position);
            return;
        }

        // Hysteresis on vision loss (1.18x visionRange) + minimum dwell prevents Chase <-> Idle flicker at vision edge
        if (HasMetDwellTime(MinChaseDwellBeforeLostSight) && !enemy.IsPlayerInVisionWithHysteresis())
        {
            enemy.TransitionTo(enemy.CreateLostSightState());
            return;
        }

        if (Time.time >= nextRepathTime)
        {
            nextRepathTime = Time.time + RepathInterval;
            Vector3 targetPos = enemy.PlayerTransform.position;
            if (!hasIssuedDestination || (targetPos - lastDestination).sqrMagnitude >= MinDestinationDeltaSqr)
            {
                lastDestination = targetPos;
                hasIssuedDestination = true;
                enemy.MoveTo(targetPos);
            }
        }
    }
}

/// <summary>
/// Anti-Gank Engagement Ring State: Waiting mobs strafe smoothly around the player until
/// EnemyAttackDirector grants an Attack Token. Uses minimum dwell hysteresis and reduced
/// stoppingDistance so the NavMeshAgent never micro-brakes or stutters its walk animation.
/// </summary>
public class OrbitWaitState : EnemyState
{
    private float nextTokenCheckTime = 0f;
    private float nextOrbitRepathTime = 0f;
    private Vector3 lastOrbitDest;
    private bool hasOrbitDest;

    private const float MinOrbitDwellBeforeChase = 0.65f;
    private const float TokenCheckInterval = 0.20f;
    private const float OrbitRepathInterval = 0.35f;
    private const float MinOrbitDestDeltaSqr = 0.65f * 0.65f;

    public OrbitWaitState(EnemyController enemy) : base(enemy) { }

    public override void Enter()
    {
        base.Enter();
        nextTokenCheckTime = Time.time + 0.20f;
        nextOrbitRepathTime = 0f;
        hasOrbitDest = false;
        enemy.ConfigureOrbitMovementMode(true);
    }

    public override void Exit()
    {
        enemy.ConfigureOrbitMovementMode(false);
    }

    public override void Tick()
    {
        if (enemy.PlayerTransform == null) return;

        enemy.RotateTowards(enemy.PlayerTransform.position);

        float dist = enemy.GetHorizontalDistanceToPlayer();
        float chaseBreakoutDist = enemy.AttackRange + 4.8f;

        // Hysteresis: only drop back to Chase if player moved far away OR minimum dwell has elapsed
        if (dist > chaseBreakoutDist && HasMetDwellTime(0.30f))
        {
            enemy.TransitionTo(enemy.ChaseStateInstance);
            return;
        }

        if (Time.time >= nextTokenCheckTime)
        {
            nextTokenCheckTime = Time.time + TokenCheckInterval;
            EnemyAttackDirector director = EnemyAttackDirector.EnsureInstance();
            float extraLead = 0f;
            if (director == null || director.TryRequestAttackToken(enemy, out extraLead))
            {
                if (dist <= enemy.AttackRange * 1.25f)
                {
                    enemy.AttackStateInstance.SetPendingExtraTelegraph(extraLead);
                    enemy.TransitionTo(enemy.AttackStateInstance);
                    return;
                }
                else if (HasMetDwellTime(MinOrbitDwellBeforeChase))
                {
                    // Release token if we drifted out of swing range and chase cleanly back in
                    if (director != null) director.ReleaseAttackToken(enemy);
                    enemy.TransitionTo(enemy.ChaseStateInstance);
                    return;
                }
                else
                {
                    if (director != null) director.ReleaseAttackToken(enemy);
                }
            }
        }

        if (Time.time >= nextOrbitRepathTime)
        {
            nextOrbitRepathTime = Time.time + OrbitRepathInterval;
            EnemyAttackDirector director = EnemyAttackDirector.Instance;
            Vector3 orbitPos = director != null
                ? director.ComputeOrbitSlotPosition(enemy, enemy.PlayerTransform)
                : enemy.transform.position;

            // Only issue a new path when the orbit slot shifted meaningfully (prevents tiny shuffling steps)
            Vector3 toSlot = orbitPos - enemy.transform.position;
            toSlot.y = 0f;
            if (toSlot.sqrMagnitude > 0.55f * 0.55f)
            {
                if (!hasOrbitDest || (orbitPos - lastOrbitDest).sqrMagnitude >= MinOrbitDestDeltaSqr)
                {
                    lastOrbitDest = orbitPos;
                    hasOrbitDest = true;
                    enemy.MoveToOrbitPoint(orbitPos);
                }
            }
            else
            {
                enemy.StopMovement();
            }
        }
    }
}

public class AttackState : EnemyState
{
    private float nextAttackTime = 0f;
    private float pendingExtraTelegraph = 0f;
    private Coroutine attackRoutine;

    public AttackState(EnemyController enemy) : base(enemy) { }

    public void SetPendingExtraTelegraph(float extraSec)
    {
        pendingExtraTelegraph = Mathf.Max(0f, extraSec);
    }

    public override void Enter()
    {
        base.Enter();
        enemy.StopMovement();
        ExecuteComboAttack();
    }

    public override void Tick()
    {
        if (enemy.PlayerTransform == null) return;

        enemy.RotateTowards(enemy.PlayerTransform.position);

        if (enemy.IsAttacking) return;

        // Hysteresis margin (1.30x) prevents Attack <-> Chase oscillation on the edge of swing range
        if (enemy.GetHorizontalDistanceToPlayer() > enemy.AttackRange * 1.30f)
        {
            enemy.TransitionTo(enemy.ChaseStateInstance);
            return;
        }

        if (Time.time >= nextAttackTime)
        {
            // Re-validate Attack Token before starting a follow-up swing
            EnemyAttackDirector director = EnemyAttackDirector.EnsureInstance();
            float extraLead = 0f;
            if (director == null || director.TryRequestAttackToken(enemy, out extraLead))
            {
                pendingExtraTelegraph = extraLead;
                ExecuteComboAttack();
            }
            else
            {
                enemy.TransitionTo(enemy.OrbitWaitStateInstance);
            }
        }
    }

    private void ExecuteComboAttack()
    {
        nextAttackTime = Time.time + enemy.AttackCooldown;

        if (enemy.PlayerTransform != null)
        {
            Vector3 lookDir = enemy.PlayerTransform.position - enemy.transform.position;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.001f)
            {
                enemy.transform.rotation = Quaternion.LookRotation(lookDir.normalized);
            }
        }

        if (attackRoutine != null)
            enemy.StopCoroutine(attackRoutine);
        attackRoutine = enemy.StartCoroutine(ComboDurationRoutine());
    }

    private IEnumerator ComboDurationRoutine()
    {
        enemy.SetAttackingState(true);
        float extraLead = pendingExtraTelegraph;
        pendingExtraTelegraph = 0f;

        if (enemy.EnableBossThreeAttackPatterns)
        {
            yield return enemy.StartCoroutine(enemy.ExecuteNextBossSpecialPatternRoutine());
            FinishAttackCycle();
            yield break;
        }

        if (enemy.IsRangedEnemy)
        {
            float aimElapsed = 0f;
            float aimDur = Mathf.Max(0.3f, enemy.RangedAimTelegraphDuration + extraLead);
            enemy.FlashTelegraphColor(true);
            while (aimElapsed < aimDur && !enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted)
            {
                aimElapsed += Time.deltaTime;
                enemy.SetRangedAimLineVisible(true);
                if (enemy.PlayerTransform != null)
                    enemy.RotateTowards(enemy.PlayerTransform.position);
                yield return null;
            }
            enemy.SetRangedAimLineVisible(false);
            enemy.FlashTelegraphColor(false);

            if (!enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted)
            {
                if (enemy.Animator != null)
                {
                    enemy.Animator.ResetTrigger(EnemyController.AnimHurtHash);
                    enemy.Animator.SetTrigger(EnemyController.AnimAttackHash);
                }
                else
                {
                    enemy.FireEnemyRangedProjectileWithVFX();
                }
            }

            float recoveryDur = Mathf.Max(0.75f, enemy.AttackCooldown * 0.80f);
            float t = 0f;
            while (t < recoveryDur && !enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted)
            {
                t += Time.deltaTime;
                yield return null;
            }
            FinishAttackCycle();
            yield break;
        }

        float telegraphDur = (enemy.EnableAttackTelegraph ? enemy.AttackTelegraphDuration : 0f) + extraLead;
        if (telegraphDur > 0.02f)
        {
            enemy.FlashTelegraphColor(true);
            float t = 0f;
            while (t < telegraphDur && !enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted)
            {
                t += Time.deltaTime;
                yield return null;
            }
            enemy.FlashTelegraphColor(false);
        }

        if (!enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted && enemy.Animator != null)
        {
            enemy.Animator.ResetTrigger(EnemyController.AnimHurtHash);
            enemy.Animator.SetTrigger(EnemyController.AnimAttackHash);
        }

        float postWait = Mathf.Max(0.75f, enemy.AttackCooldown * 0.80f);
        float elapsed = 0f;
        while (elapsed < postWait && !enemy.IsDead && !enemy.IsStunned && !enemy.IsParryInterrupted)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        FinishAttackCycle();
    }

    private void FinishAttackCycle()
    {
        enemy.SetRangedAimLineVisible(false);
        enemy.HideBossAoEWarningRing();
        enemy.SetAttackingState(false);
        if (EnemyAttackDirector.Instance != null)
            EnemyAttackDirector.Instance.ReleaseAttackToken(enemy);
        attackRoutine = null;
    }

    public override void Exit()
    {
        if (attackRoutine != null)
        {
            enemy.StopCoroutine(attackRoutine);
            attackRoutine = null;
        }
        enemy.FlashTelegraphColor(false);
        enemy.HideBossAoEWarningRing();
        enemy.SetRangedAimLineVisible(false);
        enemy.SetAttackingState(false);
        if (EnemyAttackDirector.Instance != null)
            EnemyAttackDirector.Instance.ReleaseAttackToken(enemy);
    }
}

public class ReturnState : EnemyState
{
    public ReturnState(EnemyController enemy) : base(enemy) { }

    public override void Enter()
    {
        base.Enter();
        enemy.RestoreCombatStoppingDistance();
        enemy.MoveTo(enemy.SpawnPosition);
    }

    public override void Tick()
    {
        if (HasMetDwellTime(0.25f) && enemy.IsPlayerInVision())
        {
            enemy.TransitionTo(enemy.ChaseStateInstance);
            return;
        }

        if (enemy.HasReachedDestination())
        {
            enemy.TransitionTo(enemy.IdleStateInstance);
        }
    }
}

public class PatrolState : EnemyState
{
    private int currentPointIndex = 0;

    public PatrolState(EnemyController enemy) : base(enemy) { }

    public override void Enter()
    {
        base.Enter();
        enemy.RestoreCombatStoppingDistance();
        MoveToNextPatrolPoint();
    }

    public override void Tick()
    {
        if (HasMetDwellTime(0.25f) && enemy.IsPlayerInVision())
        {
            enemy.TransitionTo(enemy.ChaseStateInstance);
            return;
        }

        if (enemy.HasReachedDestination())
        {
            MoveToNextPatrolPoint();
        }
    }

    private void MoveToNextPatrolPoint()
    {
        if (enemy.PatrolPoints == null || enemy.PatrolPoints.Length == 0) return;

        Transform pt = enemy.PatrolPoints[currentPointIndex];
        if (pt != null)
        {
            enemy.MoveTo(pt.position);
        }
        currentPointIndex = (currentPointIndex + 1) % enemy.PatrolPoints.Length;
    }
}
