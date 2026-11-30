using UnityEngine;

/// <summary>
/// StageAndWaveSystem: Hard XZ Playable-Arena Bounds & Solid Perimeter Wall Enforcer (Zero-GC Hot Path).
/// - Guarantees NO dash, dodge, melee lunge, knockback, or physics push can ever move the player outside the floor edges.
/// - Automatically converts an enclosing reference BoxCollider (e.g., room bounds used by WaveSpawner) to isTrigger = true
///   so standing inside it never causes PhysX outward depenetration ejection.
/// - Optionally generates 4 thick invisible BoxCollider perimeter walls flush with the floor edges so CapsuleCasts and
///   CharacterController sweeps always collide cleanly against solid volume geometry.
/// </summary>
[DefaultExecutionOrder(-210)]
public class ArenaPlayableBounds : MonoBehaviour
{
    private const string PerimeterWallsGroupName = "[Arena_PerimeterWalls]";

    [Header("Playable Floor Bounds")]
    [Tooltip("Optional reference Collider (e.g., room BoxCollider) whose world XZ bounds define the floor edges.")]
    [SerializeField] private Collider referenceBoundsCollider;

    [Tooltip("Force a referenced BoxCollider to isTrigger = true at runtime so standing inside it never triggers PhysX solid-box ejection.")]
    [SerializeField] private bool forceReferenceColliderAsTrigger = true;

    [Tooltip("Inward safety margin (meters) pulled inside the floor edges so no dash, knockback, or movement can ever exit the floor.")]
    [Min(0f)] [SerializeField] private float inwardMargin = 0.5f;

    [Tooltip("Fallback world-space minimum XZ floor coordinates used when referenceBoundsCollider is unassigned.")]
    [SerializeField] private Vector2 fallbackMinXZ = new Vector2(-12.418f, -15.854f);

    [Tooltip("Fallback world-space maximum XZ floor coordinates used when referenceBoundsCollider is unassigned.")]
    [SerializeField] private Vector2 fallbackMaxXZ = new Vector2(19.595f, 17.756f);

    [Header("Thick Solid Perimeter Wall Colliders")]
    [Tooltip("Auto-generate 4 thick invisible BoxCollider boundary walls flush with the outer floor edges so swept casts never tunnel through thin single-sided room meshes.")]
    [SerializeField] private bool ensurePerimeterWalls = true;

    [Tooltip("Height (meters) of auto-generated boundary walls.")]
    [Min(2f)] [SerializeField] private float perimeterWallHeight = 10f;

    [Tooltip("Thickness (meters) of auto-generated boundary walls.")]
    [Min(0.5f)] [SerializeField] private float perimeterWallThickness = 2f;

    private float floorMinX;
    private float floorMaxX;
    private float floorMinZ;
    private float floorMaxZ;
    private float floorBaseY;

    private float clampedMinX;
    private float clampedMaxX;
    private float clampedMinZ;
    private float clampedMaxZ;
    private bool isInitialized;

    public static ArenaPlayableBounds ActiveBounds { get; private set; }

    public float MinX => clampedMinX;
    public float MaxX => clampedMaxX;
    public float MinZ => clampedMinZ;
    public float MaxZ => clampedMaxZ;
    public float InwardMargin => inwardMargin;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ActiveBounds = null;
    }

    private void Awake()
    {
        RefreshBoundsAndWalls();
    }

    private void OnEnable()
    {
        ActiveBounds = this;
        if (!isInitialized)
        {
            RefreshBoundsAndWalls();
        }
    }

    private void OnDisable()
    {
        if (ActiveBounds == this)
        {
            ActiveBounds = null;
        }
    }

    private void OnDestroy()
    {
        if (ActiveBounds == this)
        {
            ActiveBounds = null;
        }
    }

    [ContextMenu("Refresh Playable Bounds & Perimeter Walls")]
    public void RefreshBoundsAndWalls()
    {
        if (forceReferenceColliderAsTrigger && referenceBoundsCollider is BoxCollider refBox && !refBox.isTrigger)
        {
            refBox.isTrigger = true;
        }

        if (referenceBoundsCollider != null)
        {
            Bounds b = referenceBoundsCollider.bounds;
            floorMinX = b.min.x;
            floorMaxX = b.max.x;
            floorMinZ = b.min.z;
            floorMaxZ = b.max.z;
            floorBaseY = b.min.y;
        }
        else
        {
            floorMinX = Mathf.Min(fallbackMinXZ.x, fallbackMaxXZ.x);
            floorMaxX = Mathf.Max(fallbackMinXZ.x, fallbackMaxXZ.x);
            floorMinZ = Mathf.Min(fallbackMinXZ.y, fallbackMaxXZ.y);
            floorMaxZ = Mathf.Max(fallbackMinXZ.y, fallbackMaxXZ.y);
            floorBaseY = transform.position.y;
        }

        float safeMarginX = Mathf.Min(Mathf.Max(0f, inwardMargin), (floorMaxX - floorMinX) * 0.45f);
        float safeMarginZ = Mathf.Min(Mathf.Max(0f, inwardMargin), (floorMaxZ - floorMinZ) * 0.45f);

        clampedMinX = floorMinX + safeMarginX;
        clampedMaxX = floorMaxX - safeMarginX;
        clampedMinZ = floorMinZ + safeMarginZ;
        clampedMaxZ = floorMaxZ - safeMarginZ;
        isInitialized = true;

        if (ensurePerimeterWalls)
        {
            EnsureSolidPerimeterWalls();
        }

        Physics.SyncTransforms();
    }

    /// <summary>
    /// Strictly clamps a world position's X and Z coordinates inside the playable arena floor bounds
    /// (floor edges shrunk inward by inwardMargin). Zero-GC hot path.
    /// </summary>
    public Vector3 ClampPositionXZ(Vector3 worldPosition, out bool wasClamped)
    {
        if (!isInitialized)
        {
            RefreshBoundsAndWalls();
        }

        float cx = Mathf.Clamp(worldPosition.x, clampedMinX, clampedMaxX);
        float cz = Mathf.Clamp(worldPosition.z, clampedMinZ, clampedMaxZ);
        wasClamped = !Mathf.Approximately(cx, worldPosition.x) || !Mathf.Approximately(cz, worldPosition.z);
        return new Vector3(cx, worldPosition.y, cz);
    }

    /// <summary>
    /// Returns true if the supplied world position lies strictly inside the playable XZ bounds.
    /// </summary>
    public bool IsInsideBoundsXZ(Vector3 worldPosition)
    {
        if (!isInitialized)
        {
            RefreshBoundsAndWalls();
        }

        return worldPosition.x >= clampedMinX && worldPosition.x <= clampedMaxX &&
               worldPosition.z >= clampedMinZ && worldPosition.z <= clampedMaxZ;
    }

    private void EnsureSolidPerimeterWalls()
    {
        int wallLayer = LayerMask.NameToLayer("Obstacle");
        if (wallLayer == -1) wallLayer = 0;

        Transform existingGroup = transform.Find(PerimeterWallsGroupName);
        GameObject groupGo;
        if (existingGroup != null)
        {
            groupGo = existingGroup.gameObject;
            groupGo.SetActive(true);
        }
        else
        {
            groupGo = new GameObject(PerimeterWallsGroupName);
            groupGo.transform.SetParent(transform, true);
        }

        groupGo.layer = wallLayer;
        groupGo.transform.position = Vector3.zero;
        groupGo.transform.rotation = Quaternion.identity;
        groupGo.transform.localScale = Vector3.one;

        float thickness = Mathf.Max(0.5f, perimeterWallThickness);
        float height = Mathf.Max(2f, perimeterWallHeight);
        float spanX = (floorMaxX - floorMinX) + (thickness * 2f);
        float spanZ = (floorMaxZ - floorMinZ) + (thickness * 2f);
        float centerX = (floorMinX + floorMaxX) * 0.5f;
        float centerZ = (floorMinZ + floorMaxZ) * 0.5f;
        float centerY = floorBaseY + (height * 0.5f) - 1f;

        EnsureWallBox(groupGo.transform, "Wall_North",
            new Vector3(centerX, centerY, floorMaxZ + (thickness * 0.5f)),
            new Vector3(spanX, height, thickness), wallLayer);

        EnsureWallBox(groupGo.transform, "Wall_South",
            new Vector3(centerX, centerY, floorMinZ - (thickness * 0.5f)),
            new Vector3(spanX, height, thickness), wallLayer);

        EnsureWallBox(groupGo.transform, "Wall_East",
            new Vector3(floorMaxX + (thickness * 0.5f), centerY, centerZ),
            new Vector3(thickness, height, spanZ), wallLayer);

        EnsureWallBox(groupGo.transform, "Wall_West",
            new Vector3(floorMinX - (thickness * 0.5f), centerY, centerZ),
            new Vector3(thickness, height, spanZ), wallLayer);
    }

    private static void EnsureWallBox(Transform parent, string wallName, Vector3 worldPos, Vector3 worldSize, int layer)
    {
        Transform existing = parent.Find(wallName);
        GameObject wallGo;
        if (existing != null)
        {
            wallGo = existing.gameObject;
            wallGo.SetActive(true);
        }
        else
        {
            wallGo = new GameObject(wallName);
            wallGo.transform.SetParent(parent, true);
        }

        wallGo.layer = layer;
        wallGo.transform.position = worldPos;
        wallGo.transform.rotation = Quaternion.identity;
        wallGo.transform.localScale = Vector3.one;

        BoxCollider box = wallGo.GetComponent<BoxCollider>();
        if (box == null)
        {
            box = wallGo.AddComponent<BoxCollider>();
        }
        box.center = Vector3.zero;
        box.size = worldSize;
        box.isTrigger = false;
        box.enabled = true;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        float minX;
        float maxX;
        float minZ;
        float maxZ;
        float baseY;

        if (referenceBoundsCollider != null)
        {
            Bounds b = referenceBoundsCollider.bounds;
            minX = b.min.x + inwardMargin;
            maxX = b.max.x - inwardMargin;
            minZ = b.min.z + inwardMargin;
            maxZ = b.max.z - inwardMargin;
            baseY = b.min.y;
        }
        else
        {
            minX = Mathf.Min(fallbackMinXZ.x, fallbackMaxXZ.x) + inwardMargin;
            maxX = Mathf.Max(fallbackMinXZ.x, fallbackMaxXZ.x) - inwardMargin;
            minZ = Mathf.Min(fallbackMinXZ.y, fallbackMaxXZ.y) + inwardMargin;
            maxZ = Mathf.Max(fallbackMinXZ.y, fallbackMaxXZ.y) - inwardMargin;
            baseY = transform.position.y;
        }

        Vector3 center = new Vector3((minX + maxX) * 0.5f, baseY + 1.5f, (minZ + maxZ) * 0.5f);
        Vector3 size = new Vector3(Mathf.Max(0.1f, maxX - minX), 3.0f, Mathf.Max(0.1f, maxZ - minZ));
        Gizmos.color = new Color(0.15f, 1f, 0.45f, 0.85f);
        Gizmos.DrawWireCube(center, size);
    }
#endif
}
