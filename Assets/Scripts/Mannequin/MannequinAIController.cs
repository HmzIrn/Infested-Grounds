using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// MiSide-inspired mannequin enemy. It is stationary while the player's camera can see
/// it, approaches when unseen, freezes immediately on visibility, and starts a single
/// exclusive, camera-locked attack encounter when it reaches attack range. The state
/// machine is Idle -> Approaching -> Observed -> AttackPreparation -> Attack ->
/// AttackRecovery. All movement is agent/steering based; nothing is teleported.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinAIController : MonoBehaviour
{
    public enum MannequinState
    {
        Idle,
        Approaching,
        Observed,
        AttackPreparation,
        Attack,
        AttackRecovery
    }

    [Header("Encounter")]
    [SerializeField, Min(0.5f)] private float attackDistance = 2.1f;
    [SerializeField, Min(0.3f)] private float attackStandDistance = 1.35f;
    [SerializeField, Min(0.05f)] private float attackPreparationDuration = 0.85f;
    [SerializeField, Min(0f)] private float maxAttackGlideDistance = 1.4f;
    [SerializeField, Min(1f)] private float maxPursuitDistance = 35f;
    [SerializeField, Min(0f)] private float postEncounterCooldown = 12f;
    [SerializeField, Min(0.1f)] private float playerSearchInterval = 0.5f;
    [SerializeField] private AnimationCurve alignmentEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Player")]
    [SerializeField, Min(0.1f)] private float playerHeadHeight = 1.55f;

    [Header("References")]
    [SerializeField] private MannequinVisibilityDetector visibilityDetector;
    [SerializeField] private MannequinMovementController movementController;
    [SerializeField] private MannequinAttackController attackController;
    [SerializeField] private MannequinAnimationController animationController;
    [SerializeField] private Transform cameraLookTarget;
    [SerializeField] private Transform attackPosition;
    [SerializeField] private Transform attackAlignmentTarget;
    [SerializeField] private Transform attackHitbox;

    [Header("Debug")]
    [SerializeField] private bool showDebugOverlay;
    [SerializeField] private bool drawRuntimeGizmos = true;
    [SerializeField] private Vector2 debugOverlayOffset = Vector2.zero;

    private MannequinEncounterManager manager;
    private Transform player;
    private Camera playerCamera;
    private InfestedPlayerHealth playerHealth;
    private Transform chestPoint;

    private MannequinState state = MannequinState.Idle;
    private bool suspended;
    private bool encounterActive;
    private bool damageReported;

    private float stateTime;
    private float nextEncounterTime;
    private float nextPlayerSearchTime;
    private float distanceToPlayer;
    private bool visible;

    private Vector3 attackStartPosition;
    private Quaternion attackStartRotation;
    private Vector3 attackTargetPosition;
    private Quaternion attackTargetRotation;

    public MannequinState CurrentState => state;
    public bool IsVisible => visible;
    public bool IsSuspended => suspended;
    public bool EncounterActive => encounterActive;
    public float DistanceToPlayer => distanceToPlayer;
    public Vector3 NavDestination => movementController != null
        ? movementController.NavDestination
        : transform.position;
    public bool DamageApplied => attackController != null && attackController.DamageApplied;
    public MannequinEncounterManager Manager => manager;
    public Transform Player => player;
    public Camera PlayerCamera => playerCamera;
    public Transform CameraLookTarget => cameraLookTarget;
    public Transform AttackPosition => attackPosition;
    public Transform AttackAlignmentTarget => attackAlignmentTarget;
    public Transform AttackHitbox => attackHitbox;
    public Transform ChestPoint => chestPoint;

    /// <summary>Assigns the player explicitly (used by spawners).</summary>
    public void SetPlayer(Transform playerTransform)
    {
        if (playerTransform == null)
            return;
        player = playerTransform;
        playerCamera = playerTransform.GetComponentInChildren<Camera>(true);
        if (playerCamera == null)
            playerCamera = Camera.main;
        playerHealth = playerTransform.GetComponent<InfestedPlayerHealth>();
        if (playerHealth == null)
            playerHealth = FindFirstObjectByType<InfestedPlayerHealth>();
        if (movementController != null)
            movementController.SetPlayer(player);
        nextPlayerSearchTime = Time.time + playerSearchInterval;
    }

    private void Awake()
    {
        ResolveReferences();
        manager = MannequinEncounterManager.Instance;
        MannequinEncounterManager.Register(this);
        movementController.Initialize();
        animationController.Initialize();
    }

    private void Start()
    {
        TryFindPlayer();
        nextPlayerSearchTime = Time.time + playerSearchInterval;
    }

    private void OnEnable()
    {
        if (manager == null)
            manager = MannequinEncounterManager.Instance;
        MannequinEncounterManager.Register(this);
    }

    private void OnDisable()
    {
        MannequinEncounterManager.Unregister(this);
        if (encounterActive)
        {
            if (attackController != null)
                attackController.AbortEncounter();
            if (manager != null)
                manager.EndEncounter(this);
            encounterActive = false;
        }
    }

    private void OnDestroy()
    {
        MannequinEncounterManager.Unregister(this);
        if (encounterActive)
        {
            if (attackController != null)
                attackController.AbortEncounter();
            if (manager != null)
                manager.EndEncounter(this);
            AttackCameraController.ForceRestoreActive();
            encounterActive = false;
        }
    }

    private void Update()
    {
        if (suspended)
            return;

        if (player == null || playerCamera == null)
        {
            if (Time.time >= nextPlayerSearchTime)
            {
                nextPlayerSearchTime = Time.time + playerSearchInterval;
                TryFindPlayer();
            }
            if (player == null || playerCamera == null)
                return;
        }

        if (playerHealth == null)
        {
            playerHealth = player.GetComponent<InfestedPlayerHealth>();
            if (playerHealth == null)
                playerHealth = FindFirstObjectByType<InfestedPlayerHealth>();
        }

        if (playerHealth != null && playerHealth.IsDead)
        {
            if (state != MannequinState.Idle)
                EnterIdle();
            return;
        }

        if (encounterActive)
        {
            UpdateEncounter(Time.deltaTime);
            return;
        }

        visible = visibilityDetector.Evaluate(player, playerCamera);
        distanceToPlayer = HorizontalDistance(transform.position, player.position);

        if (visible)
        {
            if (state != MannequinState.Observed)
                EnterObserved();
            return;
        }

        if (state == MannequinState.Observed)
        {
            if (visibilityDetector.IsWithinGrace)
                return;
            LeaveObserved();
        }

        if (distanceToPlayer > maxPursuitDistance)
        {
            EnterIdle();
            return;
        }

        if (distanceToPlayer <= attackDistance && Time.time >= nextEncounterTime)
        {
            if (manager != null && manager.TryBeginEncounter(this))
            {
                BeginEncounter();
            }
            else
            {
                nextEncounterTime = Time.time + 1f;
            }
            return;
        }

        if (state != MannequinState.Approaching)
            EnterApproaching();

        movementController.MoveTowards(player, Time.deltaTime);
        animationController.SetLocomotion(movementController.IsMoving);
    }

    private void BeginEncounter()
    {
        encounterActive = true;
        state = MannequinState.AttackPreparation;
        stateTime = 0f;
        damageReported = false;
        movementController.BeginScriptedControl();
        animationController.SetPaused(false);
        animationController.SetLocomotion(false);

        if (attackController == null ||
            !attackController.BeginEncounter(player, playerHealth, playerCamera))
        {
            AbortEncounter();
            nextEncounterTime = Time.time + postEncounterCooldown;
            return;
        }

        ComputeAttackAnchor();
    }

    private void ComputeAttackAnchor()
    {
        Vector3 flatDirection = transform.position - player.position;
        flatDirection.y = 0f;
        if (flatDirection.sqrMagnitude < 0.0001f)
        {
            flatDirection = playerCamera != null ? -playerCamera.transform.forward : Vector3.forward;
            flatDirection.y = 0f;
        }
        flatDirection.Normalize();

        Vector3 anchor = player.position + flatDirection * attackStandDistance;
        if (Physics.Raycast(anchor + Vector3.up * 3f, Vector3.down, out RaycastHit groundHit,
                8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            anchor.y = groundHit.point.y;
        else
            anchor.y = player.position.y;

        attackTargetRotation = ComputeAlignmentRotation(anchor, flatDirection);
        Vector3 localAttackOffset = attackPosition != null ? attackPosition.localPosition : Vector3.zero;
        Vector3 rootTarget = anchor - attackTargetRotation * localAttackOffset;

        Vector3 delta = rootTarget - transform.position;
        delta.y = 0f;
        if (delta.magnitude > maxAttackGlideDistance && delta.sqrMagnitude > 0.0001f)
            rootTarget = transform.position + delta.normalized * maxAttackGlideDistance;

        if (Physics.Raycast(rootTarget + Vector3.up * 3f, Vector3.down, out RaycastHit rootGround,
                8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            rootTarget.y = rootGround.point.y;

        attackStartPosition = transform.position;
        attackStartRotation = transform.rotation;
        attackTargetPosition = rootTarget;
    }

    private Quaternion ComputeAlignmentRotation(Vector3 anchor, Vector3 flatDirection)
    {
        Vector3 playerHead = player.position + Vector3.up * playerHeadHeight;
        Vector3 localOffset = attackAlignmentTarget != null
            ? attackAlignmentTarget.localPosition
            : Vector3.zero;
        Quaternion facing = Quaternion.LookRotation(flatDirection, Vector3.up);
        Vector3 alignmentWorld = anchor + facing * new Vector3(localOffset.x, 0f, localOffset.z);
        Vector3 aim = playerHead - alignmentWorld;
        aim.y = 0f;

        Quaternion aimYaw = aim.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(aim.normalized, Vector3.up)
            : facing;
        float yawOffset = attackAlignmentTarget != null
            ? attackAlignmentTarget.localEulerAngles.y
            : 0f;

        return aimYaw * Quaternion.Inverse(Quaternion.Euler(0f, yawOffset, 0f));
    }

    private void UpdateEncounter(float deltaTime)
    {
        if (player == null || playerHealth == null || playerHealth.IsDead)
        {
            AbortEncounter();
            return;
        }

        switch (state)
        {
            case MannequinState.AttackPreparation:
                stateTime += deltaTime;
                float t = Mathf.Clamp01(stateTime / Mathf.Max(0.05f, attackPreparationDuration));
                float eased = alignmentEase != null
                    ? Mathf.Clamp01(alignmentEase.Evaluate(t))
                    : Mathf.SmoothStep(0f, 1f, t);
                transform.SetPositionAndRotation(
                    Vector3.Lerp(attackStartPosition, attackTargetPosition, eased),
                    Quaternion.Slerp(attackStartRotation, attackTargetRotation, eased));
                if (t >= 1f)
                {
                    state = MannequinState.Attack;
                    stateTime = 0f;
                    attackController.BeginAttack();
                }
                break;

            case MannequinState.Attack:
                stateTime += deltaTime;
                bool attackFinished = attackController.TickAttack(deltaTime);
                if (!damageReported && attackController.DamageApplied)
                {
                    damageReported = true;
                    if (showDebugOverlay)
                        Debug.Log($"Mannequin {name} applied {attackController.Damage:0} damage to {player.name}.");
                }
                if (attackFinished)
                {
                    state = MannequinState.AttackRecovery;
                    stateTime = 0f;
                    attackController.BeginRecovery();
                }
                break;

            case MannequinState.AttackRecovery:
                stateTime += deltaTime;
                if (attackController.TickRecovery(deltaTime))
                    FinishEncounter();
                break;

            default:
                AbortEncounter();
                break;
        }
    }

    private void FinishEncounter()
    {
        attackController.FinishEncounter();
        if (manager != null)
            manager.EndEncounter(this);
        encounterActive = false;
        state = MannequinState.Idle;
        stateTime = 0f;
        nextEncounterTime = Time.time + postEncounterCooldown;
        animationController.SetPaused(false);
        animationController.EndAttack();
        animationController.SetLocomotion(false);
        movementController.Resume();
        visibilityDetector.ResetVisibility();
    }

    public void AbortEncounter()
    {
        if (!encounterActive)
            return;

        if (attackController != null)
            attackController.AbortEncounter();
        if (manager != null)
            manager.EndEncounter(this);
        encounterActive = false;
        state = MannequinState.Idle;
        stateTime = 0f;
        nextEncounterTime = Time.time + postEncounterCooldown;
        animationController.SetPaused(false);
        animationController.EndAttack();
        movementController.Resume();
        visibilityDetector.ResetVisibility();
    }

    public void SuspendForEncounter()
    {
        if (suspended)
            return;

        suspended = true;
        if (encounterActive)
            AbortEncounter();
        movementController.FreezeInPlace();
        animationController.SetPaused(true);
        state = MannequinState.Idle;
        visible = false;
    }

    public void ResumeAfterEncounter()
    {
        if (!suspended)
            return;

        suspended = false;
        state = MannequinState.Idle;
        movementController.Resume();
        animationController.SetPaused(false);
        animationController.SetLocomotion(false);
        visibilityDetector.ResetVisibility();
    }

    /// <summary>Called by the manager when it has to force-release a lost owner.</summary>
    public void HandleEncounterLostByManager()
    {
        if (attackController != null)
            attackController.FinishEncounter();
        encounterActive = false;
        state = MannequinState.Idle;
        stateTime = 0f;
        nextEncounterTime = Time.time + postEncounterCooldown;
        animationController.SetPaused(false);
        animationController.EndAttack();
        movementController.Resume();
        visibilityDetector.ResetVisibility();
    }

    private void EnterObserved()
    {
        state = MannequinState.Observed;
        movementController.FreezeInPlace();
        animationController.SetPaused(true);
    }

    private void LeaveObserved()
    {
        animationController.SetPaused(false);
        movementController.Resume();
        state = MannequinState.Approaching;
    }

    private void EnterApproaching()
    {
        animationController.SetPaused(false);
        movementController.Resume();
        state = MannequinState.Approaching;
    }

    private void EnterIdle()
    {
        state = MannequinState.Idle;
        movementController.Stop();
        animationController.SetPaused(false);
        animationController.SetLocomotion(false);
    }

    private void TryFindPlayer()
    {
        CharacterBehaviour[] characters = FindObjectsByType<CharacterBehaviour>(FindObjectsSortMode.None);
        if (characters.Length > 0 && characters[0] != null)
        {
            player = characters[0].transform;
            playerCamera = characters[0].GetCameraWorld();
        }
        else
        {
            CharController_Motor motor = FindFirstObjectByType<CharController_Motor>();
            if (motor != null)
                player = motor.transform;
            else
            {
                GameObject tagged = GameObject.FindGameObjectWithTag("Player");
                if (tagged != null)
                    player = tagged.transform;
            }

            if (player != null)
                playerCamera = player.GetComponentInChildren<Camera>(true);
        }

        if (playerCamera == null)
            playerCamera = Camera.main;
        if (player == null)
            return;

        movementController.SetPlayer(player);
        playerHealth = player.GetComponent<InfestedPlayerHealth>();
        if (playerHealth == null)
            playerHealth = FindFirstObjectByType<InfestedPlayerHealth>();
        if (playerHealth == null)
        {
            playerHealth = player.gameObject.AddComponent<InfestedPlayerHealth>();
            Debug.Log($"Mannequin {name} added InfestedPlayerHealth to {player.name}.");
        }
    }

    private void ResolveReferences()
    {
        if (visibilityDetector == null)
            visibilityDetector = GetComponent<MannequinVisibilityDetector>();
        if (movementController == null)
            movementController = GetComponent<MannequinMovementController>();
        if (attackController == null)
            attackController = GetComponent<MannequinAttackController>();
        if (animationController == null)
            animationController = GetComponent<MannequinAnimationController>();

        if (cameraLookTarget == null)
            cameraLookTarget = FindOrCreateChild("CameraLookTarget", new Vector3(0f, 1.55f, 0.05f));
        if (attackPosition == null)
            attackPosition = FindOrCreateChild("AttackPosition", Vector3.zero);
        if (attackAlignmentTarget == null)
            attackAlignmentTarget = FindOrCreateChild("AttackAlignmentTarget", new Vector3(0f, 1.25f, 0.2f));
        if (attackHitbox == null)
            attackHitbox = FindOrCreateChild("AttackHitbox", new Vector3(0f, 1.3f, 0.4f));
        if (chestPoint == null)
            chestPoint = FindOrCreateChild("DetectionChest", new Vector3(0f, 1.2f, 0f));

        if (visibilityDetector != null)
        {
            Transform[] points = visibilityDetector.SamplePoints;
            if (points == null || points.Length == 0 || points[0] == null)
                visibilityDetector.Configure(transform, new[] { cameraLookTarget, chestPoint });
            else
                visibilityDetector.Configure(transform, points);
        }

        if (attackController != null)
            attackController.Configure(animationController, cameraLookTarget, attackHitbox);
    }

    private Transform FindOrCreateChild(string childName, Vector3 localPosition)
    {
        Transform existing = transform.Find(childName);
        if (existing != null)
            return existing;

        GameObject child = new GameObject(childName);
        child.transform.SetParent(transform, false);
        child.transform.localPosition = localPosition;
        child.transform.localRotation = Quaternion.identity;
        return child.transform;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void OnValidate()
    {
        attackDistance = Mathf.Max(0.5f, attackDistance);
        attackStandDistance = Mathf.Clamp(attackStandDistance, 0.3f, attackDistance);
        attackPreparationDuration = Mathf.Max(0.05f, attackPreparationDuration);
        maxAttackGlideDistance = Mathf.Max(0f, maxAttackGlideDistance);
        maxPursuitDistance = Mathf.Max(attackDistance + 1f, maxPursuitDistance);
        playerSearchInterval = Mathf.Max(0.1f, playerSearchInterval);
        playerHeadHeight = Mathf.Max(0.1f, playerHeadHeight);
        if (alignmentEase == null || alignmentEase.length == 0)
            alignmentEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    }

    private void OnGUI()
    {
        if (!showDebugOverlay)
            return;

        float width = 390f;
        float height = 168f;
        Rect rect = new Rect(12f + debugOverlayOffset.x, 12f + debugOverlayOffset.y, width, height);
        GUI.Box(rect, $"MANNEQUIN  {name}");
        string owner = manager != null && manager.ActiveOwner != null
            ? manager.ActiveOwner.name
            : "none";
        string text =
            $"State: {state}\n" +
            $"Visible: {visible}  (last check {visibilityDetector.LastCheckVisible}, " +
            $"angle {visibilityDetector.LastAngle:0.0}°, dist {visibilityDetector.LastDistance:0.0})\n" +
            $"Distance: {distanceToPlayer:0.00} m\n" +
            $"Nav dest: {NavDestination:F1}\n" +
            $"Encounter: {encounterActive}  (global owner: {owner})\n" +
            $"Suspended: {suspended}\n" +
            $"Damage applied: {DamageApplied}";
        GUI.Label(new Rect(rect.x + 10f, rect.y + 24f, rect.width - 20f, rect.height - 30f), text);
    }

    private void OnDrawGizmos()
    {
        if (!drawRuntimeGizmos || !Application.isPlaying || !enabled)
            return;

        if (cameraLookTarget != null)
        {
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(cameraLookTarget.position, 0.1f);
        }

        if (attackHitbox != null)
        {
            Gizmos.color = new Color(1f, 0.2f, 0.15f, 0.9f);
            Gizmos.DrawWireSphere(attackHitbox.position, 0.12f);
        }

        if (visibilityDetector != null && playerCamera != null)
        {
            Gizmos.color = visible ? Color.green : new Color(1f, 0.3f, 0.2f, 0.6f);
            Transform[] points = visibilityDetector.SamplePoints;
            if (points != null)
            {
                for (int i = 0; i < points.Length; i++)
                    if (points[i] != null)
                        Gizmos.DrawLine(playerCamera.transform.position, points[i].position);
            }
        }

        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.9f);
        Gizmos.DrawWireSphere(NavDestination, 0.25f);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.2f, 0.15f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, attackDistance);

        Gizmos.color = new Color(0.8f, 0.2f, 1f, 0.45f);
        Gizmos.DrawWireSphere(transform.position, maxPursuitDistance);

        if (attackPosition != null)
        {
            Gizmos.color = new Color(0.2f, 1f, 0.5f, 0.9f);
            Gizmos.DrawWireCube(attackPosition.position, Vector3.one * 0.25f);
        }

        if (attackAlignmentTarget != null)
        {
            Gizmos.color = new Color(0.2f, 1f, 1f, 0.9f);
            Gizmos.DrawWireSphere(attackAlignmentTarget.position, 0.14f);
            Gizmos.DrawRay(attackAlignmentTarget.position, attackAlignmentTarget.forward * 0.8f);
        }

        if (attackHitbox != null)
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Gizmos.DrawWireSphere(attackHitbox.position, 0.12f);
        }

        if (cameraLookTarget != null)
        {
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(cameraLookTarget.position, 0.12f);
        }

        if (player != null)
        {
            Vector3 head = player.position + Vector3.up * playerHeadHeight;
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(head, 0.15f);
            if (attackAlignmentTarget != null)
                Gizmos.DrawLine(attackAlignmentTarget.position, head);
        }

        Camera camera = playerCamera != null ? playerCamera : Camera.main;
        if (camera != null && visibilityDetector != null)
            DrawFieldOfView(camera.transform,
                visibilityDetector.HorizontalFieldOfView, visibilityDetector.MaxDistance);
    }

    private static void DrawFieldOfView(Transform cameraTransform, float horizontalFov, float distance)
    {
        Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.7f);
        float half = horizontalFov * 0.5f;
        Vector3 position = cameraTransform.position;
        Vector3 forward = cameraTransform.forward;
        Vector3 left = Quaternion.Euler(0f, -half, 0f) * forward;
        Vector3 right = Quaternion.Euler(0f, half, 0f) * forward;
        Gizmos.DrawLine(position, position + left * distance);
        Gizmos.DrawLine(position, position + right * distance);

        const int segments = 16;
        Vector3 previous = position + Quaternion.Euler(0f, -half, 0f) * forward * distance;
        for (int i = 1; i <= segments; i++)
        {
            float angle = Mathf.Lerp(-half, half, i / (float)segments);
            Vector3 next = position + Quaternion.Euler(0f, angle, 0f) * forward * distance;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
