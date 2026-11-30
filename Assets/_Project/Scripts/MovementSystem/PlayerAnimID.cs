using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// MovementSystem: Zero-GC cached Animator Parameter Hash registry & safe setters.
/// Caches parameter hash sets per RuntimeAnimatorController EntityId so SafeSet* never calls
/// Animator.parameters (which allocates a managed array on every invocation).
/// </summary>
public static class PlayerAnimID
{
    // === 1. Existing Base Parameters ===
    public static readonly int Speed = Animator.StringToHash("Speed");
    public static readonly int X = Animator.StringToHash("x");
    public static readonly int Y = Animator.StringToHash("y");
    public static readonly int InCombat = Animator.StringToHash("InCombat");
    public static readonly int Attack = Animator.StringToHash("Attack");
    public static readonly int Hurt = Animator.StringToHash("Hurt");
    public static readonly int Dodge = Animator.StringToHash("Dodge");

    // === 2. Extended Base Parameters ===
    public static readonly int IsMoving = Animator.StringToHash("IsMoving");
    public static readonly int IsGrounded = Animator.StringToHash("IsGrounded");
    public static readonly int ComboStep = Animator.StringToHash("ComboStep");
    public static readonly int ArchetypeID = Animator.StringToHash("ArchetypeID");
    public static readonly int Skill = Animator.StringToHash("Skill");
    public static readonly int Dead = Animator.StringToHash("Dead");
    public static readonly int IsGuarding = Animator.StringToHash("IsGuarding");
    public static readonly int Parry = Animator.StringToHash("Parry");
    public static readonly int Counter = Animator.StringToHash("Counter");
    public static readonly int Shockwave = Animator.StringToHash("Shockwave");

    // === 3. Standard State Names ===
    public const string STATE_IDLE = "Fight Idle";
    public const string STATE_ATTACK = "Attack";
    public const string STATE_SKILL = "Skill";
    public const string STATE_DODGE = "Dodge";

    private static readonly Dictionary<EntityId, HashSet<int>> ControllerParamCache = new Dictionary<EntityId, HashSet<int>>(8);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearCacheOnDomainReload()
    {
        ControllerParamCache.Clear();
    }

    public static bool HasParameter(Animator anim, int paramHash)
    {
        if (anim == null) return false;
        RuntimeAnimatorController ctrl = anim.runtimeAnimatorController;
        if (ctrl == null) return false;

        EntityId ctrlId = ctrl.GetEntityId();
        if (!ControllerParamCache.TryGetValue(ctrlId, out HashSet<int> hashes))
        {
            hashes = new HashSet<int>();
            AnimatorControllerParameter[] parameters = anim.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                hashes.Add(parameters[i].nameHash);
            }
            ControllerParamCache[ctrlId] = hashes;
        }

        return hashes.Contains(paramHash);
    }

    public static void InvalidateControllerCache(RuntimeAnimatorController controller)
    {
        if (controller != null)
        {
            ControllerParamCache.Remove(controller.GetEntityId());
        }
    }

    public static void SafeSetFloat(Animator anim, int paramHash, float value)
    {
        if (HasParameter(anim, paramHash)) anim.SetFloat(paramHash, value);
    }

    public static void SafeSetFloat(Animator anim, int paramHash, float value, float dampTime, float deltaTime)
    {
        if (HasParameter(anim, paramHash))
        {
            if (dampTime > 0.001f && deltaTime > 0f)
                anim.SetFloat(paramHash, value, dampTime, deltaTime);
            else
                anim.SetFloat(paramHash, value);
        }
    }

    public static void SafeSetBool(Animator anim, int paramHash, bool value)
    {
        if (HasParameter(anim, paramHash)) anim.SetBool(paramHash, value);
    }

    public static void SafeSetInt(Animator anim, int paramHash, int value)
    {
        if (HasParameter(anim, paramHash)) anim.SetInteger(paramHash, value);
    }

    public static void SafeSetTrigger(Animator anim, int paramHash)
    {
        if (HasParameter(anim, paramHash)) anim.SetTrigger(paramHash);
    }

    public static void SafeResetTrigger(Animator anim, int paramHash)
    {
        if (HasParameter(anim, paramHash)) anim.ResetTrigger(paramHash);
    }
}
