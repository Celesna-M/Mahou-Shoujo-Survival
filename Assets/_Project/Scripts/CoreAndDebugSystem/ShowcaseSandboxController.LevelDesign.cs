#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// CoreAndDebugSystem: Tab 2 — Level Design & Slide Showcase Controls (Universal + Shibuya-Aware).
/// Partial module of ShowcaseSandboxController (strictly gated inside #if UNITY_EDITOR || DEVELOPMENT_BUILD):
/// - Lightweight runtime LineRenderer Visualizers (Zone A 46x46m Open Arena Ring/Grid, Zone B Boundary Walls,
///   and 5-Lane Spawn Funnel Arrows NW / NE / E / S / W) — hidden automatically by F1 Clean HUD.
/// - 5-Lane Spawn Funnel Trigger (individual lanes 1-5 or All 5 Lanes Simultaneously).
/// - Smooth Phase Lighting Escalation (Twilight Default <-> Boss Enraged Full Night + boosted/flickering neon Emission
///   via MaterialPropertyBlock — Zero-GC, Zero material leak, never modifies scene assets).
/// - Micro-Flow 1-Click Video Beats (Beat 1 Intro/Liminal Clue VN preview, Beat 2 Combat Wave, Beat 3 Boss Enraged,
///   Beat 4 Clear/Loot Preview without save writes).
/// - Cinematic Camera Presets (Wide Crossing FOV 45, Landmark / Hachiko Focus, Top-Down Blueprint View, 360 Slow Auto-Orbit).
/// </summary>
public partial class ShowcaseSandboxController
{
    private struct EmissiveRendererEntry
    {
        public Renderer Renderer;
        public Color BaseEmissionColor;
        public float FlickerPhase;
        public float FlickerSpeed;
    }

    private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
    private static readonly string[] FiveLaneLabels = { "NW", "NE", "E", "S", "W" };
    private static readonly Vector3[] FiveLaneUnitDirs =
    {
        new Vector3(-0.7071068f, 0f, 0.7071068f),  // Lane 1: NW (Bunkamura / Center-Gai)
        new Vector3(0.7071068f, 0f, 0.7071068f),   // Lane 2: NE (Magnet / Inokashira)
        new Vector3(1.0f, 0f, 0.0f),               // Lane 3: E  (Station Road)
        new Vector3(0.0f, 0f, -1.0f),              // Lane 4: S  (South Road Exit)
        new Vector3(-1.0f, 0f, 0.0f)               // Lane 5: W  (109 Wedge / Dogenzaka)
    };

    private static Material sharedOverlayLineMat;

    // Visualizer Roots & State
    private GameObject overlayRoot;
    private GameObject zoneARingRoot;
    private GameObject zoneBWallsRoot;
    private GameObject fiveLaneArrowsRoot;
    private bool showZoneARing;
    private bool showZoneBWalls;
    private bool showFiveLaneArrows;

    // Arena Spatial Context (auto-resolved per stage)
    private Vector3 stageArenaCenter;
    private float stageArenaFloorY;
    private float stageArenaHalfSpan = 23f; // 46x46m center ring default for Shibuya
    private Vector3 stageLandmarkPosition;
    private bool hasStageLandmark;

    // Phase Lighting Escalation State (Zero-GC MaterialPropertyBlock reuse)
    private Light stageMainLight;
    private Color twilightLightColor = Color.white;
    private float twilightLightIntensity = 1.25f;
    private Color twilightAmbientLight = new Color(0.24f, 0.22f, 0.30f, 1f);
    private Color twilightAmbientSky = new Color(0.24f, 0.24f, 0.32f, 1f);
    private Color twilightAmbientEquator = new Color(0.16f, 0.16f, 0.22f, 1f);
    private Color twilightAmbientGround = new Color(0.08f, 0.08f, 0.12f, 1f);
    private float twilightAmbientIntensity = 1.0f;
    private bool twilightFogEnabled;
    private Color twilightFogColor = new Color(0.10f, 0.10f, 0.18f, 1f);
    private float twilightFogDensity = 0.004f;
    private AmbientMode twilightAmbientMode = AmbientMode.Skybox;
    private bool hasLightingSnapshot;

    private bool isBossEnragedLighting;
    private float lightingMoodBlend; // 0 = Twilight, 1 = Boss Enraged Night
    private EmissiveRendererEntry[] cachedEmissiveRenderers = Array.Empty<EmissiveRendererEntry>();
    private MaterialPropertyBlock neonPropBlock;

    // Ephemeral Beat 1 VN & Beat 4 Victory Preview State
    private DialogueData_SO ephemeralBeat1Dialogue;
    private bool isBeat4VictoryPreviewOpen;

    // Tab 2 UI Labels
    private TextMeshProUGUI zoneAButtonLabel;
    private TextMeshProUGUI zoneBButtonLabel;
    private TextMeshProUGUI fiveLaneVisButtonLabel;
    private TextMeshProUGUI phaseLightingButtonLabel;
    private TextMeshProUGUI autoOrbitButtonLabel;
    private TextMeshProUGUI beat4ButtonLabel;

    private static void ResetLevelDesignStatics()
    {
        sharedOverlayLineMat = null;
    }

    private static Material GetSharedOverlayLineMaterial()
    {
        if (sharedOverlayLineMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                sharedOverlayLineMat = new Material(sh) { name = "UnifiedDirector_OverlayLine_Mat" };
            }
        }
        return sharedOverlayLineMat;
    }

    private void InitializeLevelDesignStageContext()
    {
        isBossEnragedLighting = false;
        lightingMoodBlend = 0f;
        isBeat4VictoryPreviewOpen = false;
        showZoneARing = false;
        showZoneBWalls = false;
        showFiveLaneArrows = false;

        if (neonPropBlock == null)
        {
            neonPropBlock = new MaterialPropertyBlock();
        }

        ResolveArenaCenterAndDimensions();
        CaptureTwilightLightingSnapshot();
        CacheEmissiveNeonRenderers();
    }

    private void CleanupLevelDesignVisualizersAndLighting()
    {
        if (hasLightingSnapshot)
        {
            ApplyLightingBlendImmediate(0f);
            hasLightingSnapshot = false;
        }

        if (overlayRoot != null)
        {
            Destroy(overlayRoot);
            overlayRoot = null;
            zoneARingRoot = null;
            zoneBWallsRoot = null;
            fiveLaneArrowsRoot = null;
        }

        if (ephemeralBeat1Dialogue != null)
        {
            Destroy(ephemeralBeat1Dialogue);
            ephemeralBeat1Dialogue = null;
        }

        if (isBeat4VictoryPreviewOpen && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowVictoryPreviewForDirector(false);
        }
        isBeat4VictoryPreviewOpen = false;
        cachedEmissiveRenderers = Array.Empty<EmissiveRendererEntry>();
    }

    private void SetLevelDesignOverlaysHiddenByCleanHud(bool hidden)
    {
        if (overlayRoot != null)
        {
            overlayRoot.SetActive(!hidden);
        }
    }

    private void ResolveArenaCenterAndDimensions()
    {
        stageArenaCenter = Vector3.zero;
        stageArenaFloorY = 0f;
        stageArenaHalfSpan = 23f; // Default 46x46m Zone A crossing ring
        hasStageLandmark = false;
        stageLandmarkPosition = Vector3.zero;

        bool isShibuya = string.Equals(currentSceneName, ShibuyaSceneName, StringComparison.OrdinalIgnoreCase);

        if (ArenaPlayableBounds.ActiveBounds != null)
        {
            ArenaPlayableBounds b = ArenaPlayableBounds.ActiveBounds;
            stageArenaCenter = new Vector3((b.MinX + b.MaxX) * 0.5f, 0f, (b.MinZ + b.MaxZ) * 0.5f);
            float spanX = Mathf.Abs(b.MaxX - b.MinX);
            float spanZ = Mathf.Abs(b.MaxZ - b.MinZ);
            stageArenaHalfSpan = Mathf.Clamp(Mathf.Min(spanX, spanZ) * 0.42f, 5f, 23f);
        }
        else if (isShibuya)
        {
            stageArenaCenter = Vector3.zero;
            stageArenaHalfSpan = 23f; // Exact 46x46m open crossing arena
        }
        else if (playerSpawnPoint != null)
        {
            stageArenaCenter = playerSpawnPoint.transform.position;
            stageArenaHalfSpan = 18f;
        }

        int mask = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        if (TryFindClosestEnvironmentHit(new Vector3(stageArenaCenter.x, stageArenaCenter.y + 8f, stageArenaCenter.z), Vector3.down, 24f, mask, out RaycastHit floorHit))
        {
            stageArenaFloorY = floorHit.point.y;
            stageArenaCenter.y = stageArenaFloorY;
        }

        // Locate stage landmark (Hachiko / QFront / 109 on Shibuya, Pizarron on The Action, or fallback)
        Transform[] allTransforms = FindObjectsByType<Transform>();
        for (int i = 0; i < allTransforms.Length; i++)
        {
            Transform tr = allTransforms[i];
            if (tr == null) continue;
            string n = tr.name;
            if (n.IndexOf("Hachiko", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                stageLandmarkPosition = tr.position;
                if (tr.TryGetComponent<Renderer>(out var rend)) stageLandmarkPosition = rend.bounds.center;
                hasStageLandmark = true;
                break;
            }
            if (!hasStageLandmark && (n.IndexOf("QFront", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("109", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Pizarron", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                stageLandmarkPosition = tr.position;
                if (tr.TryGetComponent<Renderer>(out var rend)) stageLandmarkPosition = rend.bounds.center;
                hasStageLandmark = true;
            }
        }

        if (!hasStageLandmark)
        {
            // Clean default landmark offset (SE Hachiko plaza direction on Shibuya, or center-forward on other stages)
            stageLandmarkPosition = isShibuya
                ? stageArenaCenter + new Vector3(16f, 2.2f, -14f)
                : stageArenaCenter + new Vector3(0f, 1.8f, 6f);
        }
    }

    // =========================================================================
    // TAB 2 UI BUILDER
    // =========================================================================

    private void BuildTab2LevelDesignUI(Transform parent)
    {
        // 1. In-Game Level Design Visualizer
        TextMeshProUGUI visHeader = CreateLabel(parent, "IN-GAME LEVEL DESIGN VISUALIZER (F1 HIDES)", 11.5f, new Color(0.55f, 0.92f, 1f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(visHeader.gameObject, 16f);

        Transform visRow = CreateHorizontalRow(parent, 28f, 5f);
        zoneAButtonLabel = CreateButton(visRow, "ZONE A RING: OFF", new Color(0.14f, 0.28f, 0.36f, 1f), ToggleZoneARingVisualizer);
        zoneBButtonLabel = CreateButton(visRow, "ZONE B WALLS: OFF", new Color(0.36f, 0.16f, 0.20f, 1f), ToggleZoneBWallsVisualizer);
        fiveLaneVisButtonLabel = CreateButton(visRow, "5-LANE ARROWS: OFF", new Color(0.36f, 0.26f, 0.12f, 1f), ToggleFiveLaneArrowsVisualizer);

        // 2. 5-Lane Spawn Funnel Trigger
        TextMeshProUGUI laneHeader = CreateLabel(parent, "5-LANE SPAWN FUNNEL TRIGGER (OUTER ROADS)", 11.5f, new Color(1f, 0.85f, 0.45f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(laneHeader.gameObject, 16f);

        Transform laneRow = CreateHorizontalRow(parent, 27f, 4f);
        CreateButton(laneRow, "L1 NW", new Color(0.30f, 0.22f, 0.18f, 1f), () => SpawnFromFunnelLane(0, 2));
        CreateButton(laneRow, "L2 NE", new Color(0.30f, 0.22f, 0.18f, 1f), () => SpawnFromFunnelLane(1, 2));
        CreateButton(laneRow, "L3 E", new Color(0.30f, 0.22f, 0.18f, 1f), () => SpawnFromFunnelLane(2, 2));
        CreateButton(laneRow, "L4 S", new Color(0.30f, 0.22f, 0.18f, 1f), () => SpawnFromFunnelLane(3, 2));
        CreateButton(laneRow, "L5 W", new Color(0.30f, 0.22f, 0.18f, 1f), () => SpawnFromFunnelLane(4, 2));

        CreateButton(parent, "ALL 5 LANES SIMULTANEOUSLY (FUNNEL WAVE)", new Color(0.46f, 0.22f, 0.14f, 1f), SpawnAllFiveLanesSimultaneously);

        // 3. Phase Lighting Escalation (1-Click Mood Switch)
        TextMeshProUGUI moodHeader = CreateLabel(parent, "PHASE LIGHTING ESCALATION (1-CLICK MOOD)", 11.5f, new Color(0.84f, 0.74f, 1f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(moodHeader.gameObject, 16f);

        Transform moodRow = CreateHorizontalRow(parent, 29f, 5f);
        phaseLightingButtonLabel = CreateButton(moodRow, "MOOD: TWILIGHT (DEFAULT)", new Color(0.24f, 0.20f, 0.44f, 1f), TogglePhaseLightingMood);
        CreateButton(moodRow, "TWILIGHT", new Color(0.22f, 0.26f, 0.40f, 1f), () => SetBossEnragedLighting(false));
        CreateButton(moodRow, "BOSS NIGHT", new Color(0.40f, 0.12f, 0.30f, 1f), () => SetBossEnragedLighting(true));

        // 4. Micro-Flow 1-Click Video Beats
        TextMeshProUGUI beatHeader = CreateLabel(parent, "MICRO-FLOW 1-CLICK VIDEO BEATS (PREVIEW ONLY)", 11.5f, new Color(0.68f, 1f, 0.78f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(beatHeader.gameObject, 16f);

        Transform beatRow1 = CreateHorizontalRow(parent, 29f, 5f);
        CreateButton(beatRow1, "BEAT 1: INTRO / CLUE", new Color(0.18f, 0.28f, 0.42f, 1f), TriggerBeat1IntroLiminalClue);
        CreateButton(beatRow1, "BEAT 2: COMBAT WAVE", new Color(0.28f, 0.30f, 0.16f, 1f), TriggerBeat2CombatWave);

        Transform beatRow2 = CreateHorizontalRow(parent, 29f, 5f);
        CreateButton(beatRow2, "BEAT 3: BOSS ENRAGED", new Color(0.46f, 0.14f, 0.26f, 1f), TriggerBeat3BossEnraged);
        beat4ButtonLabel = CreateButton(beatRow2, "BEAT 4: CLEAR / LOOT", new Color(0.18f, 0.36f, 0.26f, 1f), TriggerBeat4ClearLootPreview);

        // 5. Cinematic Camera Presets (B-Roll Helper)
        TextMeshProUGUI camHeader = CreateLabel(parent, "CINEMATIC CAMERA PRESETS (B-ROLL HELPER)", 11.5f, new Color(0.55f, 0.90f, 1f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(camHeader.gameObject, 16f);

        Transform camRow1 = CreateHorizontalRow(parent, 28f, 5f);
        CreateButton(camRow1, "WIDE CROSSING (45)", new Color(0.18f, 0.28f, 0.42f, 1f), ApplyCameraPresetWideCrossing);
        CreateButton(camRow1, "LANDMARK / HACHIKO", new Color(0.24f, 0.24f, 0.42f, 1f), ApplyCameraPresetLandmarkFocus);

        Transform camRow2 = CreateHorizontalRow(parent, 28f, 5f);
        CreateButton(camRow2, "TOP-DOWN BLUEPRINT", new Color(0.16f, 0.30f, 0.36f, 1f), ApplyCameraPresetTopDownBlueprint);
        autoOrbitButtonLabel = CreateButton(camRow2, "360 AUTO-ORBIT: OFF", new Color(0.26f, 0.22f, 0.42f, 1f), ToggleCameraPresetAutoOrbit);
    }

    private void SyncLevelDesignLabels()
    {
        if (zoneAButtonLabel != null)
            zoneAButtonLabel.text = showZoneARing ? "ZONE A RING: ON" : "ZONE A RING: OFF";
        if (zoneBButtonLabel != null)
            zoneBButtonLabel.text = showZoneBWalls ? "ZONE B WALLS: ON" : "ZONE B WALLS: OFF";
        if (fiveLaneVisButtonLabel != null)
            fiveLaneVisButtonLabel.text = showFiveLaneArrows ? "5-LANE ARROWS: ON" : "5-LANE ARROWS: OFF";
        if (phaseLightingButtonLabel != null)
            phaseLightingButtonLabel.text = isBossEnragedLighting ? "MOOD: BOSS ENRAGED" : "MOOD: TWILIGHT";
        if (autoOrbitButtonLabel != null)
            autoOrbitButtonLabel.text = isAutoOrbitActive ? "360 AUTO-ORBIT: ON" : "360 AUTO-ORBIT: OFF";
        if (beat4ButtonLabel != null)
            beat4ButtonLabel.text = isBeat4VictoryPreviewOpen ? "CLOSE CLEAR PREVIEW" : "BEAT 4: CLEAR / LOOT";
    }

    // =========================================================================
    // 1. IN-GAME LEVEL DESIGN VISUALIZERS (LINERENDERER — ZERO-GC AFTER BUILD)
    // =========================================================================

    private void EnsureOverlayRoot()
    {
        if (overlayRoot != null) return;
        overlayRoot = new GameObject("[UnifiedDirector_LevelDesignOverlays]");
        overlayRoot.SetActive(!isCleanHudHidden);
    }

    public void ToggleZoneARingVisualizer()
    {
        if (!isStageSessionTainted) return;
        showZoneARing = !showZoneARing;
        if (showZoneARing && zoneARingRoot == null)
        {
            BuildZoneARingOverlay();
        }
        if (zoneARingRoot != null)
        {
            zoneARingRoot.SetActive(showZoneARing);
        }
        SyncLevelDesignLabels();
    }

    public void ToggleZoneBWallsVisualizer()
    {
        if (!isStageSessionTainted) return;
        showZoneBWalls = !showZoneBWalls;
        if (showZoneBWalls && zoneBWallsRoot == null)
        {
            BuildZoneBWallsOverlay();
        }
        if (zoneBWallsRoot != null)
        {
            zoneBWallsRoot.SetActive(showZoneBWalls);
        }
        SyncLevelDesignLabels();
    }

    public void ToggleFiveLaneArrowsVisualizer()
    {
        if (!isStageSessionTainted) return;
        showFiveLaneArrows = !showFiveLaneArrows;
        if (showFiveLaneArrows && fiveLaneArrowsRoot == null)
        {
            BuildFiveLaneArrowsOverlay();
        }
        if (fiveLaneArrowsRoot != null)
        {
            fiveLaneArrowsRoot.SetActive(showFiveLaneArrows);
        }
        SyncLevelDesignLabels();
    }

    private void BuildZoneARingOverlay()
    {
        EnsureOverlayRoot();
        zoneARingRoot = new GameObject("ZoneA_OpenArenaRing");
        zoneARingRoot.transform.SetParent(overlayRoot.transform, false);

        float y = stageArenaFloorY + 0.14f;
        float radius = stageArenaHalfSpan; // 23m radius = 46x46m open arena
        Color ringColor = new Color(0.18f, 0.92f, 1.0f, 0.95f);
        Color gridColor = new Color(0.18f, 0.92f, 1.0f, 0.45f);

        // Outer Circle (64 segments)
        const int segs = 64;
        Vector3[] circlePts = new Vector3[segs + 1];
        for (int i = 0; i <= segs; i++)
        {
            float a = (i / (float)segs) * Mathf.PI * 2f;
            circlePts[i] = new Vector3(stageArenaCenter.x + Mathf.Cos(a) * radius, y, stageArenaCenter.z + Mathf.Sin(a) * radius);
        }
        CreateLineObject(zoneARingRoot.transform, "ZoneA_Circle", circlePts, 0.24f, ringColor, loop: false);

        // 46x46m Square Perimeter Frame
        Vector3[] sqPts =
        {
            new Vector3(stageArenaCenter.x - radius, y, stageArenaCenter.z - radius),
            new Vector3(stageArenaCenter.x + radius, y, stageArenaCenter.z - radius),
            new Vector3(stageArenaCenter.x + radius, y, stageArenaCenter.z + radius),
            new Vector3(stageArenaCenter.x - radius, y, stageArenaCenter.z + radius),
            new Vector3(stageArenaCenter.x - radius, y, stageArenaCenter.z - radius)
        };
        CreateLineObject(zoneARingRoot.transform, "ZoneA_SquareBounds", sqPts, 0.18f, new Color(0.45f, 1f, 0.72f, 0.85f), loop: false);

        // Subtle Center Grid Lines (4 divisions each axis)
        const int divisions = 4;
        for (int d = 1; d < divisions; d++)
        {
            float offset = Mathf.Lerp(-radius, radius, d / (float)divisions);
            CreateLineObject(zoneARingRoot.transform, $"GridX_{d}", new[]
            {
                new Vector3(stageArenaCenter.x + offset, y, stageArenaCenter.z - radius),
                new Vector3(stageArenaCenter.x + offset, y, stageArenaCenter.z + radius)
            }, 0.08f, gridColor, loop: false);

            CreateLineObject(zoneARingRoot.transform, $"GridZ_{d}", new[]
            {
                new Vector3(stageArenaCenter.x - radius, y, stageArenaCenter.z + offset),
                new Vector3(stageArenaCenter.x + radius, y, stageArenaCenter.z + offset)
            }, 0.08f, gridColor, loop: false);
        }
    }

    private void BuildZoneBWallsOverlay()
    {
        EnsureOverlayRoot();
        zoneBWallsRoot = new GameObject("ZoneB_BoundaryWalls");
        zoneBWallsRoot.transform.SetParent(overlayRoot.transform, false);

        Color wallColor = new Color(1.0f, 0.22f, 0.34f, 0.95f);
        int drawn = 0;

        // 1. Auto-detect Shibuya 12-wall UCX_Wall_* or [Shibuya_PerimeterWalls] colliders
        ShibuyaArenaColliderSetup shibuyaSetup = FindAnyObjectByType<ShibuyaArenaColliderSetup>();
        if (shibuyaSetup != null)
        {
            Collider[] cols = shibuyaSetup.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider col = cols[i];
                if (col == null || !col.enabled || !col.gameObject.activeInHierarchy) continue;
                string n = col.gameObject.name;
                bool isWall = n.StartsWith("UCX_Wall_", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("Wall_", StringComparison.OrdinalIgnoreCase);
                if (!isWall) continue;

                DrawBoundsWireframe(zoneBWallsRoot.transform, $"ShibuyaWall_{drawn}", col.bounds, wallColor, 0.22f);
                drawn++;
            }
        }

        // 2. Auto-detect ArenaPlayableBounds (The Action.unity or any custom arena)
        if (drawn == 0 && ArenaPlayableBounds.ActiveBounds != null)
        {
            ArenaPlayableBounds ab = ArenaPlayableBounds.ActiveBounds;
            Collider[] cols = ab.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider col = cols[i];
                if (col == null || !col.enabled || col.isTrigger) continue;
                DrawBoundsWireframe(zoneBWallsRoot.transform, $"ArenaWall_{drawn}", col.bounds, wallColor, 0.18f);
                drawn++;
            }
        }

        // 3. Universal fallback: detect any Wall_* BoxColliders (e.g. ShowcaseSandbox)
        if (drawn == 0)
        {
            BoxCollider[] boxes = FindObjectsByType<BoxCollider>();
            for (int i = 0; i < boxes.Length; i++)
            {
                BoxCollider b = boxes[i];
                if (b == null || !b.enabled || b.isTrigger) continue;
                if (b.gameObject.name.StartsWith("Wall_", StringComparison.OrdinalIgnoreCase))
                {
                    DrawBoundsWireframe(zoneBWallsRoot.transform, $"StageWall_{drawn}", b.bounds, wallColor, 0.20f);
                    drawn++;
                }
            }
        }

        // 4. Final fallback: draw perimeter box at outer edge of arena
        if (drawn == 0)
        {
            Bounds fallbackBounds = new Bounds(stageArenaCenter + Vector3.up * 4f, new Vector3(stageArenaHalfSpan * 2.2f, 8f, stageArenaHalfSpan * 2.2f));
            DrawBoundsWireframe(zoneBWallsRoot.transform, "FallbackPerimeter", fallbackBounds, wallColor, 0.20f);
        }
    }

    private void BuildFiveLaneArrowsOverlay()
    {
        EnsureOverlayRoot();
        fiveLaneArrowsRoot = new GameObject("FiveLane_SpawnFunnelArrows");
        fiveLaneArrowsRoot.transform.SetParent(overlayRoot.transform, false);

        float y = stageArenaFloorY + 0.35f;
        float outerDist = Mathf.Max(10f, stageArenaHalfSpan * 1.35f);
        float innerDist = Mathf.Max(4f, stageArenaHalfSpan * 0.42f);
        Color arrowColor = new Color(1.0f, 0.78f, 0.16f, 0.96f);

        for (int i = 0; i < FiveLaneUnitDirs.Length; i++)
        {
            Vector3 outward = FiveLaneUnitDirs[i];
            Vector3 inward = -outward;
            Vector3 right = Vector3.Cross(Vector3.up, inward).normalized;

            Vector3 startPos = stageArenaCenter + outward * outerDist;
            Vector3 tipPos = stageArenaCenter + outward * innerDist;
            startPos.y = y;
            tipPos.y = y;

            float headLen = Mathf.Clamp((outerDist - innerDist) * 0.24f, 1.4f, 3.6f);
            float headHalfWidth = headLen * 0.65f;
            Vector3 wingLeft = tipPos - inward * headLen + right * headHalfWidth;
            Vector3 wingRight = tipPos - inward * headLen - right * headHalfWidth;

            CreateLineObject(fiveLaneArrowsRoot.transform, $"Lane_{i + 1}_{FiveLaneLabels[i]}_Shaft",
                new[] { startPos, tipPos }, 0.32f, arrowColor, loop: false);
            CreateLineObject(fiveLaneArrowsRoot.transform, $"Lane_{i + 1}_{FiveLaneLabels[i]}_Head",
                new[] { wingLeft, tipPos, wingRight }, 0.32f, arrowColor, loop: false);
        }
    }

    private static void DrawBoundsWireframe(Transform parent, string name, Bounds b, Color color, float width)
    {
        Vector3 min = b.min;
        Vector3 max = b.max;
        float yBot = Mathf.Max(min.y, -0.5f);
        float yTop = Mathf.Min(max.y, yBot + 7.5f);

        // Bottom loop
        CreateLineObject(parent, name + "_Bot", new[]
        {
            new Vector3(min.x, yBot, min.z),
            new Vector3(max.x, yBot, min.z),
            new Vector3(max.x, yBot, max.z),
            new Vector3(min.x, yBot, max.z),
            new Vector3(min.x, yBot, min.z)
        }, width, color, loop: false);

        // Top loop
        CreateLineObject(parent, name + "_Top", new[]
        {
            new Vector3(min.x, yTop, min.z),
            new Vector3(max.x, yTop, min.z),
            new Vector3(max.x, yTop, max.z),
            new Vector3(min.x, yTop, max.z),
            new Vector3(min.x, yTop, min.z)
        }, width, color, loop: false);

        // 4 vertical pillars
        CreateLineObject(parent, name + "_P1", new[] { new Vector3(min.x, yBot, min.z), new Vector3(min.x, yTop, min.z) }, width * 0.85f, color, false);
        CreateLineObject(parent, name + "_P2", new[] { new Vector3(max.x, yBot, min.z), new Vector3(max.x, yTop, min.z) }, width * 0.85f, color, false);
        CreateLineObject(parent, name + "_P3", new[] { new Vector3(max.x, yBot, max.z), new Vector3(max.x, yTop, max.z) }, width * 0.85f, color, false);
        CreateLineObject(parent, name + "_P4", new[] { new Vector3(min.x, yBot, max.z), new Vector3(min.x, yTop, max.z) }, width * 0.85f, color, false);
    }

    private static LineRenderer CreateLineObject(Transform parent, string name, Vector3[] points, float width, Color color, bool loop)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = loop;
        lr.positionCount = points.Length;
        lr.SetPositions(points);
        lr.startWidth = width;
        lr.endWidth = width;
        lr.startColor = color;
        lr.endColor = color;
        lr.sharedMaterial = GetSharedOverlayLineMaterial();
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.allowOcclusionWhenDynamic = false;
        return lr;
    }

    // =========================================================================
    // 2. 5-LANE SPAWN FUNNEL TRIGGER (NW / NE / E / S / W)
    // =========================================================================

    public void SpawnFromFunnelLane(int laneIndex, int countPerLane)
    {
        if (!isStageSessionTainted) return;
        if (minionEnemyPrefab == null)
        {
            Debug.LogWarning("[UnifiedShowcaseDirector] Minion prefab not assigned for 5-Lane funnel spawn.");
            return;
        }

        int idx = Mathf.Clamp(laneIndex, 0, FiveLaneUnitDirs.Length - 1);
        Vector3 laneOutward = FiveLaneUnitDirs[idx];
        Vector3 laneSide = Vector3.Cross(Vector3.up, laneOutward).normalized;

        Vector3 center = StagePlayerSpawner.CurrentPlayer != null
            ? Vector3.Lerp(stageArenaCenter, StagePlayerSpawner.CurrentPlayer.transform.position, 0.35f)
            : stageArenaCenter;

        float laneDistance = Mathf.Clamp(stageArenaHalfSpan * 0.92f, 7.0f, 24.0f);
        int clampedCount = Mathf.Clamp(countPerLane, 1, 5);

        for (int i = 0; i < clampedCount; i++)
        {
            float lateral = clampedCount == 1 ? 0f : Mathf.Lerp(-2.2f, 2.2f, i / (float)(clampedCount - 1));
            float depthStagger = i * 1.4f;
            Vector3 rawPos = center + laneOutward * (laneDistance + depthStagger) + laneSide * lateral;
            Vector3 safePos = ResolveSafeEnemySpawnPosition(rawPos);
            SpawnTrackedEnemyAt(minionEnemyPrefab, safePos, center, isBoss: false);
        }
    }

    public void SpawnAllFiveLanesSimultaneously()
    {
        if (!isStageSessionTainted) return;
        for (int lane = 0; lane < FiveLaneUnitDirs.Length; lane++)
        {
            SpawnFromFunnelLane(lane, 2);
        }
    }

    // =========================================================================
    // 3. PHASE LIGHTING ESCALATION (TWILIGHT <-> BOSS ENRAGED NIGHT + NEON)
    // =========================================================================

    private void CaptureTwilightLightingSnapshot()
    {
        stageMainLight = RenderSettings.sun;
        if (stageMainLight == null)
        {
            Light[] lights = FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    stageMainLight = lights[i];
                    break;
                }
            }
            if (stageMainLight == null && lights.Length > 0)
            {
                stageMainLight = lights[0];
            }
        }

        if (stageMainLight != null)
        {
            twilightLightColor = stageMainLight.color;
            twilightLightIntensity = stageMainLight.intensity;
        }

        twilightAmbientMode = RenderSettings.ambientMode;
        twilightAmbientLight = RenderSettings.ambientLight;
        twilightAmbientSky = RenderSettings.ambientSkyColor;
        twilightAmbientEquator = RenderSettings.ambientEquatorColor;
        twilightAmbientGround = RenderSettings.ambientGroundColor;
        twilightAmbientIntensity = RenderSettings.ambientIntensity;
        twilightFogEnabled = RenderSettings.fog;
        twilightFogColor = RenderSettings.fogColor;
        twilightFogDensity = RenderSettings.fogDensity;
        hasLightingSnapshot = true;
    }

    private void CacheEmissiveNeonRenderers()
    {
        Renderer[] allRenderers = FindObjectsByType<Renderer>();
        var list = new List<EmissiveRendererEntry>(64);

        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (r == null) continue;
            if (r.CompareTag("Player") || r.CompareTag("Enemy")) continue;

            Material sharedMat = r.sharedMaterial;
            if (sharedMat == null || !sharedMat.HasProperty(EmissionColorPropId)) continue;

            string objName = r.gameObject.name;
            bool isNeonNamed = objName.IndexOf("Sign", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Neon", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Screen", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Billboard", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Bld_", StringComparison.OrdinalIgnoreCase) >= 0;

            Color baseEmission = sharedMat.GetColor(EmissionColorPropId);
            float lum = baseEmission.r + baseEmission.g + baseEmission.b;
            if (lum < 0.05f && !isNeonNamed) continue;

            if (lum < 0.05f)
            {
                // Subtle magenta/cyan anime neon tint for sign/building meshes with dark default emission
                baseEmission = (list.Count % 2 == 0)
                    ? new Color(0.95f, 0.20f, 0.55f, 1f) * 0.6f
                    : new Color(0.18f, 0.72f, 1.0f, 1f) * 0.6f;
            }

            list.Add(new EmissiveRendererEntry
            {
                Renderer = r,
                BaseEmissionColor = baseEmission,
                FlickerPhase = (list.Count * 1.37f) % 6.28318f,
                FlickerSpeed = 3.2f + (list.Count % 5) * 1.15f
            });
        }

        cachedEmissiveRenderers = list.ToArray();
    }

    public void TogglePhaseLightingMood()
    {
        SetBossEnragedLighting(!isBossEnragedLighting);
    }

    public void SetBossEnragedLighting(bool enragedNight)
    {
        if (!isStageSessionTainted) return;
        isBossEnragedLighting = enragedNight;
        SyncLevelDesignLabels();
    }

    private void TickPhaseLightingEscalation(float unscaledDt)
    {
        if (!hasLightingSnapshot) return;

        float target = isBossEnragedLighting ? 1f : 0f;
        bool isTransitioning = Mathf.Abs(lightingMoodBlend - target) > 0.002f;
        if (!isTransitioning && !isBossEnragedLighting) return;

        if (isTransitioning)
        {
            float t = 1f - Mathf.Exp(-3.5f * Mathf.Min(unscaledDt, 0.1f));
            lightingMoodBlend = Mathf.Lerp(lightingMoodBlend, target, t);
            if (Mathf.Abs(lightingMoodBlend - target) <= 0.002f)
            {
                lightingMoodBlend = target;
            }
        }

        ApplyLightingBlendImmediate(lightingMoodBlend);
    }

    private void ApplyLightingBlendImmediate(float blend)
    {
        Color nightLightColor = new Color(0.32f, 0.36f, 0.72f, 1f);
        float nightLightIntensity = Mathf.Max(0.18f, twilightLightIntensity * 0.24f);

        if (stageMainLight != null)
        {
            stageMainLight.color = Color.Lerp(twilightLightColor, nightLightColor, blend);
            stageMainLight.intensity = Mathf.Lerp(twilightLightIntensity, nightLightIntensity, blend);
        }

        Color nightSky = new Color(0.05f, 0.05f, 0.14f, 1f);
        Color nightEquator = new Color(0.09f, 0.04f, 0.16f, 1f);
        Color nightGround = new Color(0.03f, 0.02f, 0.06f, 1f);

        RenderSettings.ambientMode = twilightAmbientMode;
        RenderSettings.ambientLight = Color.Lerp(twilightAmbientLight, nightEquator, blend);
        RenderSettings.ambientSkyColor = Color.Lerp(twilightAmbientSky, nightSky, blend);
        RenderSettings.ambientEquatorColor = Color.Lerp(twilightAmbientEquator, nightEquator, blend);
        RenderSettings.ambientGroundColor = Color.Lerp(twilightAmbientGround, nightGround, blend);
        RenderSettings.ambientIntensity = Mathf.Lerp(twilightAmbientIntensity, 0.42f, blend);

        if (blend > 0.01f)
        {
            RenderSettings.fog = true;
            RenderSettings.fogColor = Color.Lerp(twilightFogColor, new Color(0.06f, 0.03f, 0.12f, 1f), blend);
            RenderSettings.fogDensity = Mathf.Lerp(twilightFogEnabled ? twilightFogDensity : 0.0005f, 0.009f, blend);
        }
        else
        {
            RenderSettings.fog = twilightFogEnabled;
            RenderSettings.fogColor = twilightFogColor;
            RenderSettings.fogDensity = twilightFogDensity;
        }

        // Zero-GC Neon Emission Boost + Subtle Flicker via MaterialPropertyBlock
        if (cachedEmissiveRenderers == null || cachedEmissiveRenderers.Length == 0 || neonPropBlock == null) return;

        float now = Time.unscaledTime;
        for (int i = 0; i < cachedEmissiveRenderers.Length; i++)
        {
            EmissiveRendererEntry entry = cachedEmissiveRenderers[i];
            if (entry.Renderer == null) continue;

            if (blend <= 0.002f)
            {
                entry.Renderer.SetPropertyBlock(null);
                continue;
            }

            float flicker = 0.88f + 0.12f * Mathf.Sin(now * entry.FlickerSpeed + entry.FlickerPhase);
            float boost = Mathf.Lerp(1.0f, 2.85f * flicker, blend);
            entry.Renderer.GetPropertyBlock(neonPropBlock);
            neonPropBlock.SetColor(EmissionColorPropId, entry.BaseEmissionColor * boost);
            entry.Renderer.SetPropertyBlock(neonPropBlock);
        }
    }

    // =========================================================================
    // 4. MICRO-FLOW 1-CLICK VIDEO BEATS (STRICTLY ZERO SAVE WRITES)
    // =========================================================================

    public void TriggerBeat1IntroLiminalClue()
    {
        if (!isStageSessionTainted) return;

        if (isPanelOpen) SetPanelOpen(false);
        if (isBeat4VictoryPreviewOpen && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowVictoryPreviewForDirector(false);
            isBeat4VictoryPreviewOpen = false;
        }

        if (ephemeralBeat1Dialogue != null)
        {
            Destroy(ephemeralBeat1Dialogue);
        }

        ephemeralBeat1Dialogue = ScriptableObject.CreateInstance<DialogueData_SO>();
        ephemeralBeat1Dialogue.name = "DirectorPreview_LiminalClue";
        ephemeralBeat1Dialogue.lines = new List<DialogueLine>
        {
            new DialogueLine
            {
                speaker = VNSpeakerType.NPC,
                customSpeakerName = "LIMINAL SIGNAL // CLUE 01",
                emotion = VNEmotionType.Normal,
                defaultText = $"[RIFT RECORDING — {currentSceneName.ToUpperInvariant()}] The twilight crossing fell silent at 17:42. Five roads converge where the barrier cracked."
            },
            new DialogueLine
            {
                speaker = VNSpeakerType.CurrentPlayer,
                emotion = VNEmotionType.Angry,
                defaultText = "They're funneling in from every avenue... Stay inside the open crossing and watch the golden parry telegraph!"
            }
        };

        VNManager.EnsureInstance().StartDialogue(ephemeralBeat1Dialogue, () =>
        {
            if (ephemeralBeat1Dialogue != null)
            {
                Destroy(ephemeralBeat1Dialogue);
                ephemeralBeat1Dialogue = null;
            }
            ApplyTimeScale(1.0f, syncSlider: true);
        });
    }

    public void TriggerBeat2CombatWave()
    {
        if (!isStageSessionTainted) return;

        if (isBeat4VictoryPreviewOpen && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowVictoryPreviewForDirector(false);
            isBeat4VictoryPreviewOpen = false;
        }

        if (isEnemyAiFrozen)
        {
            ToggleFreezeEnemyAI();
        }

        SetBossEnragedLighting(false);
        ApplyTimeScale(1.0f, syncSlider: true);
        ClearAllSandboxEnemies();
        SpawnAllFiveLanesSimultaneously();

        if (isPanelOpen) SetPanelOpen(false);
    }

    public void TriggerBeat3BossEnraged()
    {
        if (!isStageSessionTainted) return;

        if (isBeat4VictoryPreviewOpen && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowVictoryPreviewForDirector(false);
            isBeat4VictoryPreviewOpen = false;
        }

        if (isEnemyAiFrozen)
        {
            ToggleFreezeEnemyAI();
        }

        SetBossEnragedLighting(true);
        ApplyTimeScale(1.0f, syncSlider: true);
        SpawnSandboxBossAsuka();

        if (isPanelOpen) SetPanelOpen(false);
    }

    public void TriggerBeat4ClearLootPreview()
    {
        if (!isStageSessionTainted) return;
        if (BattleHUD.Instance == null) return;

        isBeat4VictoryPreviewOpen = !isBeat4VictoryPreviewOpen;
        if (isBeat4VictoryPreviewOpen && isPanelOpen)
        {
            SetPanelOpen(false);
        }

        BattleHUD.Instance.ShowVictoryPreviewForDirector(isBeat4VictoryPreviewOpen);
        SyncLevelDesignLabels();
    }

    // =========================================================================
    // 5. CINEMATIC CAMERA PRESETS (B-ROLL HELPER)
    // =========================================================================

    private void PositionFreeCamPreset(Vector3 worldPos, Vector3 lookAtWorldPoint, float targetFov)
    {
        if (!isFreeCamActive)
        {
            SetFreeCamActive(true);
        }
        isAutoOrbitActive = false;

        if (freeCamObj == null) return;

        Vector3 dir = lookAtWorldPoint - worldPos;
        Quaternion rot = dir.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(dir.normalized, Vector3.up)
            : Quaternion.identity;

        freeCamObj.transform.SetPositionAndRotation(worldPos, rot);
        SyncFreeCamAnglesFromTransform();
        SetFreeCamFovInternal(targetFov);
        SyncAllToggleLabels();
    }

    public void ApplyCameraPresetWideCrossing()
    {
        if (!isStageSessionTainted) return;
        float dist = Mathf.Clamp(stageArenaHalfSpan * 1.15f, 11f, 30f);
        float height = Mathf.Clamp(stageArenaHalfSpan * 0.42f, 5.5f, 12f);
        Vector3 camPos = stageArenaCenter + new Vector3(-dist * 0.72f, height, -dist * 0.72f);
        PositionFreeCamPreset(camPos, stageArenaCenter + Vector3.up * 1.6f, 45f);
    }

    public void ApplyCameraPresetLandmarkFocus()
    {
        if (!isStageSessionTainted) return;
        Vector3 toCenter = (stageArenaCenter - stageLandmarkPosition);
        toCenter.y = 0f;
        if (toCenter.sqrMagnitude < 0.01f) toCenter = Vector3.back;
        toCenter.Normalize();

        Vector3 camPos = stageLandmarkPosition + toCenter * 10.5f + Vector3.up * 3.4f;
        PositionFreeCamPreset(camPos, stageLandmarkPosition + Vector3.up * 1.2f, 45f);
    }

    public void ApplyCameraPresetTopDownBlueprint()
    {
        if (!isStageSessionTainted) return;
        float altitude = Mathf.Clamp(stageArenaHalfSpan * 2.55f, 24f, 68f);
        Vector3 camPos = stageArenaCenter + new Vector3(0f, altitude, -1.5f);
        PositionFreeCamPreset(camPos, stageArenaCenter, 50f);
    }

    public void ToggleCameraPresetAutoOrbit()
    {
        if (!isStageSessionTainted) return;

        if (!isFreeCamActive)
        {
            SetFreeCamActive(true);
        }

        isAutoOrbitActive = !isAutoOrbitActive;
        if (isAutoOrbitActive)
        {
            autoOrbitPivot = StagePlayerSpawner.CurrentPlayer != null
                ? StagePlayerSpawner.CurrentPlayer.transform.position
                : stageArenaCenter;
            autoOrbitRadius = Mathf.Clamp(stageArenaHalfSpan * 0.72f, 8.5f, 22f);
            autoOrbitHeight = Mathf.Clamp(stageArenaHalfSpan * 0.34f, 4.5f, 10.5f);
            autoOrbitAngleDeg = freeCamObj != null ? freeCamObj.transform.eulerAngles.y : 0f;
            SetFreeCamFovInternal(45f);
            if (isPanelOpen) SetPanelOpen(false);
        }
        else
        {
            SyncFreeCamAnglesFromTransform();
        }

        SyncAllToggleLabels();
    }
}
#endif
