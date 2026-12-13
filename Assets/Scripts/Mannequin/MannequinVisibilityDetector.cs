using UnityEngine;

/// <summary>
/// Camera-driven visibility test for a mannequin. Visibility is evaluated from the
/// player's actual camera direction (not a body forward vector), with a configurable
/// horizontal FOV, maximum distance, multiple sample points, line-of-sight raycasts,
/// a fixed check interval and a short grace period that prevents flicker.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinVisibilityDetector : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField, Range(1f, 179f)] private float horizontalFieldOfView = 80f;
    [SerializeField, Min(1f)] private float maxDistance = 35f;
    [SerializeField, Min(0.01f)] private float checkInterval = 0.05f;
    [SerializeField, Min(0f)] private float visibilityGrace = 0.2f;
    [SerializeField] private LayerMask obstructionMask = ~0;
    [SerializeField] private bool requireLineOfSight = true;

    [Header("Sample Points")]
    [SerializeField] private Transform[] samplePoints = new Transform[0];

    private Transform owner;
    private bool isVisible;
    private bool lastCheckVisible;
    private float lastCheckTime = float.NegativeInfinity;
    private float lastVisibleTime = float.NegativeInfinity;
    private Vector3 lastSeenPoint;
    private Vector3 lastCheckedPoint;
    private Collider lastBlocker;
    private float lastDistance;
    private float lastAngle;
    private readonly RaycastHit[] hitBuffer = new RaycastHit[16];

    public bool IsVisible => isVisible;
    public bool IsWithinGrace => Time.time - lastVisibleTime <= visibilityGrace;
    public float HorizontalFieldOfView => horizontalFieldOfView;
    public float MaxDistance => maxDistance;
    public float CheckInterval => checkInterval;
    public float VisibilityGrace => visibilityGrace;
    public Transform[] SamplePoints => samplePoints;
    public bool LastCheckVisible => lastCheckVisible;
    public Vector3 LastSeenPoint => lastSeenPoint;
    public Vector3 LastCheckedPoint => lastCheckedPoint;
    public Collider LastBlocker => lastBlocker;
    public float LastDistance => lastDistance;
    public float LastAngle => lastAngle;

    public void Configure(Transform ownerTransform, Transform[] points)
    {
        owner = ownerTransform;
        samplePoints = points;
    }

    public void ResetVisibility()
    {
        isVisible = false;
        lastCheckVisible = false;
        lastCheckTime = float.NegativeInfinity;
        lastVisibleTime = float.NegativeInfinity;
        lastBlocker = null;
    }

    /// <summary>
    /// Evaluates visibility. Call this every frame; the configured check interval is
    /// handled internally and the cached result is returned between checks.
    /// </summary>
    public bool Evaluate(Transform playerRoot, Camera playerCamera)
    {
        float now = Time.time;
        if (now - lastCheckTime < checkInterval)
            return isVisible;

        lastCheckTime = now;
        bool seen = false;
        lastBlocker = null;
        lastAngle = 180f;
        lastDistance = float.PositiveInfinity;
        lastCheckedPoint = transform.position + Vector3.up * 1.5f;

        if (playerCamera == null || owner == null)
        {
            isVisible = false;
            lastCheckVisible = false;
            return false;
        }

        Transform cameraTransform = playerCamera.transform;
        Vector3 cameraPosition = cameraTransform.position;
        Vector3 cameraForward = cameraTransform.forward;
        float halfFieldOfView = horizontalFieldOfView * 0.5f;
        Transform[] points = samplePoints;
        int count = points != null ? points.Length : 0;

        for (int i = 0; i <= count; i++)
        {
            Transform pointTransform = i < count && points[i] != null ? points[i] : null;
            Vector3 point = pointTransform != null
                ? pointTransform.position
                : owner.position + Vector3.up * 1.5f;

            Vector3 toPoint = point - cameraPosition;
            float distance = toPoint.magnitude;
            if (distance < 0.05f || distance > maxDistance)
                continue;

            float angle = Vector3.Angle(cameraForward, toPoint);
            if (i == 0 || angle < lastAngle)
            {
                lastAngle = angle;
                lastDistance = distance;
                lastCheckedPoint = point;
            }

            if (angle > halfFieldOfView)
                continue;

            if (requireLineOfSight)
            {
                Collider blocker = FindBlocker(cameraPosition, toPoint, distance, playerRoot);
                if (blocker != null)
                {
                    lastBlocker = blocker;
                    continue;
                }
            }

            seen = true;
            lastSeenPoint = point;
            break;
        }

        lastCheckVisible = seen;
        if (seen)
        {
            lastVisibleTime = now;
            isVisible = true;
        }
        else if (now - lastVisibleTime > visibilityGrace)
        {
            isVisible = false;
        }

        return isVisible;
    }

    private Collider FindBlocker(Vector3 origin, Vector3 toPoint, float distance, Transform playerRoot)
    {
        Vector3 direction = toPoint / Mathf.Max(distance, 0.0001f);
        int count = Physics.RaycastNonAlloc(origin, direction, hitBuffer, distance + 0.05f,
            obstructionMask, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = hitBuffer[i].collider;
            if (hitCollider == null)
                continue;
            if (IsPartOf(hitCollider.transform, owner) || IsPartOf(hitCollider.transform, playerRoot))
                continue;
            if (hitBuffer[i].distance < nearestDistance)
            {
                nearestDistance = hitBuffer[i].distance;
                nearest = hitCollider;
            }
        }
        return nearest;
    }

    private static bool IsPartOf(Transform candidate, Transform root)
    {
        if (candidate == null || root == null)
            return false;
        return candidate == root || candidate.IsChildOf(root);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, maxDistance);

        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
        if (samplePoints != null)
        {
            for (int i = 0; i < samplePoints.Length; i++)
            {
                if (samplePoints[i] == null)
                    continue;
                Gizmos.DrawWireSphere(samplePoints[i].position, 0.08f);
                Gizmos.DrawLine(transform.position, samplePoints[i].position);
            }
        }
    }
}
