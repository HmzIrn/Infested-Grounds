using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Movement for the mannequin. Uses a NavMeshAgent when the scene has a baked NavMesh,
/// and falls back to obstacle-aware steering on the terrain when it does not (the
/// current Scene_A has no baked NavMesh, so the fallback is used at runtime).
/// Supports a hard freeze that stops the agent, root motion and any residual drift.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinMovementController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField, Min(0.05f)] private float approachSpeed = 2.2f;
    [SerializeField, Min(1f)] private float rotationSpeed = 420f;
    [SerializeField, Min(0.05f)] private float stoppingDistance = 1.5f;
    [SerializeField, Min(0.02f)] private float repathInterval = 0.2f;

    [Header("Fallback Steering")]
    [SerializeField, Min(0.05f)] private float obstacleProbeRadius = 0.3f;
    [SerializeField, Min(0f)] private float obstacleProbeHeight = 0.9f;
    [SerializeField, Min(0.5f)] private float groundSnapDistance = 5f;
    [SerializeField, Min(0.1f)] private float stuckTimeout = 1.4f;
    [SerializeField, Min(0.05f)] private float stuckSpeedThreshold = 0.01f;

    private NavMeshAgent agent;
    private Transform player;
    private bool hardFrozen;
    private bool scriptedControl;
    private bool hasNavMeshAgent;
    private Vector3 frozenPosition;
    private Quaternion frozenRotation;
    private float nextRepathTime;
    private float stuckCheckTime;
    private Vector3 lastStuckPosition;
    private float stuckTime;
    private bool isMoving;
    private float distanceToPlayer;
    private bool agentAvailable;
    private Rigidbody body;
    private readonly RaycastHit[] probeHits = new RaycastHit[16];

    private static readonly float[] AvoidanceAngles =
    {
        0f, -35f, 35f, -70f, 70f, -110f, 110f, -150f, 150f, 180f
    };

    public bool IsMoving => isMoving;
    public bool IsHardFrozen => hardFrozen;
    public bool HasNavMeshAgent => hasNavMeshAgent;
    public bool AgentAvailable => agentAvailable;
    public float DistanceToPlayer => distanceToPlayer;
    public Vector3 NavDestination => agentAvailable && agent != null && agent.enabled
        ? agent.destination
        : (player != null ? player.position : transform.position);
    public NavMeshAgent Agent => agent;

    public void Initialize()
    {
        if (body == null)
        {
            body = GetComponent<Rigidbody>();
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                body.constraints = RigidbodyConstraints.FreezeAll;
            }
        }

        if (agent == null)
            agent = GetComponent<NavMeshAgent>();

        if (NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 2f, NavMesh.AllAreas))
        {
            if (agent == null)
                agent = gameObject.AddComponent<NavMeshAgent>();
            hasNavMeshAgent = true;
            agent.speed = approachSpeed;
            agent.acceleration = 12f;
            agent.angularSpeed = 0f;
            agent.stoppingDistance = Mathf.Max(0.05f, stoppingDistance);
            agent.updateRotation = false;
            agent.updatePosition = true;
            agent.autoBraking = true;
            agent.height = 1.8f;
            agent.radius = 0.35f;
            agent.enabled = true;
            if (!agent.isOnNavMesh)
                agent.Warp(navHit.position);
            agentAvailable = true;
        }
        else
        {
            // No baked NavMesh in the scene: use the same direct steering approach
            // as the existing zombie fallback.
            if (agent != null)
                agent.enabled = false;
            hasNavMeshAgent = false;
            agentAvailable = false;
        }

        lastStuckPosition = transform.position;
        stuckCheckTime = Time.time;
    }

    public void SetPlayer(Transform playerTransform)
    {
        player = playerTransform;
    }

    /// <summary>Scripted control disables the agent but does not clamp the transform.</summary>
    public void BeginScriptedControl()
    {
        isMoving = false;
        StopAgent();
        scriptedControl = true;
        hardFrozen = false;
    }

    /// <summary>Freezes the current pose. The transform is clamped in LateUpdate.</summary>
    public void FreezeInPlace()
    {
        isMoving = false;
        StopAgent();
        if (agent != null && agent.enabled)
            agent.enabled = false;
        agentAvailable = false;
        frozenPosition = transform.position;
        frozenRotation = transform.rotation;
        hardFrozen = true;
        scriptedControl = false;
    }

    public void Resume()
    {
        hardFrozen = false;
        scriptedControl = false;
        if (hasNavMeshAgent && agent != null)
        {
            agent.enabled = true;
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 3f, NavMesh.AllAreas))
            {
                agent.Warp(navHit.position);
                agentAvailable = true;
            }
            else
            {
                agentAvailable = false;
            }
            if (agentAvailable)
            {
                agent.isStopped = false;
                agent.speed = approachSpeed;
            }
        }
        lastStuckPosition = transform.position;
        stuckCheckTime = Time.time;
        stuckTime = 0f;
    }

    public void MoveTowards(Transform playerTransform, float deltaTime)
    {
        player = playerTransform;
        if (player == null || hardFrozen || scriptedControl)
        {
            isMoving = false;
            return;
        }

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        distanceToPlayer = toPlayer.magnitude;
        if (distanceToPlayer < 0.001f)
        {
            isMoving = false;
            return;
        }

        FaceDirection(toPlayer, deltaTime);

        if (hasNavMeshAgent && agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agentAvailable = true;
            agent.speed = approachSpeed;
            agent.stoppingDistance = Mathf.Max(0.05f, stoppingDistance);
            agent.isStopped = false;
            if (Time.time >= nextRepathTime)
            {
                nextRepathTime = Time.time + repathInterval;
                if (!agent.SetDestination(player.position))
                {
                    agentAvailable = false;
                }
            }

            if (agentAvailable && agent.pathStatus != NavMeshPathStatus.PathInvalid)
            {
                isMoving = agent.velocity.sqrMagnitude > 0.0004f ||
                    (agent.remainingDistance > agent.stoppingDistance + 0.05f);
                if (agent.remainingDistance <= agent.stoppingDistance + 0.1f &&
                    distanceToPlayer > stoppingDistance + 0.6f)
                {
                    // The agent reached an invalid/partial endpoint but the player is
                    // still far away; use the fallback to slide around the obstruction.
                    MoveWithoutNavMesh(toPlayer / distanceToPlayer, deltaTime);
                }
                return;
            }
        }

        agentAvailable = false;
        MoveWithoutNavMesh(toPlayer / distanceToPlayer, deltaTime);
    }

    public void Stop()
    {
        isMoving = false;
        StopAgent();
    }

    private void StopAgent()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
            agent.velocity = Vector3.zero;
        }
    }

    private void MoveWithoutNavMesh(Vector3 targetDirection, float deltaTime)
    {
        float stepDistance = approachSpeed * deltaTime;
        if (stepDistance <= 0f)
        {
            isMoving = false;
            return;
        }

        Vector3 probeOrigin = transform.position + Vector3.up * obstacleProbeHeight;
        foreach (float angle in AvoidanceAngles)
        {
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * targetDirection;
            if (IsBlocked(probeOrigin, direction, stepDistance + 0.45f))
                continue;

            Vector3 nextPosition = transform.position + direction * stepDistance;
            if (!TryGround(nextPosition, out Vector3 grounded))
                continue;

            transform.position = grounded;
            isMoving = true;
            UpdateStuckState();
            return;
        }

        isMoving = false;
        UpdateStuckState();
    }

    private bool IsBlocked(Vector3 origin, Vector3 direction, float distance)
    {
        int count = Physics.SphereCastNonAlloc(origin, obstacleProbeRadius, direction, probeHits,
            distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = probeHits[i].collider;
            if (hitCollider == null)
                continue;
            // The mannequin's own capsule must never count as an obstacle.
            if (IsPartOf(hitCollider.transform, transform))
                continue;
            return true;
        }
        return false;
    }

    private bool TryGround(Vector3 position, out Vector3 grounded)
    {
        Vector3 rayOrigin = position + Vector3.up * 2.5f;
        float maxDistance = groundSnapDistance + 2.5f;
        int count = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, probeHits, maxDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float nearestDistance = float.PositiveInfinity;
        grounded = default;
        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = probeHits[i].collider;
            if (hitCollider == null)
                continue;
            // Ignore the mannequin itself and the player; otherwise the mannequin
            // would stand on its own capsule (climbing into the air) or on the player.
            if (IsPartOf(hitCollider.transform, transform))
                continue;
            if (player != null && IsPartOf(hitCollider.transform, player))
                continue;
            if (probeHits[i].distance >= nearestDistance)
                continue;
            nearestDistance = probeHits[i].distance;
            grounded = probeHits[i].point;
        }

        if (float.IsPositiveInfinity(nearestDistance))
            return false;

        if (Mathf.Abs(grounded.y - transform.position.y) > groundSnapDistance)
            return false;

        return true;
    }

    private static bool IsPartOf(Transform candidate, Transform root)
    {
        if (candidate == null || root == null)
            return false;
        return candidate == root || candidate.IsChildOf(root);
    }

    private void UpdateStuckState()
    {
        if (Time.time < stuckCheckTime + 0.5f)
            return;

        float moved = Vector3.Distance(new Vector3(transform.position.x, 0f, transform.position.z),
            new Vector3(lastStuckPosition.x, 0f, lastStuckPosition.z));
        if (moved < stuckSpeedThreshold)
            stuckTime += Time.time - stuckCheckTime;
        else
            stuckTime = 0f;

        lastStuckPosition = transform.position;
        stuckCheckTime = Time.time;

        if (stuckTime >= stuckTimeout && isMoving)
        {
            // Keep trying occasionally instead of vibrating against the obstacle.
            stuckTime = 0f;
            isMoving = false;
        }
    }

    private void FaceDirection(Vector3 direction, float deltaTime)
    {
        if (direction.sqrMagnitude < 0.0001f)
            return;
        Quaternion target = Quaternion.LookRotation(direction, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target,
            rotationSpeed * deltaTime);
    }

    private void LateUpdate()
    {
        if (!hardFrozen)
            return;
        transform.SetPositionAndRotation(frozenPosition, frozenRotation);
    }

    private void OnDrawGizmosSelected()
    {
        if (agent != null && agent.enabled && agent.hasPath)
        {
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.9f);
            Vector3[] corners = agent.path.corners;
            for (int i = 0; i < corners.Length - 1; i++)
                Gizmos.DrawLine(corners[i], corners[i + 1]);
            Gizmos.DrawWireSphere(agent.destination, 0.35f);
        }

        Gizmos.color = new Color(1f, 0.35f, 0.25f, 0.7f);
        Gizmos.DrawWireSphere(transform.position, stoppingDistance);
    }
}
