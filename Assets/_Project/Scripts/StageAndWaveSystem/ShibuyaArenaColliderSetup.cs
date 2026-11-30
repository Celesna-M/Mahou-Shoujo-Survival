using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// StageAndWaveSystem: Automatic Arena, Floor, Perimeter Collider & Runtime NavMesh Setup for the Shibuya map (shibuya 1).
/// - Runs at DefaultExecutionOrder(-220) BEFORE StagePlayerSpawner (-190) and WaveSpawner (0), calling Physics.SyncTransforms()
///   and navMeshSurface.BuildNavMesh() right after floor/obstacle colliders are generated so both PlayerSpawnPoint and spawned
///   enemies always have a solid floor and valid NavMesh on frame 0.
/// - Preserves legacy UCX_Wall_* / UCX_Floor_* setup while automatically generating static MeshColliders
///   for shibuya 1.fbx walkable surfaces (Road_Main, Sidewalk_*, GRP_Road) and static obstacles
///   (GRP_Building, Bld_*, barricades, cars, guardrails) whenever legacy UCX meshes are absent.
/// - Auto-generates invisible perimeter boundary walls around the road bounds if legacy UCX_Wall_* meshes are missing,
///   plus an emergency invisible safety floor fallback if zero valid floor meshes exist.
/// </summary>
[DefaultExecutionOrder(-220)]
public class ShibuyaArenaColliderSetup : MonoBehaviour
{
    private const string SafetyFloorObjectName = "[Shibuya_SafetyFloorCollider]";
    private const string FallbackWallsGroupName = "[Shibuya_PerimeterWalls]";

    [Header("Unity Arena Boundary Settings")]
    [Tooltip("Hide invisible arena boundary wall meshes (UCX_Wall_*) in Play Mode while keeping their colliders active.")]
    public bool hideBoundaryWallsInGame = true;

    [Tooltip("Enable the smooth center floor collider (UCX_Floor_CenterArena) when its mesh asset is present.")]
    public bool useSmoothCenterFloorCollider = true;

    [Header("FBX Road, Sidewalk & Static Obstacle Colliders")]
    [Tooltip("Automatically attach static MeshColliders to walkable road and sidewalk meshes (Road_Main, Sidewalk_*, etc.) so the player never falls through the floor.")]
    [SerializeField] private bool addRoadAndSidewalkColliders = true;

    [Tooltip("Automatically attach static MeshColliders to surrounding buildings, barricades, vehicles, and guardrails.")]
    [SerializeField] private bool addBuildingAndObstacleColliders = true;

    [Header("Fallback Boundary Walls & Safety Floor")]
    [Tooltip("If legacy UCX_Wall_* meshes are missing, auto-generate 4 invisible BoxCollider perimeter walls around the walkable road bounds so the player cannot walk off the map edge.")]
    [SerializeField] private bool generateFallbackPerimeterWalls = true;

    [Tooltip("Inset (meters) pulled inward from the outer road renderer bounds for fallback perimeter walls.")]
    [Min(0f)] [SerializeField] private float perimeterWallInset = 1.5f;

    [Tooltip("Height (meters) of auto-generated fallback perimeter walls.")]
    [Min(2f)] [SerializeField] private float perimeterWallHeight = 14f;

    [Tooltip("If zero valid floor MeshColliders are found on this map, auto-generate an invisible BoxCollider floor at Y=0 as a last-resort safety net.")]
    [SerializeField] private bool ensureSafetyFloorFallback = true;

    [Tooltip("Size (X, Z) of the emergency fallback floor BoxCollider if no road/UCX floor mesh exists.")]
    [SerializeField] private Vector2 safetyFloorSize = new Vector2(180f, 180f);

    [Header("Runtime NavMeshSurface Auto-Build")]
    [Tooltip("NavMeshSurface built immediately after floor/arena colliders are generated in Awake() (auto-located or added if unassigned).")]
    [SerializeField] private NavMeshSurface navMeshSurface;

    [Tooltip("Automatically configure and call navMeshSurface.BuildNavMesh() right after colliders are synced in Awake() (before WaveSpawner spawns enemies).")]
    [SerializeField] private bool autoBuildNavMesh = true;

    [Tooltip("Layers included in the Shibuya NavMesh bake. Defaults to Default | Ground | Obstacle when left empty (0).")]
    [SerializeField] private LayerMask navMeshLayerMask;

    private bool hasAppliedThisSession;
    private bool hasBuiltNavMeshThisSession;

    private void Awake()
    {
        ApplyArenaColliders();
    }

    private void OnDestroy()
    {
        hasAppliedThisSession = false;
        hasBuiltNavMeshThisSession = false;
    }

    [ContextMenu("Setup Shibuya Arena Colliders (ตั้งค่ากำแพงกั้นเดินออกอัตโนมัติ)")]
    public void ApplyArenaColliders()
    {
        if (Application.isPlaying && hasAppliedThisSession)
        {
            return;
        }

        Transform[] allChildren = GetComponentsInChildren<Transform>(true);
        int ucxWallColliderCount = 0;
        int ucxFloorColliderCount = 0;
        int floorColliderCount = 0;
        int obstacleColliderCount = 0;
        int skippedMissingUcxCount = 0;

        bool hasRoadBounds = false;
        Bounds roadWorldBounds = default;

        for (int i = 0; i < allChildren.Length; i++)
        {
            Transform child = allChildren[i];
            if (child == null || child == transform) continue;

            string objName = child.name;
            if (objName == SafetyFloorObjectName ||
                objName == FallbackWallsGroupName ||
                HasAncestorNamed(child, FallbackWallsGroupName))
            {
                continue;
            }

            // 1. Legacy UCX Arena Boundary Walls & Smooth Center Floor
            bool isUcxWall = objName.StartsWith("UCX_Wall_");
            bool isUcxFloor = objName.StartsWith("UCX_Floor_");
            if (isUcxWall || isUcxFloor)
            {
                Mesh resolvedMesh = ResolveValidMesh(child);
                MeshCollider existingMc = child.GetComponent<MeshCollider>();

                if (resolvedMesh != null)
                {
                    MeshCollider mc = existingMc != null ? existingMc : child.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = resolvedMesh;
                    mc.convex = false;
                    mc.isTrigger = false;
                    mc.enabled = true;

                    if (isUcxWall)
                    {
                        ucxWallColliderCount++;
                    }
                    else if (isUcxFloor && useSmoothCenterFloorCollider)
                    {
                        ucxFloorColliderCount++;
                        floorColliderCount++;
                    }
                }
                else
                {
                    // Legacy .ma mesh asset missing — disable empty MeshCollider so Unity Physics stays warning-free
                    if (existingMc != null && existingMc.sharedMesh == null)
                    {
                        existingMc.enabled = false;
                    }
                    skippedMissingUcxCount++;
                }

                MeshRenderer mr = child.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    if (isUcxWall)
                    {
                        mr.enabled = !hideBoundaryWallsInGame;
                    }
                    else if (isUcxFloor)
                    {
                        mr.enabled = false;
                        child.gameObject.SetActive(useSmoothCenterFloorCollider && resolvedMesh != null);
                    }
                }

                continue;
            }

            // 2. Walkable Road & Sidewalk Surfaces (shibuya 1.fbx)
            if (addRoadAndSidewalkColliders && IsWalkableGroundMesh(child, objName))
            {
                if (EnsureStaticMeshCollider(child))
                {
                    floorColliderCount++;
                    Renderer rend = child.GetComponent<Renderer>();
                    if (rend != null)
                    {
                        if (!hasRoadBounds)
                        {
                            roadWorldBounds = rend.bounds;
                            hasRoadBounds = true;
                        }
                        else
                        {
                            roadWorldBounds.Encapsulate(rend.bounds);
                        }
                    }
                }
                continue;
            }

            // 3. Surrounding Buildings, Barricades & Major Static Props
            if (addBuildingAndObstacleColliders && IsStaticObstacleMesh(child, objName))
            {
                if (EnsureStaticMeshCollider(child))
                {
                    obstacleColliderCount++;
                }
            }
        }

        // 4. Fallback Perimeter Boundary Walls (when legacy UCX_Wall_* meshes are absent)
        HandleFallbackPerimeterWalls(ucxWallColliderCount, hasRoadBounds, roadWorldBounds);

        // 5. Emergency Safety Floor Fallback (guarantees player can never fall into an infinite void)
        HandleSafetyFloorFallback(floorColliderCount);

        // Immediately sync Physics transforms so StagePlayerSpawner (-190) raycasts and NavMeshSurface see these colliders on frame 0
        Physics.SyncTransforms();

        // 6. Ensure NavMeshSurface exists and build NavMesh immediately after runtime floor colliders are ready
        EnsureAndBuildNavMesh();

        if (Application.isPlaying)
        {
            hasAppliedThisSession = true;
        }
#if UNITY_EDITOR
        else if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(gameObject);
            if (gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(gameObject.scene);
            }
        }
#endif

        int totalUcx = ucxWallColliderCount + ucxFloorColliderCount;
        if (skippedMissingUcxCount > 0)
        {
            Debug.Log(
                $"[ShibuyaArenaColliderSetup] Applied colliders on '{name}': " +
                $"Floor={floorColliderCount}, Obstacles={obstacleColliderCount}, UCX={totalUcx} " +
                $"({skippedMissingUcxCount} legacy UCX_* objects had missing meshes and were safely bypassed with FBX road/sidewalk + perimeter colliders).");
        }
        else
        {
            Debug.Log(
                $"[ShibuyaArenaColliderSetup] Applied colliders on '{name}': " +
                $"UCX={totalUcx}, Floor={floorColliderCount}, Obstacles={obstacleColliderCount}.");
        }
    }

    /// <summary>
    /// Guarantees a NavMeshSurface is attached and configured for the Shibuya floor/arena layers,
    /// then invokes BuildNavMesh() right after colliders are generated (before StagePlayerSpawner and WaveSpawner).
    /// </summary>
    public void EnsureAndBuildNavMesh()
    {
        if (!autoBuildNavMesh) return;
        if (Application.isPlaying && hasBuiltNavMeshThisSession && navMeshSurface != null && navMeshSurface.navMeshData != null)
        {
            return;
        }

        if (navMeshSurface == null)
        {
            navMeshSurface = GetComponent<NavMeshSurface>();
        }
        if (navMeshSurface == null)
        {
            navMeshSurface = GetComponentInChildren<NavMeshSurface>(true);
        }
        if (navMeshSurface == null)
        {
            navMeshSurface = FindAnyObjectByType<NavMeshSurface>();
        }
        if (navMeshSurface == null)
        {
            navMeshSurface = gameObject.AddComponent<NavMeshSurface>();
        }

        if (navMeshSurface == null) return;

        navMeshSurface.enabled = true;
        navMeshSurface.collectObjects = (navMeshSurface.transform == transform)
            ? CollectObjects.Children
            : CollectObjects.All;
        navMeshSurface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        navMeshSurface.layerMask = ResolveNavMeshLayerMask();
        navMeshSurface.ignoreNavMeshAgent = true;
        navMeshSurface.ignoreNavMeshObstacle = true;

        navMeshSurface.BuildNavMesh();

        if (Application.isPlaying)
        {
            hasBuiltNavMeshThisSession = true;
        }
#if UNITY_EDITOR
        else
        {
            EditorUtility.SetDirty(navMeshSurface);
        }
#endif

        Debug.Log($"[ShibuyaArenaColliderSetup] NavMeshSurface built on '{navMeshSurface.gameObject.name}' (layerMask={navMeshSurface.layerMask.value}, collect={navMeshSurface.collectObjects}).");
    }

    private LayerMask ResolveNavMeshLayerMask()
    {
        if (navMeshLayerMask.value != 0)
        {
            return navMeshLayerMask;
        }

        int mask = 1 << 0; // Default (where shibuya 1 road/sidewalk/buildings/perimeter walls reside)
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer != -1) mask |= (1 << groundLayer);
        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        if (obstacleLayer != -1) mask |= (1 << obstacleLayer);
        mask |= (1 << gameObject.layer);
        return mask;
    }

    private static bool IsWalkableGroundMesh(Transform child, string objName)
    {
        // Skip purely visual painted road line/crosswalk decals so CharacterController movement stays silky smooth
        if (objName.StartsWith("Road_Lines") || objName.StartsWith("Crosswalk_"))
        {
            return false;
        }

        if (objName.StartsWith("Road_") ||
            objName.StartsWith("Sidewalk_") ||
            objName.StartsWith("Floor") ||
            objName.StartsWith("Ground"))
        {
            return true;
        }

        return HasAncestorNamed(child, "GRP_Road");
    }

    private static bool IsStaticObstacleMesh(Transform child, string objName)
    {
        // Skip flat/tiny decorative decals and overhead wires so combat movement never snags
        if (objName.Contains("Flyers") ||
            objName.Contains("LostItems") ||
            objName.Contains("Cables") ||
            objName.Contains("Glow"))
        {
            return false;
        }

        if (objName.StartsWith("Bld_") ||
            objName.StartsWith("Building") ||
            objName.StartsWith("Prop_06_Arena_Roadblock") ||
            objName.StartsWith("Prop_06_Barricades") ||
            objName.StartsWith("Prop_09_Car_") ||
            objName.StartsWith("Prop_10_Car_") ||
            objName.StartsWith("Prop_13_Vending_") ||
            objName.StartsWith("Prop_15_Guardrails") ||
            objName.StartsWith("Prop_19_BusStop"))
        {
            return true;
        }

        return HasAncestorNamed(child, "GRP_Building");
    }

    private static bool HasAncestorNamed(Transform node, string ancestorName)
    {
        Transform current = node.parent;
        while (current != null)
        {
            if (current.name == ancestorName)
            {
                return true;
            }
            current = current.parent;
        }
        return false;
    }

    private static Mesh ResolveValidMesh(Transform node)
    {
        MeshFilter mf = node.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            return mf.sharedMesh;
        }

        MeshCollider mc = node.GetComponent<MeshCollider>();
        if (mc != null && mc.sharedMesh != null)
        {
            return mc.sharedMesh;
        }

        return null;
    }

    private static bool EnsureStaticMeshCollider(Transform node)
    {
        MeshFilter mf = node.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            return false;
        }

        Collider existingCollider = node.GetComponent<Collider>();
        if (existingCollider != null)
        {
            if (existingCollider is MeshCollider existingMc && existingMc.sharedMesh == null)
            {
                existingMc.sharedMesh = mf.sharedMesh;
            }
            existingCollider.enabled = true;
            return true;
        }

        MeshCollider mc = node.gameObject.AddComponent<MeshCollider>();
        mc.sharedMesh = mf.sharedMesh;
        mc.convex = false;
        mc.isTrigger = false;
        mc.enabled = true;
        return true;
    }

    private void HandleFallbackPerimeterWalls(int ucxWallColliderCount, bool hasRoadBounds, Bounds roadWorldBounds)
    {
        Transform existingGroup = transform.Find(FallbackWallsGroupName);

        if (!generateFallbackPerimeterWalls || ucxWallColliderCount > 0 || !hasRoadBounds)
        {
            if (existingGroup != null)
            {
                existingGroup.gameObject.SetActive(false);
            }
            return;
        }

        GameObject groupGo;
        if (existingGroup != null)
        {
            groupGo = existingGroup.gameObject;
            groupGo.SetActive(true);
        }
        else
        {
            groupGo = new GameObject(FallbackWallsGroupName);
            groupGo.transform.SetParent(transform, true);
            groupGo.layer = gameObject.layer;
        }

        // Keep perimeter walls axis-aligned in world space around the road bounds
        groupGo.transform.position = Vector3.zero;
        groupGo.transform.rotation = Quaternion.identity;

        float wallThickness = 2f;
        float wallHeight = Mathf.Max(4f, perimeterWallHeight);
        float halfX = Mathf.Max(10f, roadWorldBounds.extents.x - perimeterWallInset);
        float halfZ = Mathf.Max(10f, roadWorldBounds.extents.z - perimeterWallInset);
        float centerX = roadWorldBounds.center.x;
        float centerZ = roadWorldBounds.center.z;
        float centerY = roadWorldBounds.min.y + (wallHeight * 0.5f) - 1f;

        EnsurePerimeterWall(groupGo.transform, "Wall_North",
            new Vector3(centerX, centerY, centerZ + halfZ + wallThickness * 0.5f),
            new Vector3((halfX + wallThickness) * 2f, wallHeight, wallThickness));

        EnsurePerimeterWall(groupGo.transform, "Wall_South",
            new Vector3(centerX, centerY, centerZ - halfZ - wallThickness * 0.5f),
            new Vector3((halfX + wallThickness) * 2f, wallHeight, wallThickness));

        EnsurePerimeterWall(groupGo.transform, "Wall_East",
            new Vector3(centerX + halfX + wallThickness * 0.5f, centerY, centerZ),
            new Vector3(wallThickness, wallHeight, (halfZ + wallThickness) * 2f));

        EnsurePerimeterWall(groupGo.transform, "Wall_West",
            new Vector3(centerX - halfX - wallThickness * 0.5f, centerY, centerZ),
            new Vector3(wallThickness, wallHeight, (halfZ + wallThickness) * 2f));
    }

    private void EnsurePerimeterWall(Transform parent, string wallName, Vector3 worldPos, Vector3 worldSize)
    {
        Transform wallTr = parent.Find(wallName);
        GameObject wallGo;
        if (wallTr != null)
        {
            wallGo = wallTr.gameObject;
            wallGo.SetActive(true);
        }
        else
        {
            wallGo = new GameObject(wallName);
            wallGo.transform.SetParent(parent, true);
            wallGo.layer = gameObject.layer;
        }

        wallGo.transform.position = worldPos;
        wallGo.transform.rotation = Quaternion.identity;

        // Convert desired world size into local BoxCollider size safely regardless of root scale
        Vector3 lossy = wallGo.transform.lossyScale;
        float sx = Mathf.Abs(lossy.x) > 0.0001f ? worldSize.x / Mathf.Abs(lossy.x) : worldSize.x;
        float sy = Mathf.Abs(lossy.y) > 0.0001f ? worldSize.y / Mathf.Abs(lossy.y) : worldSize.y;
        float sz = Mathf.Abs(lossy.z) > 0.0001f ? worldSize.z / Mathf.Abs(lossy.z) : worldSize.z;

        BoxCollider box = wallGo.GetComponent<BoxCollider>();
        if (box == null)
        {
            box = wallGo.AddComponent<BoxCollider>();
        }
        box.center = Vector3.zero;
        box.size = new Vector3(sx, sy, sz);
        box.isTrigger = false;
        box.enabled = true;
    }

    private void HandleSafetyFloorFallback(int validFloorColliderCount)
    {
        Transform existingFallback = transform.Find(SafetyFloorObjectName);

        if (!ensureSafetyFloorFallback || validFloorColliderCount > 0)
        {
            if (existingFallback != null)
            {
                existingFallback.gameObject.SetActive(false);
            }
            return;
        }

        GameObject fallbackGo;
        if (existingFallback != null)
        {
            fallbackGo = existingFallback.gameObject;
            fallbackGo.SetActive(true);
        }
        else
        {
            fallbackGo = new GameObject(SafetyFloorObjectName);
            fallbackGo.transform.SetParent(transform, false);
            fallbackGo.layer = gameObject.layer;
        }

        BoxCollider box = fallbackGo.GetComponent<BoxCollider>();
        if (box == null)
        {
            box = fallbackGo.AddComponent<BoxCollider>();
        }

        box.center = new Vector3(0f, -0.5f, 0f);
        box.size = new Vector3(Mathf.Max(20f, safetyFloorSize.x), 1f, Mathf.Max(20f, safetyFloorSize.y));
        box.isTrigger = false;
        box.enabled = true;

        Debug.LogWarning($"[ShibuyaArenaColliderSetup] No valid floor MeshColliders found on '{name}'; enabled emergency safety floor collider at Y=0.");
    }
}
