using System;
using UnityEngine;

/// <summary>
/// A single progression checkpoint. The trigger collider (or the manager's proximity
/// check) reports the player entering the area. The checkpoint stores its own respawn
/// pose, objective-marker transform and activation feedback so the system can be
/// extended by adding more of these components to the scene.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SphereCollider))]
public sealed class CheckpointTrigger : MonoBehaviour
{
    [Header("Identity")]
    [SerializeField, Min(0)] private int progressionIndex;
    [SerializeField] private string displayName = "CHECKPOINT";

    [Header("Area")]
    [SerializeField, Min(0.5f)] private float activationRadius = 4f;
    [SerializeField] private SphereCollider triggerCollider;

    [Header("Anchors")]
    [SerializeField] private Transform respawnPoint;
    [SerializeField] private Transform objectiveMarker;
    [SerializeField] private Transform registrationTarget;
    [SerializeField, Min(0.5f)] private float registrationDistance = 2f;

    [Header("Activation Feedback")]
    [SerializeField] private GameObject visualToEnable;
    [SerializeField] private Light activationLight;
    [SerializeField] private Color activatedLightColor = new Color(1f, 0.9f, 0.2f, 1f);
    [SerializeField, Min(0f)] private float activatedLightIntensity = 2.5f;
    [SerializeField] private ParticleSystem activationParticles;

    [Header("Chest Visual")]
    [SerializeField] private GameObject chestPrefab;
    [SerializeField] private RuntimeAnimatorController chestController;
    [SerializeField] private AnimationClip chestOpeningClip;
    [SerializeField, Min(0f)] private float chestFloatHeight = 0.6f;

    private bool activated;
    private GameObject chestInstance;
    private Animator chestAnimator;

    public int ProgressionIndex => progressionIndex;
    public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    public float ActivationRadius => activationRadius;
    public bool IsActivated => activated;
    public Transform RespawnPoint => respawnPoint != null ? respawnPoint : transform;
    public Transform ObjectiveMarker => objectiveMarker != null ? objectiveMarker : transform;
    public Transform RegistrationTarget => registrationTarget != null ? registrationTarget : transform;
    public float RegistrationDistance => registrationDistance;

    public Vector3 RespawnPosition => RespawnPoint.position;
    public Quaternion RespawnRotation => RespawnPoint.rotation;

    public event Action<CheckpointTrigger> Activated;

    private void Awake()
    {
        if (triggerCollider == null)
            triggerCollider = GetComponent<SphereCollider>();
        if (registrationTarget == null)
            registrationTarget = FindRegistrationTarget();
        ConfigureCollider();

        if (chestPrefab != null)
        {
            Vector3 chestPos = transform.position + Vector3.up * chestFloatHeight;
            chestInstance = Instantiate(chestPrefab, chestPos, Quaternion.identity);
            chestInstance.name = "CheckpointChest";
            chestAnimator = chestInstance.GetComponentInChildren<Animator>();
            if (chestAnimator != null && chestController != null)
                chestAnimator.runtimeAnimatorController = chestController;
            if (registrationTarget != null)
                registrationTarget.gameObject.SetActive(false);
        }
    }

    private void OnValidate()
    {
        activationRadius = Mathf.Max(0.5f, activationRadius);
        registrationDistance = Mathf.Max(0.5f, registrationDistance);
        if (triggerCollider == null)
            triggerCollider = GetComponent<SphereCollider>();
        ConfigureCollider();
    }

    private void ConfigureCollider()
    {
        if (triggerCollider == null)
            return;
        triggerCollider.isTrigger = true;
        triggerCollider.radius = activationRadius;
        triggerCollider.center = new Vector3(0f, activationRadius * 0.35f, 0f);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (activated || other == null)
            return;
        if (!IsPlayerCollider(other))
            return;
        CheckpointManager.Instance?.NotifyPlayerEntered(this);
    }

    public bool IsPlayerNearRegistrationTarget(Transform player)
    {
        if (player == null)
            return false;

        Collider targetCollider = RegistrationTarget.GetComponentInChildren<Collider>(true);
        Vector3 closestPoint = targetCollider != null
            ? targetCollider.ClosestPoint(player.position)
            : RegistrationTarget.position;
        return (player.position - closestPoint).sqrMagnitude <= registrationDistance * registrationDistance;
    }

    private Transform FindRegistrationTarget()
    {
        BoxCollider[] childBoxes = GetComponentsInChildren<BoxCollider>(true);
        for (int i = 0; i < childBoxes.Length; i++)
            if (childBoxes[i] != null && childBoxes[i].transform != transform)
                return childBoxes[i].transform;
        return transform;
    }

    private static bool IsPlayerCollider(Collider other)
    {
        if (other.CompareTag("Player"))
            return true;
        return other.GetComponentInParent<InfimaGames.LowPolyShooterPack.CharacterBehaviour>() != null;
    }

    /// <summary>
    /// Marks this checkpoint as completed. Returns false when it was already active so
    /// the manager can safely ignore duplicate trigger/proximity reports.
    /// </summary>
    public bool Activate()
    {
        if (activated)
            return false;

        activated = true;
        if (triggerCollider != null)
            triggerCollider.enabled = false;

        if (visualToEnable != null)
            visualToEnable.SetActive(true);

        if (activationLight != null)
        {
            activationLight.color = activatedLightColor;
            activationLight.intensity = activatedLightIntensity;
        }

        if (activationParticles != null)
            activationParticles.Play();

        if (chestAnimator != null && chestOpeningClip != null)
            chestAnimator.CrossFade(chestOpeningClip.name, 0.2f);

        if (registrationTarget != null)
            registrationTarget.gameObject.SetActive(false);

        Activated?.Invoke(this);
        return true;
    }

    /// <summary>Used by tests/editor tooling to restore the checkpoint to its initial state.</summary>
    public void ResetActivation()
    {
        activated = false;
        if (triggerCollider != null)
            triggerCollider.enabled = true;
        if (registrationTarget != null)
            registrationTarget.gameObject.SetActive(true);
        if (activationLight != null)
            activationLight.intensity = Mathf.Min(activationLight.intensity, 1f);
        if (activationParticles != null)
            activationParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = activated
            ? new Color(0.2f, 1f, 0.45f, 0.55f)
            : new Color(1f, 0.8f, 0.2f, 0.55f);
        Gizmos.DrawWireSphere(transform.position + Vector3.up * (activationRadius * 0.35f),
            activationRadius);

        if (respawnPoint != null)
        {
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
            Gizmos.DrawWireSphere(respawnPoint.position, 0.2f);
            Gizmos.DrawRay(respawnPoint.position, respawnPoint.forward * 1.2f);
        }

        if (objectiveMarker != null)
        {
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(objectiveMarker.position, 0.18f);
        }
    }
}
