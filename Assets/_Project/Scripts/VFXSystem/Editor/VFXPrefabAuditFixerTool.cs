#if UNITY_EDITOR
using System;
using MahouShoujo.VFX;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MahouShoujo.VFX.Editor
{
    /// <summary>
    /// Unity 6 Safe 1-Click VFX Assembly Repair & Wiring Tool (Batches A + B + C).
    /// - Repairs all 6 _Project VFX prefabs in-place via PrefabUtility.LoadPrefabContents (100% GUID-safe).
    /// - Creates pooled CFXR Hit Impact Variant (clearBehavior=None + PooledVFXInstance) & Crescent Slash prefab.
    /// - Wires UniversalVFXManager into The Action.unity, CombatSkillPattern_SO assets, and AnimVFXLibrary_SO assets.
    /// </summary>
    public static class VFXPrefabAuditFixerTool
    {
        private const string PrefabsDir = "Assets/_Project/Art/VFX/Prefabs";
        private const string MaterialsDir = "Assets/_Project/Art/VFX/Materials";
        private const string MeshesDir = "Assets/_Project/Art/VFX/Meshes";
        private const string PatternsDir = "Assets/_Project/Data/SkillPatterns";
        private const string LibrariesDir = "Assets/_Project/Data/VFXLibraries";
        private const string ActionScenePath = "Assets/_Project/Scenes/The Action.unity";

        private const string CfxrYellowHitPath = "Assets/ThirdParty/JMO Assets/Cartoon FX Remaster/CFXR Prefabs/Impacts/CFXR Hit D 3D (Yellow).prefab";
        private const string PooledYellowHitPath = PrefabsDir + "/PF_VFX_HitImpact_Yellow_Pooled.prefab";
        private const string SlashWavePrefabPath = PrefabsDir + "/PF_VFX_SlashWave_Crescent.prefab";

        private const string BeamMuzzlePath = PrefabsDir + "/Lightning_HyperLaser_Beam_Muzzle.prefab";
        private const string BeamMainPath = PrefabsDir + "/Lightning_HyperLaser_Beam_Main.prefab";
        private const string BeamImpactPath = PrefabsDir + "/Lightning_HyperLaser_Beam_Impact.prefab";
        private const string ProjMuzzlePath = PrefabsDir + "/PF_VFX_LightningProjectile_Muzzle.prefab";
        private const string ProjMainPath = PrefabsDir + "/PF_VFX_LightningProjectile_Main.prefab";
        private const string ProjImpactPath = PrefabsDir + "/PF_VFX_LightningProjectile_Impact.prefab";

        [MenuItem("Tools/StellaClash/VFX/Repair & Wire All VFX Prefabs, Patterns & Scene (Unity 6 Safe)", false, 25)]
        public static void RepairAndWireAllVFX()
        {
            int repairedPrefabs = 0;

            Material matBeamMain = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/Lightning_HyperLaser_Beam_Main.mat");
            Material matBeamRunes = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/Lightning_HyperLaser_Beam_Runes.mat");
            Material matCoreSpark = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_LP_CoreSpark_HDR_URP.mat");
            Material matInnerTrail = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_LP_InnerTrail_HDR_URP.mat");
            Material matOuterTrail = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_LP_OuterTrail_Blue_URP.mat");
            Mesh ringMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshesDir + "/VFX_Ring.obj");
            Mesh slashMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshesDir + "/VFX_Slash.obj");

            // 1. Ensure GPU Instancing & shader flags on all 5 VFX materials
            EnsureMaterialSettings(matBeamMain, true, -1f);
            EnsureMaterialSettings(matBeamRunes, true, -1f);
            EnsureMaterialSettings(matCoreSpark, true, 0f);
            EnsureMaterialSettings(matInnerTrail, true, 1f);
            EnsureMaterialSettings(matOuterTrail, true, 1f);

            // 2. Repair all 6 existing _Project VFX prefabs in-place (GUID-safe)
            if (RepairBeamMuzzlePrefab(matBeamRunes, ringMesh)) repairedPrefabs++;
            if (RepairBeamMainPrefab()) repairedPrefabs++;
            if (RepairBeamImpactPrefab()) repairedPrefabs++;
            if (RepairProjectileImpactPrefab(matCoreSpark)) repairedPrefabs++;
            if (RepairProjectileMuzzlePrefab()) repairedPrefabs++;
            if (RepairProjectileMainPrefab()) repairedPrefabs++;

            // 3. Create / update pooled CFXR Yellow Hit Variant & Crescent SlashWave projectile prefab
            GameObject pooledYellowHit = CreateOrUpdatePooledCfxrVariant();
            if (pooledYellowHit != null) repairedPrefabs++;

            MagicProjectile slashWaveProj = CreateOrUpdateSlashWaveCrescentPrefab(slashMesh, matBeamMain, matInnerTrail, matCoreSpark);
            if (slashWaveProj != null) repairedPrefabs++;

            AssetDatabase.SaveAssets();

            // 4. Wire Skill Patterns & AnimVFXLibrary_SO assets
            int wiredPatterns = WireSkillPatterns(slashWaveProj);
            int wiredLibraries = WireAnimVFXLibraries(pooledYellowHit);

            AssetDatabase.SaveAssets();

            // 5. Wire UniversalVFXManager into The Action.unity
            bool wiredScene = WireUniversalVFXManagerInActionScene(pooledYellowHit);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"<color=#40FF90>[VFXAuditFixer]</color> Complete! Repaired/Created {repairedPrefabs} VFX prefab(s), " +
                $"wired {wiredPatterns} SkillPattern(s), {wiredLibraries} AnimVFXLibrary asset(s), " +
                $"and The Action.unity UniversalVFXManager={(wiredScene ? "WIRED" : "SKIPPED")}.");
        }

        // =====================================================================
        // 1. IN-PLACE PREFAB REPAIRS (GUID-PRESERVING)
        // =====================================================================

        private static bool RepairBeamMuzzlePrefab(Material matRunes, Mesh ringMesh)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(BeamMuzzlePath) == null) return false;
            GameObject root = PrefabUtility.LoadPrefabContents(BeamMuzzlePath);
            try
            {
                if (root.GetComponent<PooledVFXInstance>() == null)
                    root.AddComponent<PooledVFXInstance>();

                Transform primary = root.transform.Find("Primary_Mesh");
                if (primary != null)
                {
                    // Rotate ring +90 X so muzzle halo faces perpendicular to +Z beam fire axis
                    primary.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    if (primary.TryGetComponent<ParticleSystem>(out var ps))
                    {
                        var main = ps.main;
                        main.loop = false;
                        main.playOnAwake = true;
                        main.duration = 0.65f;
                        main.startDelay = 0f;
                        main.startLifetime = 0.55f;
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                        main.stopAction = ParticleSystemStopAction.None;
                        main.maxParticles = 2;
                    }
                }

                // Wire previously unused Lightning_HyperLaser_Beam_Runes.mat as an inner rotating rune ring
                Transform runeTf = root.transform.Find("Muzzle_RuneRing");
                if (matRunes != null && ringMesh != null)
                {
                    GameObject runeGo = runeTf != null ? runeTf.gameObject : new GameObject("Muzzle_RuneRing");
                    runeGo.transform.SetParent(root.transform, false);
                    runeGo.transform.localPosition = Vector3.zero;
                    runeGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    runeGo.transform.localScale = Vector3.one * 0.82f;

                    ParticleSystem rPs = GetOrAddComponent<ParticleSystem>(runeGo);
                    var rMain = rPs.main;
                    rMain.loop = false;
                    rMain.playOnAwake = true;
                    rMain.duration = 0.65f;
                    rMain.startDelay = 0f;
                    rMain.startLifetime = 0.55f;
                    rMain.startSpeed = 0f;
                    rMain.startSize = 1.0f;
                    rMain.maxParticles = 2;
                    rMain.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    rMain.simulationSpace = ParticleSystemSimulationSpace.Local;
                    rMain.stopAction = ParticleSystemStopAction.None;

                    var rEmit = rPs.emission;
                    rEmit.rateOverTime = 0f;
                    rEmit.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

                    var rShape = rPs.shape;
                    rShape.enabled = false;

                    var rSol = rPs.sizeOverLifetime;
                    rSol.enabled = true;
                    rSol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                        new Keyframe(0f, 0.25f), new Keyframe(0.25f, 1.15f), new Keyframe(1f, 0.7f)));

                    var rCol = rPs.colorOverLifetime;
                    rCol.enabled = true;
                    Gradient g = new Gradient();
                    g.SetKeys(
                        new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.35f, 0.85f, 1f), 1f) },
                        new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
                    rCol.color = g;

                    var rRend = runeGo.GetComponent<ParticleSystemRenderer>();
                    rRend.renderMode = ParticleSystemRenderMode.Mesh;
                    rRend.mesh = ringMesh;
                    rRend.sharedMaterial = matRunes;
                    rRend.shadowCastingMode = ShadowCastingMode.Off;
                    rRend.receiveShadows = false;
                }

                Transform sparks = root.transform.Find("Sparks");
                if (sparks != null && sparks.TryGetComponent<ParticleSystem>(out var sPs))
                {
                    var main = sPs.main;
                    main.loop = false;
                    main.playOnAwake = true;
                    main.duration = 0.65f;
                    main.startDelay = 0f;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.20f, 0.50f);
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.maxParticles = 32;
                }

                PrefabUtility.SaveAsPrefabAsset(root, BeamMuzzlePath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool RepairBeamMainPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(BeamMainPath) == null) return false;
            GameObject root = PrefabUtility.LoadPrefabContents(BeamMainPath);
            try
            {
                if (root.GetComponent<PooledVFXInstance>() == null)
                    root.AddComponent<PooledVFXInstance>();

                string[] meshChildren = { "Core_Shape", "Secondary_TrailOrHelix" };
                for (int i = 0; i < meshChildren.Length; i++)
                {
                    Transform tf = root.transform.Find(meshChildren[i]);
                    if (tf == null) continue;

                    // Procedural BeamCylinder & BeamHelix extend along +X -> rotate -90 deg Y to point +Z forward!
                    tf.localPosition = Vector3.zero;
                    tf.localRotation = Quaternion.Euler(0f, -90f, 0f);
                    tf.localScale = Vector3.one;

                    if (tf.TryGetComponent<ParticleSystem>(out var ps))
                    {
                        var main = ps.main;
                        main.loop = true;
                        main.playOnAwake = true;
                        main.duration = 1.6f;
                        main.startDelay = 0f;
                        main.startLifetime = 1.6f;
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                        main.stopAction = ParticleSystemStopAction.None;
                        main.maxParticles = 4;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, BeamMainPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool RepairBeamImpactPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(BeamImpactPath) == null) return false;
            GameObject root = PrefabUtility.LoadPrefabContents(BeamImpactPath);
            try
            {
                if (root.GetComponent<PooledVFXInstance>() == null)
                    root.AddComponent<PooledVFXInstance>();

                Transform primary = root.transform.Find("Primary_Mesh");
                if (primary != null && primary.TryGetComponent<ParticleSystem>(out var pPs))
                {
                    var main = pPs.main;
                    main.loop = false;
                    main.playOnAwake = true;
                    main.duration = 0.65f;
                    main.startDelay = 0f;
                    main.startLifetime = 0.50f;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.maxParticles = 2;
                }

                Transform sparks = root.transform.Find("Sparks");
                if (sparks != null && sparks.TryGetComponent<ParticleSystem>(out var sPs))
                {
                    var main = sPs.main;
                    main.loop = false;
                    main.playOnAwake = true;
                    main.duration = 0.70f;
                    main.startDelay = 0f;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.52f);
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.maxParticles = 96;

                    var em = sPs.emission;
                    em.rateOverTime = 0f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 48) });
                }

                PrefabUtility.SaveAsPrefabAsset(root, BeamImpactPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool RepairProjectileImpactPrefab(Material matRadialGlow)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath) == null) return false;
            GameObject root = PrefabUtility.LoadPrefabContents(ProjImpactPath);
            try
            {
                if (root.GetComponent<PooledVFXInstance>() == null)
                    root.AddComponent<PooledVFXInstance>();

                ConfigureChildPS(root.transform.Find("Impact_CoreFlash"), false, 2);
                Transform ringTf = root.transform.Find("Impact_ShockwaveRing");
                ConfigureChildPS(ringTf, false, 4);
                if (ringTf != null && matRadialGlow != null && ringTf.TryGetComponent<ParticleSystemRenderer>(out var ringRend))
                {
                    // Switch billboard shockwave to radial non-clipped material (_UseTrailFade = 0)
                    ringRend.sharedMaterial = matRadialGlow;
                }
                ConfigureChildPS(root.transform.Find("Impact_ElectricSparks"), false, 64);

                PrefabUtility.SaveAsPrefabAsset(root, ProjImpactPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool RepairProjectileMuzzlePrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ProjMuzzlePath) == null) return false;
            GameObject root = PrefabUtility.LoadPrefabContents(ProjMuzzlePath);
            try
            {
                if (root.GetComponent<PooledVFXInstance>() == null)
                    root.AddComponent<PooledVFXInstance>();

                ConfigureChildPS(root.transform.Find("Muzzle_CoreFlash"), false, 2);
                ConfigureChildPS(root.transform.Find("Muzzle_InwardCharge"), false, 24);
                ConfigureChildPS(root.transform.Find("Muzzle_ReleaseSparks"), false, 32);

                PrefabUtility.SaveAsPrefabAsset(root, ProjMuzzlePath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool RepairProjectileMainPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ProjMainPath) == null) return false;
            GameObject impactAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath);

            GameObject root = PrefabUtility.LoadPrefabContents(ProjMainPath);
            try
            {
                // Rotate VFX_ProjectileHead (+X authored) by -90 deg Y so spear tip faces +Z forward!
                Transform coreRoot = root.transform.Find("Layer1_PlasmaCoreHead");
                if (coreRoot != null)
                {
                    Transform spear = coreRoot.Find("CoreSpearMesh");
                    if (spear != null)
                    {
                        spear.localRotation = Quaternion.Euler(0f, -90f, 0f);
                        spear.localScale = new Vector3(0.65f, 0.45f, 0.45f);
                    }
                }

                Transform sparksTf = root.transform.Find("Layer3_WorldTurbulenceSparks");
                if (sparksTf != null && sparksTf.TryGetComponent<ParticleSystem>(out var spPs))
                {
                    var main = spPs.main;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.maxParticles = 64;

                    // Add smooth fade-out & size taper so trail sparks never pop abruptly
                    var col = spPs.colorOverLifetime;
                    col.enabled = true;
                    Gradient g = new Gradient();
                    g.SetKeys(
                        new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.22f, 0.80f, 1f), 1f) },
                        new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
                    col.color = g;

                    var sol = spPs.sizeOverLifetime;
                    sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                        new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
                }

                if (impactAsset != null && root.TryGetComponent<MagicProjectile>(out var proj))
                {
                    SerializedObject so = new SerializedObject(proj);
                    SerializedProperty splashProp = so.FindProperty("splashWaveVFXPrefab");
                    if (splashProp != null && splashProp.objectReferenceValue == null)
                    {
                        splashProp.objectReferenceValue = impactAsset;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, ProjMainPath);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ConfigureChildPS(Transform tf, bool loop, int maxParticles)
        {
            if (tf == null || !tf.TryGetComponent<ParticleSystem>(out var ps)) return;
            var main = ps.main;
            main.loop = loop;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.stopAction = ParticleSystemStopAction.None;
            main.maxParticles = maxParticles;
        }

        // =====================================================================
        // 2. POOLED CFXR VARIANT & DEDICATED CRESCENT SLASHWAVE PREFAB
        // =====================================================================

        private static GameObject CreateOrUpdatePooledCfxrVariant()
        {
            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CfxrYellowHitPath);
            if (sourcePrefab == null)
            {
                Debug.LogWarning($"[VFXAuditFixer] Source CFXR prefab not found at: {CfxrYellowHitPath}");
                return null;
            }

            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PooledYellowHitPath);
            if (existing != null)
            {
                GameObject root = PrefabUtility.LoadPrefabContents(PooledYellowHitPath);
                try
                {
                    ApplyPooledCfxrFixes(root);
                    PrefabUtility.SaveAsPrefabAsset(root, PooledYellowHitPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
                return AssetDatabase.LoadAssetAtPath<GameObject>(PooledYellowHitPath);
            }

            GameObject variantInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
            try
            {
                variantInstance.name = "PF_VFX_HitImpact_Yellow_Pooled";
                ApplyPooledCfxrFixes(variantInstance);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(variantInstance, PooledYellowHitPath);
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(variantInstance);
            }
        }

        private static void ApplyPooledCfxrFixes(GameObject root)
        {
            if (root.GetComponent<PooledVFXInstance>() == null)
                root.AddComponent<PooledVFXInstance>();

            // Set CFXR_Effect.clearBehavior = None (0) so CFXR NEVER calls Destroy() on a pooled VFX!
            Component cfxr = root.GetComponent("CFXR_Effect");
            if (cfxr != null)
            {
                SerializedObject so = new SerializedObject(cfxr);
                SerializedProperty clearProp = so.FindProperty("clearBehavior");
                if (clearProp != null)
                {
                    clearProp.enumValueIndex = 0; // ClearBehavior.None
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            ParticleSystem[] allPs = root.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < allPs.Length; i++)
            {
                var main = allPs[i].main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.stopAction = ParticleSystemStopAction.None;
            }
        }

        private static MagicProjectile CreateOrUpdateSlashWaveCrescentPrefab(
            Mesh slashMesh, Material matSlash, Material matTrail, Material matSpark)
        {
            GameObject muzzleAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ProjMuzzlePath);
            GameObject impactAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath);

            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(SlashWavePrefabPath) != null;
            GameObject root = exists
                ? PrefabUtility.LoadPrefabContents(SlashWavePrefabPath)
                : new GameObject("PF_VFX_SlashWave_Crescent");

            try
            {
                SphereCollider col = GetOrAddComponent<SphereCollider>(root);
                col.isTrigger = true;
                col.radius = 0.85f;

                MagicProjectile proj = GetOrAddComponent<MagicProjectile>(root);

                // Visual Crescent Mesh child rotated -90 deg Y so +X authored VFX_Slash flies forward along +Z!
                Transform meshTf = root.transform.Find("CrescentSlashMesh");
                GameObject meshGo = meshTf != null ? meshTf.gameObject : new GameObject("CrescentSlashMesh");
                meshGo.transform.SetParent(root.transform, false);
                meshGo.transform.localPosition = Vector3.zero;
                meshGo.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
                meshGo.transform.localScale = new Vector3(1.1f, 1.35f, 1.15f);

                MeshFilter mf = GetOrAddComponent<MeshFilter>(meshGo);
                if (slashMesh != null) mf.sharedMesh = slashMesh;
                MeshRenderer mr = GetOrAddComponent<MeshRenderer>(meshGo);
                if (matSlash != null) mr.sharedMaterial = matSlash;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // Crisp wide energy ribbon trail
                Transform trailTf = root.transform.Find("SlashRibbonTrail");
                GameObject trailGo = trailTf != null ? trailTf.gameObject : new GameObject("SlashRibbonTrail");
                trailGo.transform.SetParent(root.transform, false);
                trailGo.transform.localPosition = Vector3.zero;
                TrailRenderer tr = GetOrAddComponent<TrailRenderer>(trailGo);
                tr.time = 0.22f;
                tr.minVertexDistance = 0.08f;
                tr.startWidth = 1.45f;
                tr.endWidth = 0.05f;
                tr.autodestruct = false;
                if (matTrail != null) tr.sharedMaterial = matTrail;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;

                // World-space electric slash sparks
                Transform sparkTf = root.transform.Find("SlashSparks");
                GameObject sparkGo = sparkTf != null ? sparkTf.gameObject : new GameObject("SlashSparks");
                sparkGo.transform.SetParent(root.transform, false);
                sparkGo.transform.localPosition = Vector3.zero;
                ParticleSystem ps = GetOrAddComponent<ParticleSystem>(sparkGo);
                var sMain = ps.main;
                sMain.loop = true;
                sMain.playOnAwake = true;
                sMain.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.34f);
                sMain.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 2.8f);
                sMain.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
                sMain.startColor = new ParticleSystem.MinMaxGradient(Color.white, new Color(0.25f, 0.85f, 1f, 1f));
                sMain.scalingMode = ParticleSystemScalingMode.Hierarchy;
                sMain.simulationSpace = ParticleSystemSimulationSpace.World;
                sMain.stopAction = ParticleSystemStopAction.None;
                sMain.maxParticles = 48;

                var sEm = ps.emission;
                sEm.rateOverTime = 36f;

                var sSh = ps.shape;
                sSh.enabled = true;
                sSh.shapeType = ParticleSystemShapeType.Box;
                sSh.scale = new Vector3(2.2f, 0.25f, 0.4f);

                var sCol = ps.colorOverLifetime;
                sCol.enabled = true;
                Gradient g = new Gradient();
                g.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.2f, 0.78f, 1f), 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                sCol.color = g;

                var psRend = sparkGo.GetComponent<ParticleSystemRenderer>();
                psRend.renderMode = ParticleSystemRenderMode.Stretch;
                psRend.lengthScale = 2.2f;
                if (matSpark != null) psRend.sharedMaterial = matSpark;
                psRend.shadowCastingMode = ShadowCastingMode.Off;
                psRend.receiveShadows = false;

                SerializedObject soProj = new SerializedObject(proj);
                soProj.FindProperty("muzzleCastVFXPrefab").objectReferenceValue = muzzleAsset;
                soProj.FindProperty("impactVFXPrefab").objectReferenceValue = impactAsset;
                soProj.FindProperty("splashWaveVFXPrefab").objectReferenceValue = impactAsset;
                soProj.FindProperty("useWhiteBlueLightningVFX").boolValue = true;
                soProj.FindProperty("autoCreateProceduralVFXIfMissing").boolValue = false;
                soProj.FindProperty("trailDetachDelay").floatValue = 0.28f;
                soProj.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, SlashWavePrefabPath);
            }
            finally
            {
                if (exists) PrefabUtility.UnloadPrefabContents(root);
                else UnityEngine.Object.DestroyImmediate(root);
            }

            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(SlashWavePrefabPath);
            return saved != null ? saved.GetComponent<MagicProjectile>() : null;
        }

        // =====================================================================
        // 3. WIRE SKILL PATTERNS, VFX LIBRARIES & THE ACTION.UNITY
        // =====================================================================

        private static int WireSkillPatterns(MagicProjectile slashWaveProj)
        {
            int count = 0;
            GameObject beamMuzzle = AssetDatabase.LoadAssetAtPath<GameObject>(BeamMuzzlePath);
            GameObject beamMain = AssetDatabase.LoadAssetAtPath<GameObject>(BeamMainPath);
            GameObject beamImpact = AssetDatabase.LoadAssetAtPath<GameObject>(BeamImpactPath);
            GameObject projImpact = AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath);

            // Optional existing electric SFX from NewCombatSkillPattern
            CombatSkillPattern_SO refBeamPat = AssetDatabase.LoadAssetAtPath<CombatSkillPattern_SO>(PatternsDir + "/NewCombatSkillPattern.asset");
            AudioClip electricCast = refBeamPat != null ? refBeamPat.castSfx : null;
            AudioClip electricHit = refBeamPat != null ? refBeamPat.impactSfx : null;

            CombatSkillPattern_SO patBeam = AssetDatabase.LoadAssetAtPath<CombatSkillPattern_SO>(PatternsDir + "/PAT_Beam_TelegraphedLaser.asset");
            if (patBeam != null)
            {
                if (beamMuzzle != null) patBeam.muzzleCastVFXPrefab = beamMuzzle;
                if (beamMain != null) patBeam.mainBodyVFXPrefab = beamMain;
                if (beamImpact != null) patBeam.impactVFXPrefab = beamImpact;
                if (patBeam.castSfx == null && electricCast != null) patBeam.castSfx = electricCast;
                if (patBeam.impactSfx == null && electricHit != null) patBeam.impactSfx = electricHit;
                EditorUtility.SetDirty(patBeam);
                count++;
            }

            CombatSkillPattern_SO patSlash = AssetDatabase.LoadAssetAtPath<CombatSkillPattern_SO>(PatternsDir + "/PAT_Melee_SlashWaveCrescent.asset");
            if (patSlash != null)
            {
                if (slashWaveProj != null) patSlash.customProjectilePrefab = slashWaveProj;
                if (projImpact != null)
                {
                    patSlash.impactVFXPrefab = projImpact;
                    patSlash.splashWaveVFXPrefab = projImpact;
                }
                if (patSlash.castSfx == null && electricCast != null) patSlash.castSfx = electricCast;
                if (patSlash.impactSfx == null && electricHit != null) patSlash.impactSfx = electricHit;
                EditorUtility.SetDirty(patSlash);
                count++;
            }

            string[] rangedPatterns =
            {
                PatternsDir + "/PAT_Ranged_ItanoHoming5.asset",
                PatternsDir + "/PAT_Ranged_LightningChainSnipe.asset"
            };
            for (int i = 0; i < rangedPatterns.Length; i++)
            {
                CombatSkillPattern_SO pat = AssetDatabase.LoadAssetAtPath<CombatSkillPattern_SO>(rangedPatterns[i]);
                if (pat == null) continue;
                if (pat.splashWaveVFXPrefab == null && projImpact != null) pat.splashWaveVFXPrefab = projImpact;
                if (pat.castSfx == null && electricCast != null) pat.castSfx = electricCast;
                if (pat.impactSfx == null && electricHit != null) pat.impactSfx = electricHit;
                EditorUtility.SetDirty(pat);
                count++;
            }

            return count;
        }

        private static int WireAnimVFXLibraries(GameObject pooledYellowHit)
        {
            int count = 0;
            GameObject beamMuzzle = AssetDatabase.LoadAssetAtPath<GameObject>(BeamMuzzlePath);
            GameObject projMuzzle = AssetDatabase.LoadAssetAtPath<GameObject>(ProjMuzzlePath);
            GameObject projImpact = AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath);

            AnimVFXLibrary_SO meleeLib = AssetDatabase.LoadAssetAtPath<AnimVFXLibrary_SO>(LibrariesDir + "/NewAnimVFXLibrary.asset");
            if (meleeLib != null)
            {
                SerializedObject so = new SerializedObject(meleeLib);
                SerializedProperty entriesProp = so.FindProperty("entries");
                entriesProp.arraySize = 5;

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(0), "Slash_1", pooledYellowHit, VFXEventType.MeleeHit,
                    new Color(1f, 0.85f, 0.25f, 1f), VFXSpawnAnchor.MeleeSwing, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    new Vector3(0f, 0.05f, 0.2f), new Vector3(0f, 0f, -20f), 1.0f, false, 0f, true, false);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(1), "Slash_2", pooledYellowHit, VFXEventType.MeleeHit,
                    new Color(1f, 0.80f, 0.20f, 1f), VFXSpawnAnchor.MeleeSwing, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    new Vector3(0f, 0.08f, 0.25f), new Vector3(0f, 0f, 25f), 1.15f, false, 0f, true, false);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(2), "Slash_3", projImpact != null ? projImpact : pooledYellowHit, VFXEventType.SkillAoE,
                    new Color(0.35f, 0.85f, 1f, 1f), VFXSpawnAnchor.MeleeSwing, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    new Vector3(0f, 0.15f, 0.35f), Vector3.zero, 1.25f, false, 0f, true, false);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(3), "Skill_Charge", beamMuzzle != null ? beamMuzzle : projMuzzle, VFXEventType.MuzzleCast,
                    new Color(0.35f, 0.85f, 1f, 1f), VFXSpawnAnchor.RightHand, VFXRotationMode.ActorFlatForward, VFXFollowMode.FollowPositionOnly,
                    Vector3.zero, Vector3.zero, 0.9f, false, 0f, true, true);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(4), "Skill_Release", projMuzzle != null ? projMuzzle : pooledYellowHit, VFXEventType.MuzzleCast,
                    new Color(0.35f, 0.85f, 1f, 1f), VFXSpawnAnchor.Muzzle, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    Vector3.zero, Vector3.zero, 1.2f, false, 0f, false, false);

                so.ApplyModifiedPropertiesWithoutUndo();
                meleeLib.RebuildLookup();
                EditorUtility.SetDirty(meleeLib);
                count++;
            }

            AnimVFXLibrary_SO haruLib = AssetDatabase.LoadAssetAtPath<AnimVFXLibrary_SO>(LibrariesDir + "/vfx haru.asset");
            if (haruLib != null)
            {
                SerializedObject so = new SerializedObject(haruLib);
                SerializedProperty entriesProp = so.FindProperty("entries");
                entriesProp.arraySize = 3;

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(0), "Skill_Charge", beamMuzzle != null ? beamMuzzle : projMuzzle, VFXEventType.MuzzleCast,
                    new Color(0.35f, 0.85f, 1f, 1f), VFXSpawnAnchor.RightHand, VFXRotationMode.ActorFlatForward, VFXFollowMode.FollowPositionOnly,
                    Vector3.zero, Vector3.zero, 0.85f, false, 0f, true, true);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(1), "Skill_Release", projMuzzle, VFXEventType.MuzzleCast,
                    new Color(0.35f, 0.85f, 1f, 1f), VFXSpawnAnchor.Muzzle, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    Vector3.zero, Vector3.zero, 1.25f, false, 0f, false, false);

                SetLibraryEntry(entriesProp.GetArrayElementAtIndex(2), "Slash_1", pooledYellowHit != null ? pooledYellowHit : projImpact, VFXEventType.MeleeHit,
                    new Color(1f, 0.85f, 0.30f, 1f), VFXSpawnAnchor.MeleeSwing, VFXRotationMode.ActorFlatForward, VFXFollowMode.WorldSpace,
                    Vector3.zero, Vector3.zero, 1.0f, false, 0f, true, false);

                so.ApplyModifiedPropertiesWithoutUndo();
                haruLib.RebuildLookup();
                EditorUtility.SetDirty(haruLib);
                count++;
            }

            return count;
        }

        private static void SetLibraryEntry(
            SerializedProperty prop, string key, GameObject prefab, VFXEventType fallbackType, Color fallbackColor,
            VFXSpawnAnchor anchor, VFXRotationMode rotMode, VFXFollowMode followMode,
            Vector3 posOffset, Vector3 eulerOffset, float scale, bool snapGround,
            float overrideDur, bool cancelOnInterrupt, bool replaceExisting)
        {
            prop.FindPropertyRelative("key").stringValue = key;
            prop.FindPropertyRelative("vfxPrefab").objectReferenceValue = prefab;
            prop.FindPropertyRelative("fallbackEventType").enumValueIndex = (int)fallbackType;
            prop.FindPropertyRelative("fallbackColor").colorValue = fallbackColor;
            prop.FindPropertyRelative("anchor").enumValueIndex = (int)anchor;
            prop.FindPropertyRelative("customAnchorName").stringValue = "";
            prop.FindPropertyRelative("rotationMode").enumValueIndex = (int)rotMode;
            prop.FindPropertyRelative("followMode").enumValueIndex = (int)followMode;
            prop.FindPropertyRelative("localPositionOffset").vector3Value = posOffset;
            prop.FindPropertyRelative("localEulerOffset").vector3Value = eulerOffset;
            prop.FindPropertyRelative("scale").floatValue = scale;
            prop.FindPropertyRelative("snapToGround").boolValue = snapGround;
            prop.FindPropertyRelative("overrideDuration").floatValue = overrideDur;
            prop.FindPropertyRelative("cancelOnInterrupt").boolValue = cancelOnInterrupt;
            prop.FindPropertyRelative("replaceExistingWithSameKey").boolValue = replaceExisting;
        }

        private static bool WireUniversalVFXManagerInActionScene(GameObject pooledYellowHit)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ActionScenePath) == null) return false;

            Scene previousActive = SceneManager.GetActiveScene();
            bool wasAlreadyLoaded = false;
            Scene actionScene = default;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (string.Equals(s.path, ActionScenePath, StringComparison.OrdinalIgnoreCase))
                {
                    actionScene = s;
                    wasAlreadyLoaded = true;
                    break;
                }
            }

            if (!wasAlreadyLoaded)
            {
                actionScene = EditorSceneManager.OpenScene(ActionScenePath, OpenSceneMode.Additive);
            }

            if (!actionScene.IsValid()) return false;

            UniversalVFXManager mgr = null;
            GameObject[] roots = actionScene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                mgr = roots[i].GetComponentInChildren<UniversalVFXManager>(true);
                if (mgr != null) break;
            }

            if (mgr == null)
            {
                GameObject mgrGo = new GameObject("UniversalVFXManager");
                SceneManager.MoveGameObjectToScene(mgrGo, actionScene);
                mgr = mgrGo.AddComponent<UniversalVFXManager>();
            }

            GameObject projMuzzle = AssetDatabase.LoadAssetAtPath<GameObject>(ProjMuzzlePath);
            GameObject projMainGo = AssetDatabase.LoadAssetAtPath<GameObject>(ProjMainPath);
            MagicProjectile projMain = projMainGo != null ? projMainGo.GetComponent<MagicProjectile>() : null;
            GameObject projImpact = AssetDatabase.LoadAssetAtPath<GameObject>(ProjImpactPath);
            GameObject beamImpact = AssetDatabase.LoadAssetAtPath<GameObject>(BeamImpactPath);

            SerializedObject so = new SerializedObject(mgr);
            so.FindProperty("lightningMuzzlePrefab").objectReferenceValue = projMuzzle;
            so.FindProperty("lightningProjectileMainPrefab").objectReferenceValue = projMain;
            so.FindProperty("lightningImpactPrefab").objectReferenceValue = projImpact;
            so.FindProperty("lightningShockwavePrefab").objectReferenceValue = beamImpact != null ? beamImpact : projImpact;
            so.FindProperty("defaultMuzzleCastVFX").objectReferenceValue = projMuzzle;
            so.FindProperty("defaultMeleeHitVFX").objectReferenceValue = pooledYellowHit != null ? pooledYellowHit : projImpact;
            so.FindProperty("defaultProjectileImpactVFX").objectReferenceValue = projImpact;
            so.FindProperty("defaultSkillAoEVFX").objectReferenceValue = beamImpact != null ? beamImpact : projImpact;
            so.FindProperty("defaultGroundShockwaveVFX").objectReferenceValue = beamImpact != null ? beamImpact : projImpact;
            so.FindProperty("defaultStatusBurstVFX").objectReferenceValue = projMuzzle;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(mgr);
            EditorSceneManager.MarkSceneDirty(actionScene);
            EditorSceneManager.SaveScene(actionScene);

            if (!wasAlreadyLoaded)
            {
                EditorSceneManager.CloseScene(actionScene, true);
                if (previousActive.IsValid()) SceneManager.SetActiveScene(previousActive);
            }

            return true;
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            if (go.TryGetComponent<T>(out var existing)) return existing;
            return go.AddComponent<T>();
        }

        private static void EnsureMaterialSettings(Material mat, bool instancing, float useTrailFade)
        {
            if (mat == null) return;
            mat.enableInstancing = instancing;
            if (useTrailFade >= 0f && mat.HasProperty("_UseTrailFade"))
                mat.SetFloat("_UseTrailFade", useTrailFade);
            if (mat.HasProperty("_SoftParticlesRange") && mat.GetFloat("_SoftParticlesRange") <= 0.001f)
                mat.SetFloat("_SoftParticlesRange", 0.35f);
            EditorUtility.SetDirty(mat);
        }
    }
}
#endif
