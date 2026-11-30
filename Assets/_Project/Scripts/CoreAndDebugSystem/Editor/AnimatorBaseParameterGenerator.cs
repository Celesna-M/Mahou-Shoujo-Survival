#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// CoreAndDebugSystem (Editor Tool): HoYoverse / AAA Standard Animator Controller Generator & Polisher.
/// - Tools > StellaClash > Create New Character Animator (With Base Parameters)
/// - Assets > StellaClash > Apply Base Parameters To Selected Animator
/// - Tools > StellaClash > Polish All Project Animator Controllers (HoYoverse Standard)
/// </summary>
public static class AnimatorBaseParameterGenerator
{
    private struct ParamSpec
    {
        public string name;
        public AnimatorControllerParameterType type;

        public ParamSpec(string name, AnimatorControllerParameterType type)
        {
            this.name = name;
            this.type = type;
        }
    }

    private static readonly ParamSpec[] BaseParameters = new ParamSpec[]
    {
        new ParamSpec("Speed", AnimatorControllerParameterType.Float),
        new ParamSpec("x", AnimatorControllerParameterType.Float),
        new ParamSpec("y", AnimatorControllerParameterType.Float),
        new ParamSpec("InCombat", AnimatorControllerParameterType.Bool),
        new ParamSpec("Attack", AnimatorControllerParameterType.Trigger),
        new ParamSpec("Hurt", AnimatorControllerParameterType.Trigger),
        new ParamSpec("Dodge", AnimatorControllerParameterType.Trigger),
        new ParamSpec("IsMoving", AnimatorControllerParameterType.Bool),
        new ParamSpec("IsGrounded", AnimatorControllerParameterType.Bool),
        new ParamSpec("ComboStep", AnimatorControllerParameterType.Int),
        new ParamSpec("ArchetypeID", AnimatorControllerParameterType.Int),
        new ParamSpec("Skill", AnimatorControllerParameterType.Trigger),
        new ParamSpec("Dead", AnimatorControllerParameterType.Trigger)
    };

    [MenuItem("Tools/StellaClash/Create New Character Animator (With Base Parameters)", false, 20)]
    public static void CreateNewBaseCharacterAnimator()
    {
        string path = EditorUtility.SaveFilePanelInProject(
            "Create Character Animator Controller",
            "AC_NewCharacter",
            "controller",
            "Choose a folder for the new HoYoverse-standard Character Animator Controller"
        );

        if (string.IsNullOrEmpty(path)) return;

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        ApplyBaseParametersToController(controller);
        CreateDefaultStarterStates(controller);

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Selection.activeObject = controller;

        Debug.Log($"<color=#40FF80>[StellaClash]</color> Created HoYoverse-standard Animator Controller '{controller.name}' with 13 Base Parameters & snappy transitions!");
    }

    [MenuItem("Assets/StellaClash/Apply Base Parameters To Selected Animator (Remove Execute & Add Skill)", false, 21)]
    public static void ApplyToSelectedAnimators()
    {
        Object[] selected = Selection.objects;
        int updatedCount = 0;

        foreach (Object obj in selected)
        {
            if (obj is AnimatorController controller)
            {
                ApplyBaseParametersToController(controller);
                EditorUtility.SetDirty(controller);
                updatedCount++;
            }
        }

        if (updatedCount > 0)
        {
            AssetDatabase.SaveAssets();
            Debug.Log($"<color=#40FF80>[StellaClash]</color> Updated Base Parameters on {updatedCount} Animator Controller(s).");
        }
        else
        {
            EditorUtility.DisplayDialog("StellaClash Animator Tool", "Select one or more AnimatorController (.controller) assets in the Project window first.", "OK");
        }
    }

    [MenuItem("Assets/StellaClash/Apply Base Parameters To Selected Animator (Remove Execute & Add Skill)", true)]
    private static bool ValidateApplyToSelectedAnimators()
    {
        return Selection.activeObject is AnimatorController;
    }

    /// <summary>
    /// One-click native Unity API polisher for all 4 project Animator Controllers:
    /// - Wires missing Dodge / Skill / Hurt / Dead states + snappy AnyState transitions (0.05s-0.08s, canTransitionToSelf=false).
    /// - Adds direct Locomotion -> Cross Punch, removes duplicate Fight Idle exit, adds direct Fight Idle -> Locomotion.
    /// - Adds early movement-cancel recovery transitions on Attack/Skill states.
    /// - Adds Standard Run -> Zombie Attack + Hurt on Shibahu.controller, and ready -> attack1 on Boss Asuka's AC_Enemy.controller.
    /// - Strips orphan unused BlendTree sub-assets safely using AssetDatabase.
    /// </summary>
    [MenuItem("Tools/StellaClash/Polish All Project Animator Controllers (HoYoverse Standard)", false, 22)]
    public static void PolishAllProjectAnimatorControllers()
    {
        int polished = 0;

        var melee = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/_Project/Art/Animations/AC_Player_Combat.controller");
        if (melee != null)
        {
            PolishPlayerMeleeController(melee);
            EditorUtility.SetDirty(melee);
            polished++;
        }

        var ranged = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/_Project/Art/Animations/New Folder/New Animator Controller.controller");
        if (ranged != null)
        {
            PolishPlayerRangedController(ranged);
            EditorUtility.SetDirty(ranged);
            polished++;
        }

        var shibahu = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/_Project/Prefabs/Shibahu.controller");
        if (shibahu != null)
        {
            PolishShibahuController(shibahu);
            EditorUtility.SetDirty(shibahu);
            polished++;
        }

        var asuka = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/ThirdParty/asuka-langley-sohryu/source/AC_Enemy.controller");
        if (asuka != null)
        {
            PolishBossAsukaController(asuka);
            EditorUtility.SetDirty(asuka);
            polished++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"<color=#40FF90>[AnimationPolish]</color> Polished {polished} Animator Controller(s) to HoYoverse AAA standard (States, Transitions, InterruptionSource, and Orphan BlendTree cleanup)!");
    }

    // =========================================================================
    // CONTROLLER-SPECIFIC POLISHERS (100% NATIVE UNITY SERIALIZATION SAFE)
    // =========================================================================

    private static void PolishPlayerMeleeController(AnimatorController ctrl)
    {
        ApplyBaseParametersToController(ctrl);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState loco = FindState(sm, "Locomotion");
        AnimatorState fightIdle = FindState(sm, "Fight Idle");
        AnimatorState crossPunch = FindState(sm, "Cross Punch");
        AnimatorState hookPunch = FindState(sm, "Hook Punch");
        AnimatorState uppercut = FindState(sm, "Surprise Uppercut");
        AnimatorState fightToStand = FindState(sm, "Fight Idle To Standing Idle");

        // 1. Direct Locomotion -> Cross Punch on Attack (removes ~0.37s stance-entry lag!)
        if (loco != null && crossPunch != null && !HasTransitionTo(loco, crossPunch))
        {
            var t = loco.AddTransition(crossPunch);
            t.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
            t.hasExitTime = false;
            t.duration = 0.06f;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }

        // 2. Remove duplicate Fight Idle -> Fight Idle To Standing Idle and add snappy Fight Idle -> Locomotion
        if (fightIdle != null && fightToStand != null)
        {
            bool keptOne = false;
            foreach (var tr in fightIdle.transitions)
            {
                if (tr.destinationState == fightToStand)
                {
                    if (!keptOne)
                    {
                        tr.hasExitTime = false;
                        tr.duration = 0.10f;
                        tr.conditions = new AnimatorCondition[] { new AnimatorCondition { mode = AnimatorConditionMode.IfNot, parameter = "InCombat", threshold = 0f } };
                        keptOne = true;
                    }
                    else
                    {
                        fightIdle.RemoveTransition(tr);
                    }
                }
            }
        }

        if (fightIdle != null && loco != null && !HasTransitionTo(fightIdle, loco))
        {
            var t = fightIdle.AddTransition(loco);
            t.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
            t.hasExitTime = false;
            t.duration = 0.08f;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }

        // 3. Add early movement-cancel exits out of melee attacks -> Locomotion
        AddEarlyMoveCancelExit(crossPunch, loco, 0.72f, 0.10f);
        AddEarlyMoveCancelExit(hookPunch, loco, 0.72f, 0.10f);
        AddEarlyMoveCancelExit(uppercut, loco, 0.75f, 0.12f);

        // 4. Ensure Dodge, Skill, Dead states exist (using safe existing motions as placeholders until dedicated clips are added)
        Motion runClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Standard Run.anim");
        Motion uppercutClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Surprise Uppercut.anim");
        Motion hurtClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Medium Hit To Head.anim");

        EnsureAnyStateAction(sm, "Dodge", "Dodge", runClip, 1.8f, loco, 0.05f, 0.80f, 0.08f, isTerminal: false, new Vector3(580, 120, 0));
        EnsureAnyStateAction(sm, "Skill", "Skill", uppercutClip, 1.4f, loco, 0.06f, 0.85f, 0.10f, isTerminal: false, new Vector3(580, 200, 0));
        EnsureAnyStateAction(sm, "Dead", "Dead", hurtClip, 0.6f, null, 0.08f, 1.0f, 0.10f, isTerminal: true, new Vector3(580, 280, 0));

        // 5. Strip orphan empty BlendTrees not referenced by any state
        RemoveOrphanBlendTrees(ctrl);
    }

    private static void PolishPlayerRangedController(AnimatorController ctrl)
    {
        ApplyBaseParametersToController(ctrl);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState loco = FindState(sm, "Locomotion");
        AnimatorState shoot1 = FindState(sm, "SHOOT1");
        AnimatorState shoot2 = FindState(sm, "SHOOT2");
        AnimatorState sBeam = FindState(sm, "S beam");

        // Early movement-cancel exits after shot/beam release
        AddEarlyMoveCancelExit(shoot1, loco, 0.65f, 0.10f);
        AddEarlyMoveCancelExit(shoot2, loco, 0.75f, 0.10f);
        AddEarlyMoveCancelExit(sBeam, loco, 0.85f, 0.12f);

        // Ensure Dodge, Hurt, Dead states exist
        Motion runClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Standard Run.anim");
        Motion hurtClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Medium Hit To Head.anim");

        EnsureAnyStateAction(sm, "Dodge", "Dodge", runClip, 1.8f, loco, 0.05f, 0.80f, 0.08f, isTerminal: false, new Vector3(560, 180, 0));
        EnsureAnyStateAction(sm, "Hurt", "Hurt", hurtClip, 1.2f, loco, 0.05f, 0.85f, 0.08f, isTerminal: false, new Vector3(560, 260, 0));
        EnsureAnyStateAction(sm, "Dead", "Dead", hurtClip, 0.6f, null, 0.08f, 1.0f, 0.10f, isTerminal: true, new Vector3(560, 340, 0));

        RemoveOrphanBlendTrees(ctrl);
    }

    private static void PolishShibahuController(AnimatorController ctrl)
    {
        EnsureParameter(ctrl, "Hurt", AnimatorControllerParameterType.Trigger);
        EnsureParameter(ctrl, "InCombat", AnimatorControllerParameterType.Bool);

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState run = FindState(sm, "Standard Run");
        AnimatorState idle = FindState(sm, "Take 001 0");
        AnimatorState attack = FindState(sm, "Zombie Attack");

        // Direct Standard Run -> Zombie Attack so enemy never pauses to idle before swinging
        if (run != null && attack != null && !HasTransitionTo(run, attack))
        {
            var t = run.AddTransition(attack);
            t.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
            t.hasExitTime = false;
            t.duration = 0.08f;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }

        // Fast Attack -> Standard Run when chasing
        if (attack != null && run != null && !HasTransitionTo(attack, run))
        {
            var t = attack.AddTransition(run);
            t.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
            t.hasExitTime = true;
            t.exitTime = 0.82f;
            t.duration = 0.10f;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }

        // Optional Hurt reaction state
        Motion hurtClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Project/Art/Animations/60 fps/Medium Hit To Head.anim");
        EnsureAnyStateAction(sm, "Hurt", "Hurt", hurtClip, 1.3f, idle, 0.05f, 0.82f, 0.10f, isTerminal: false, new Vector3(520, 140, 0));
    }

    private static void PolishBossAsukaController(AnimatorController ctrl)
    {
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState ready = FindState(sm, "ready");
        AnimatorState attack1 = FindState(sm, "attack1");

        // Direct ready -> attack1 so Boss Asuka can swing immediately from idle
        if (ready != null && attack1 != null && !HasTransitionTo(ready, attack1))
        {
            var t = ready.AddTransition(attack1);
            t.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
            t.hasExitTime = false;
            t.duration = 0.06f;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private static AnimatorState FindState(AnimatorStateMachine sm, string name)
    {
        foreach (var cs in sm.states)
        {
            if (cs.state != null && cs.state.name == name) return cs.state;
        }
        return null;
    }

    private static bool HasTransitionTo(AnimatorState src, AnimatorState dst)
    {
        if (src == null || dst == null) return false;
        foreach (var tr in src.transitions)
        {
            if (tr.destinationState == dst) return true;
        }
        return false;
    }

    private static void AddEarlyMoveCancelExit(AnimatorState src, AnimatorState loco, float exitTime, float dur)
    {
        if (src == null || loco == null) return;
        foreach (var tr in src.transitions)
        {
            if (tr.destinationState == loco && tr.conditions != null && tr.conditions.Length > 0)
                return;
        }
        var cancel = src.AddTransition(loco);
        cancel.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
        cancel.hasExitTime = true;
        cancel.exitTime = exitTime;
        cancel.duration = dur;
        cancel.interruptionSource = TransitionInterruptionSource.Destination;
    }

    private static void EnsureAnyStateAction(
        AnimatorStateMachine sm,
        string stateName,
        string triggerParam,
        Motion motion,
        float speed,
        AnimatorState returnState,
        float enterDur,
        float exitTime,
        float exitDur,
        bool isTerminal,
        Vector3 pos)
    {
        AnimatorState st = FindState(sm, stateName);
        if (st == null)
        {
            st = sm.AddState(stateName, pos);
            st.motion = motion;
            st.speed = speed;
        }

        bool hasAny = false;
        foreach (var at in sm.anyStateTransitions)
        {
            if (at.destinationState == st)
            {
                at.hasExitTime = false;
                at.duration = enterDur;
                at.canTransitionToSelf = false;
                at.interruptionSource = TransitionInterruptionSource.Destination;
                hasAny = true;
                break;
            }
        }
        if (!hasAny)
        {
            var anyTr = sm.AddAnyStateTransition(st);
            anyTr.AddCondition(AnimatorConditionMode.If, 0f, triggerParam);
            anyTr.hasExitTime = false;
            anyTr.duration = enterDur;
            anyTr.canTransitionToSelf = false;
            anyTr.interruptionSource = TransitionInterruptionSource.Destination;
        }

        if (!isTerminal && returnState != null && !HasTransitionTo(st, returnState))
        {
            var ret = st.AddTransition(returnState);
            ret.hasExitTime = true;
            ret.exitTime = exitTime;
            ret.duration = exitDur;
            ret.interruptionSource = TransitionInterruptionSource.Destination;
        }
    }

    private static void EnsureParameter(AnimatorController ctrl, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in ctrl.parameters)
        {
            if (p.name == name) return;
        }
        ctrl.AddParameter(name, type);
    }

    private static void RemoveOrphanBlendTrees(AnimatorController ctrl)
    {
        string path = AssetDatabase.GetAssetPath(ctrl);
        if (string.IsNullOrEmpty(path)) return;

        var usedMotions = new HashSet<Object>();
        foreach (var layer in ctrl.layers)
        {
            CollectUsedMotions(layer.stateMachine, usedMotions);
        }

        Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(path);
        for (int i = 0; i < subAssets.Length; i++)
        {
            if (subAssets[i] is BlendTree bt && !usedMotions.Contains(bt))
            {
                Object.DestroyImmediate(bt, true);
            }
        }
    }

    private static void CollectUsedMotions(AnimatorStateMachine sm, HashSet<Object> used)
    {
        if (sm == null) return;
        foreach (var cs in sm.states)
        {
            if (cs.state != null && cs.state.motion != null)
            {
                used.Add(cs.state.motion);
                if (cs.state.motion is BlendTree bt)
                {
                    CollectNestedBlendTrees(bt, used);
                }
            }
        }
        foreach (var sub in sm.stateMachines)
        {
            CollectUsedMotions(sub.stateMachine, used);
        }
    }

    private static void CollectNestedBlendTrees(BlendTree bt, HashSet<Object> used)
    {
        foreach (var child in bt.children)
        {
            if (child.motion != null)
            {
                used.Add(child.motion);
                if (child.motion is BlendTree nested) CollectNestedBlendTrees(nested, used);
            }
        }
    }

    public static void ApplyBaseParametersToController(AnimatorController controller)
    {
        if (controller == null) return;

        for (int i = controller.parameters.Length - 1; i >= 0; i--)
        {
            if (controller.parameters[i].name == "Execute")
            {
                controller.RemoveParameter(i);
            }
        }

        HashSet<string> existingNames = new HashSet<string>();
        foreach (var p in controller.parameters)
        {
            existingNames.Add(p.name);
        }

        foreach (var spec in BaseParameters)
        {
            if (!existingNames.Contains(spec.name))
            {
                controller.AddParameter(spec.name, spec.type);
            }
        }
    }

    private static void CreateDefaultStarterStates(AnimatorController controller)
    {
        if (controller == null || controller.layers == null || controller.layers.Length == 0) return;

        AnimatorStateMachine sm = controller.layers[0].stateMachine;

        // 1D Speed Locomotion BlendTree (HoYoverse Standard)
        BlendTree locoTree = new BlendTree
        {
            name = "Locomotion_1D",
            blendType = BlendTreeType.Simple1D,
            blendParameter = "Speed",
            useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(locoTree, controller);

        AnimatorState locoState = sm.AddState("Locomotion", new Vector3(260, 120, 0));
        locoState.motion = locoTree;
        locoState.speed = 1.0f;
        sm.defaultState = locoState;

        AnimatorState attackState = sm.AddState(PlayerAnimID.STATE_ATTACK, new Vector3(540, 40, 0));
        AnimatorState skillState = sm.AddState(PlayerAnimID.STATE_SKILL, new Vector3(540, 120, 0));
        AnimatorState dodgeState = sm.AddState(PlayerAnimID.STATE_DODGE, new Vector3(540, 200, 0));
        AnimatorState hurtState = sm.AddState("Hurt", new Vector3(540, 280, 0));
        AnimatorState deadState = sm.AddState("Dead", new Vector3(540, 360, 0));

        var toDodge = sm.AddAnyStateTransition(dodgeState);
        toDodge.AddCondition(AnimatorConditionMode.If, 0, "Dodge");
        toDodge.hasExitTime = false;
        toDodge.duration = 0.05f;
        toDodge.canTransitionToSelf = false;
        toDodge.interruptionSource = TransitionInterruptionSource.Destination;

        var toSkill = sm.AddAnyStateTransition(skillState);
        toSkill.AddCondition(AnimatorConditionMode.If, 0, "Skill");
        toSkill.hasExitTime = false;
        toSkill.duration = 0.06f;
        toSkill.canTransitionToSelf = false;
        toSkill.interruptionSource = TransitionInterruptionSource.Destination;

        var toHurt = sm.AddAnyStateTransition(hurtState);
        toHurt.AddCondition(AnimatorConditionMode.If, 0, "Hurt");
        toHurt.hasExitTime = false;
        toHurt.duration = 0.05f;
        toHurt.canTransitionToSelf = false;
        toHurt.interruptionSource = TransitionInterruptionSource.Destination;

        var toDead = sm.AddAnyStateTransition(deadState);
        toDead.AddCondition(AnimatorConditionMode.If, 0, "Dead");
        toDead.hasExitTime = false;
        toDead.duration = 0.08f;
        toDead.canTransitionToSelf = false;

        var locoToAttack = locoState.AddTransition(attackState);
        locoToAttack.AddCondition(AnimatorConditionMode.If, 0, "Attack");
        locoToAttack.hasExitTime = false;
        locoToAttack.duration = 0.06f;
        locoToAttack.interruptionSource = TransitionInterruptionSource.Destination;

        foreach (var st in new AnimatorState[] { attackState, skillState, dodgeState, hurtState })
        {
            var ret = st.AddTransition(locoState);
            ret.hasExitTime = true;
            ret.exitTime = 0.88f;
            ret.duration = 0.10f;
            ret.interruptionSource = TransitionInterruptionSource.Destination;

            AddEarlyMoveCancelExit(st, locoState, 0.72f, 0.08f);
        }
    }
}
#endif
