using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// StageAndWaveSystem: Standardized Player Spawn Point marker for combat stages.
/// - Place one in every combat scene (The Action, Shibuya, future stages) instead of pre-placing a Player.
/// - Safely snaps the spawn point to solid ground and/or NavMesh (Zero-GC NonAlloc raycast) so any character
///   spawns upright on walkable terrain without clipping through floors.
/// </summary>
public class PlayerSpawnPoint : MonoBehaviour
{
    [Header("Safe Ground & NavMesh Snap Settings")]
    [Tooltip("Raycast downward to place the player's feet cleanly on solid ground.")]
    [SerializeField] private bool snapToGround = true;

    [Tooltip("Height above this transform to start the downward ground raycast.")]
    [Min(0.1f)] [SerializeField] private float groundCheckStartHeight = 2.0f;

    [Tooltip("Maximum downward raycast distance when snapping to ground.")]
    [Min(0.5f)] [SerializeField] private float groundCheckMaxDistance = 10.0f;

    [Tooltip("Small vertical lift above detected ground to prevent CharacterController skin clipping.")]
    [SerializeField] private float groundLiftOffset = 0.05f;

    [Tooltip("If enabled, validates/snaps the spawn coordinate onto the nearest NavMesh point if available.")]
    [SerializeField] private bool snapToNavMeshIfAvailable = true;

    [Tooltip("Search radius when snapping onto NavMesh.")]
    [Min(0.5f)] [SerializeField] private float navMeshSampleRadius = 4.0f;

    [Tooltip("Optional custom ground layer mask. Leave at -1 to auto-exclude Player, Enemy, Ignore Raycast, and UI.")]
    [SerializeField] private LayerMask groundLayers = -1;

    private static readonly RaycastHit[] GroundHitBuffer = new RaycastHit[12];
    private static int cachedDefaultGroundMask;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cachedDefaultGroundMask = 0;
    }

    public void ResolveSafeSpawnPose(out Vector3 position, out Quaternion rotation)
    {
        ResolveSafePoseInternal(
            transform.position,
            transform.rotation,
            snapToGround,
            snapToNavMeshIfAvailable,
            groundCheckStartHeight,
            groundCheckMaxDistance,
            groundLiftOffset,
            navMeshSampleRadius,
            groundLayers,
            out position,
            out rotation);
    }

    /// <summary>
    /// Static fallback resolver used when a combat scene has no explicit PlayerSpawnPoint object yet.
    /// </summary>
    public static void ResolveSafeFallbackPose(Vector3 desiredPos, Quaternion desiredRot, out Vector3 position, out Quaternion rotation)
    {
        ResolveSafePoseInternal(
            desiredPos,
            desiredRot,
            snapToGround: true,
            snapToNavMesh: true,
            startHeight: 2.5f,
            maxDistance: 12.0f,
            liftOffset: 0.05f,
            navRadius: 6.0f,
            customMask: -1,
            out position,
            out rotation);
    }

    private static void ResolveSafePoseInternal(
        Vector3 desiredPos,
        Quaternion desiredRot,
        bool snapToGround,
        bool snapToNavMesh,
        float startHeight,
        float maxDistance,
        float liftOffset,
        float navRadius,
        LayerMask customMask,
        out Vector3 finalPos,
        out Quaternion finalRot)
    {
        finalPos = desiredPos;
        Vector3 forward = desiredRot * Vector3.forward;
        forward.y = 0f;
        finalRot = forward.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(forward.normalized, Vector3.up)
            : Quaternion.identity;

        bool foundGround = false;

        if (snapToGround)
        {
            int mask = ResolveGroundMask(customMask);
            Vector3 rayOrigin = desiredPos + Vector3.up * Mathf.Max(0.25f, startHeight);
            int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, GroundHitBuffer, Mathf.Max(1f, maxDistance), mask, QueryTriggerInteraction.Ignore);

            float closestDist = float.MaxValue;
            Vector3 bestPoint = desiredPos;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = GroundHitBuffer[i];
                if (h.collider == null) continue;
                if (h.collider.CompareTag("Player") || h.collider.CompareTag("Enemy")) continue;

                if (h.distance < closestDist)
                {
                    closestDist = h.distance;
                    bestPoint = h.point;
                    foundGround = true;
                }
            }

            if (foundGround)
            {
                finalPos = bestPoint + Vector3.up * liftOffset;
            }
        }

        if (snapToNavMesh)
        {
            if (NavMesh.SamplePosition(finalPos, out NavMeshHit navHit, Mathf.Max(0.5f, navRadius), NavMesh.AllAreas))
            {
                if (!foundGround)
                {
                    finalPos = navHit.position + Vector3.up * liftOffset;
                }
                else
                {
                    // Keep exact solid collider Y if close to NavMesh; otherwise trust NavMesh floor
                    float yDiff = Mathf.Abs(navHit.position.y - finalPos.y);
                    finalPos = new Vector3(navHit.position.x, yDiff <= 1.25f ? finalPos.y : navHit.position.y + liftOffset, navHit.position.z);
                }
            }
        }
    }

    private static int ResolveGroundMask(LayerMask customMask)
    {
        if (customMask.value != -1 && customMask.value != 0)
            return customMask.value;

        if (cachedDefaultGroundMask == 0)
        {
            int excluded = LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
            cachedDefaultGroundMask = ~excluded;
        }
        return cachedDefaultGroundMask;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.15f, 0.92f, 1.0f, 0.85f);
        Vector3 basePos = transform.position;
        Gizmos.DrawWireSphere(basePos + Vector3.up * 0.45f, 0.35f);
        Gizmos.DrawWireSphere(basePos + Vector3.up * 1.45f, 0.35f);
        Gizmos.DrawLine(basePos, basePos + Vector3.up * 1.8f);

        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 arrowStart = basePos + Vector3.up * 0.95f;
        Vector3 arrowEnd = arrowStart + fwd * 1.35f;
        Gizmos.color = new Color(1.0f, 0.85f, 0.2f, 0.95f);
        Gizmos.DrawLine(arrowStart, arrowEnd);
        Gizmos.DrawSphere(arrowEnd, 0.1f);
    }
}
