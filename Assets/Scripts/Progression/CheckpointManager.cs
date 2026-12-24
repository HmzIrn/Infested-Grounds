using System;
using System.Collections;
using System.Collections.Generic;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Central checkpoint authority. It owns the ordered checkpoint list, activates only the
/// next expected checkpoint, stores the latest respawn pose and puts the player back at
/// that pose through the existing <see cref="InfestedPlayerHealth"/> death system.
/// Adding checkpoints is done by adding entries to the ordered list in the Inspector.
/// </summary>
[DefaultExecutionOrder(-250)]
[DisallowMultipleComponent]
public sealed class CheckpointManager : MonoBehaviour
{
    public static CheckpointManager Instance { get; private set; }

    [Header("Checkpoints (ordered)")]
    [SerializeField] private List<CheckpointTrigger> checkpoints = new List<CheckpointTrigger>();

    [Header("Initial Spawn")]
    [SerializeField] private Transform initialSpawnPoint;

    [Header("Respawn")]
    [Tooltip("Seconds between the existing player death and the checkpoint respawn. " +
             "Should cover the existing death fall/fade presentation.")]
    [SerializeField, Min(0f)] private float respawnDelay = 4.2f;
    [SerializeField, Min(0f)] private float invulnerabilityAfterRespawn = 3f;
    [SerializeField, Min(0f)] private float spawnGraceAfterRespawn = 5f;

    [Header("References")]
    [SerializeField] private EnemySpawnManager enemySpawnManager;
    [SerializeField] private LevelProgressionManager progressionManager;

    private readonly List<CheckpointTrigger> ordered = new List<CheckpointTrigger>();
    private Transform player;
    private InfestedPlayerHealth playerHealth;
    private int nextCheckpointIndex;
    private Vector3 initialPosition;
    private Quaternion initialRotation;
    private Vector3 respawnPosition;
    private Quaternion respawnRotation;
    private bool respawnPositionValid;
    private bool respawning;
    private bool inspecting;
    private CheckpointTrigger nearbyCheckpoint;
    private float nextProximityCheck;
    private Coroutine deathWatchRoutine;

    private const float InspectionLookLeftDuration = 0.55f;
    private const float InspectionLookRightDuration = 0.7f;
    private const float InspectionLookForwardDuration = 0.4f;

    public IReadOnlyList<CheckpointTrigger> Checkpoints => ordered;
    public int ActivatedCount => nextCheckpointIndex;
    public int NextCheckpointIndex => nextCheckpointIndex;
    public CheckpointTrigger NextCheckpoint =>
        nextCheckpointIndex >= 0 && nextCheckpointIndex < ordered.Count ? ordered[nextCheckpointIndex] : null;
    public CheckpointTrigger LatestCheckpoint =>
        nextCheckpointIndex > 0 ? ordered[nextCheckpointIndex - 1] : null;
    public bool IsRespawning => respawning;
    public Transform Player => player;
    public InfestedPlayerHealth PlayerHealth => playerHealth;

    /// <summary>Raised once per checkpoint, with the checkpoint and its ordered index.</summary>
    public event Action<CheckpointTrigger, int> CheckpointActivated;
    public event Action<CheckpointTrigger> PlayerRespawned;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        BuildOrderedList();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void BuildOrderedList()
    {
        ordered.Clear();
        for (int i = 0; i < checkpoints.Count; i++)
            if (checkpoints[i] != null)
                ordered.Add(checkpoints[i]);

        // Stable sort by configured progression index so the Inspector order does not
        // matter and indices stay authoritative.
        for (int i = 1; i < ordered.Count; i++)
        {
            CheckpointTrigger current = ordered[i];
            int j = i - 1;
            while (j >= 0 && ordered[j].ProgressionIndex > current.ProgressionIndex)
            {
                ordered[j + 1] = ordered[j];
                j--;
            }
            ordered[j + 1] = current;
        }
    }

    private IEnumerator Start()
    {
        if (enemySpawnManager == null)
            enemySpawnManager = FindFirstObjectByType<EnemySpawnManager>();
        if (progressionManager == null)
            progressionManager = FindFirstObjectByType<LevelProgressionManager>();
        if (ordered.Count == 0)
            BuildOrderedList();

        player = FindPlayer();
        if (player != null)
        {
            initialPosition = player.position;
            initialRotation = player.rotation;
        }
        else if (initialSpawnPoint != null)
        {
            initialPosition = initialSpawnPoint.position;
            initialRotation = initialSpawnPoint.rotation;
        }

        respawnPosition = initialPosition;
        respawnRotation = initialRotation;
        respawnPositionValid = player != null || initialSpawnPoint != null;

        for (int attempt = 0; attempt < 80 && playerHealth == null; attempt++)
        {
            if (player == null)
                player = FindPlayer();
            if (player != null)
            {
                playerHealth = player.GetComponent<InfestedPlayerHealth>();
                if (playerHealth == null)
                    playerHealth = FindFirstObjectByType<InfestedPlayerHealth>();
            }
            if (playerHealth == null)
                yield return new WaitForSeconds(0.25f);
        }

        if (playerHealth != null)
        {
            playerHealth.Died += HandlePlayerDied;
            deathWatchRoutine = StartCoroutine(WatchForDeath());
        }
        else
        {
            Debug.LogWarning("CheckpointManager could not find InfestedPlayerHealth; respawning is disabled.");
        }
    }

    private IEnumerator WatchForDeath()
    {
        // The Died event is the primary path. This poll is a safety net for a health
        // component that was replaced or a death that happened before subscription.
        while (true)
        {
            if (playerHealth == null && player != null)
                playerHealth = player.GetComponent<InfestedPlayerHealth>();
            if (playerHealth != null && playerHealth.IsDead && !respawning)
                BeginRespawn();
            yield return new WaitForSeconds(0.2f);
        }
    }

    private void OnDisable()
    {
        if (playerHealth != null)
            playerHealth.Died -= HandlePlayerDied;
        if (deathWatchRoutine != null)
        {
            StopCoroutine(deathWatchRoutine);
            deathWatchRoutine = null;
        }
    }

    private void Update()
    {
        // Fallback for fast movement or a trigger that was entered while disabled:
        // only the next checkpoint is ever checked, so this stays cheap.
        if (player == null || respawning || playerHealth == null || playerHealth.IsDead)
            return;
        if (Time.time < nextProximityCheck)
            return;
        nextProximityCheck = Time.time + 0.15f;

        CheckpointTrigger next = NextCheckpoint;
        if (next == null || next.IsActivated)
            return;

        if (next.IsPlayerNearRegistrationTarget(player))
            nearbyCheckpoint = next;
        else if (nearbyCheckpoint == next)
            nearbyCheckpoint = null;

        // Xbox controller B button also activates the nearby checkpoint.
        if (nearbyCheckpoint != null && !nearbyCheckpoint.IsActivated &&
            Gamepad.current != null && Gamepad.current.bButton.wasPressedThisFrame)
        {
            TryInspectNearby();
        }
    }

    /// <summary>Called by a checkpoint trigger (or the proximity fallback).</summary>
    public void NotifyPlayerEntered(CheckpointTrigger checkpoint)
    {
        if (checkpoint == null || checkpoint.IsActivated)
            return;
        if (ordered.Count == 0)
            BuildOrderedList();

        int index = ordered.IndexOf(checkpoint);
        if (index < 0 || index != nextCheckpointIndex)
            return;

        if (player != null && checkpoint.IsPlayerNearRegistrationTarget(player))
            nearbyCheckpoint = checkpoint;
    }

    /// <summary>Consumes the player's inspect action when they are at the next checkpoint.</summary>
    public bool TryInspectNearby()
    {
        if (inspecting)
            return true;

        CheckpointTrigger next = NextCheckpoint;
        if (nearbyCheckpoint == null && player != null && next != null &&
            next.IsPlayerNearRegistrationTarget(player))
            nearbyCheckpoint = next;

        if (nearbyCheckpoint == null || nearbyCheckpoint.IsActivated ||
            !nearbyCheckpoint.IsPlayerNearRegistrationTarget(player))
            return false;

        BeginInspection(nearbyCheckpoint);
        return true;
    }

    /// <summary>
    /// Used by progression initialization when the level starts from a saved state
    /// (or by tests) without re-running the trigger feedback.
    /// </summary>
    public void RestoreActivatedCount(int count)
    {
        nextCheckpointIndex = Mathf.Clamp(count, 0, ordered.Count);
        for (int i = 0; i < nextCheckpointIndex; i++)
        {
            if (ordered[i] == null)
                continue;
            ordered[i].Activate();
            respawnPosition = ordered[i].RespawnPosition;
            respawnRotation = ordered[i].RespawnRotation;
            respawnPositionValid = true;
        }
    }

    private void BeginInspection(CheckpointTrigger checkpoint)
    {
        if (inspecting || checkpoint == null || checkpoint.IsActivated)
            return;
        StartCoroutine(InspectCheckpointRoutine(checkpoint));
    }

    private IEnumerator InspectCheckpointRoutine(CheckpointTrigger checkpoint)
    {
        inspecting = true;
        nearbyCheckpoint = null;

        enemySpawnManager?.SuspendSpawning(true);
        enemySpawnManager?.ClearEnemies();

        AttackCameraController cameraController = player != null
            ? player.GetComponent<AttackCameraController>()
            : null;
        if (cameraController == null)
            cameraController = FindFirstObjectByType<AttackCameraController>();

        GameObject lookTargetObject = new GameObject("Checkpoint Inspection Look Target");
        Transform lookTarget = lookTargetObject.transform;
        AnimationCurve ease = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        bool cameraLocked = cameraController != null && player != null &&
            cameraController.BeginLock(this, lookTarget, 0.2f, ease,
                0.035f, 22f, 2.25f);

        if (cameraLocked)
        {
            SetInspectionLook(lookTarget, new Vector3(-2.2f, 1.4f, 2.5f));
            yield return new WaitForSeconds(InspectionLookLeftDuration);

            SetInspectionLook(lookTarget, new Vector3(2.2f, 1.4f, 2.5f));
            yield return new WaitForSeconds(InspectionLookRightDuration);

            SetInspectionLook(lookTarget, new Vector3(0f, 1.4f, 3f));
            yield return new WaitForSeconds(InspectionLookForwardDuration);
            cameraController.EndLock(this, 0.25f, ease);
            yield return new WaitForSeconds(0.3f);
        }

        Destroy(lookTargetObject);
        ActivateCheckpoint(checkpoint);
        enemySpawnManager?.ResumeSpawning(2f);
        inspecting = false;
    }

    private void SetInspectionLook(Transform lookTarget, Vector3 localOffset)
    {
        if (lookTarget == null || player == null)
            return;
        lookTarget.position = player.position + Vector3.up * 0.25f + player.rotation * localOffset;
    }

    private void ActivateCheckpoint(CheckpointTrigger checkpoint)
    {
        if (checkpoint == null || checkpoint.IsActivated)
            return;

        int index = ordered.IndexOf(checkpoint);
        if (index < 0 || index != nextCheckpointIndex || !checkpoint.Activate())
            return;

        nextCheckpointIndex = index + 1;
        respawnPosition = checkpoint.RespawnPosition;
        respawnRotation = checkpoint.RespawnRotation;
        respawnPositionValid = true;
        Debug.Log($"Checkpoint {checkpoint.DisplayName} activated ({nextCheckpointIndex}/{ordered.Count}).");
        CheckpointActivated?.Invoke(checkpoint, index);
    }

    private void HandlePlayerDied(InfestedPlayerHealth health)
    {
        BeginRespawn();
    }

    private void BeginRespawn()
    {
        if (respawning)
            return;
        respawning = true;
        enemySpawnManager?.SuspendSpawning(true);
        StartCoroutine(RespawnRoutine());
    }

    private IEnumerator RespawnRoutine()
    {
        yield return new WaitForSeconds(respawnDelay);

        if (player == null)
            player = FindPlayer();
        if (player == null)
        {
            Debug.LogWarning("CheckpointManager cannot respawn because the player is missing.");
            respawning = false;
            yield break;
        }

        if (playerHealth == null)
            playerHealth = player.GetComponent<InfestedPlayerHealth>();
        if (playerHealth == null)
        {
            Debug.LogWarning("CheckpointManager cannot respawn because InfestedPlayerHealth is missing.");
            respawning = false;
            yield break;
        }

        // Never leave the camera or input locked by an interrupted encounter.
        AttackCameraController.ForceRestoreActive();

        Vector3 position = respawnPositionValid ? respawnPosition : initialPosition;
        Quaternion rotation = respawnPositionValid ? respawnRotation : initialRotation;

        playerHealth.Respawn(position, rotation);
        playerHealth.GrantInvulnerability(invulnerabilityAfterRespawn);

        enemySpawnManager?.ClearEnemies();
        enemySpawnManager?.ResumeSpawning(spawnGraceAfterRespawn);

        respawning = false;
        CheckpointTrigger checkpoint = LatestCheckpoint;
        Debug.Log($"Player respawned at {(checkpoint != null ? checkpoint.DisplayName : "the level start")}.");
        PlayerRespawned?.Invoke(checkpoint);
    }

    public void SetCheckpoints(IEnumerable<CheckpointTrigger> checkpointTriggers)
    {
        checkpoints.Clear();
        checkpoints.AddRange(checkpointTriggers);
        BuildOrderedList();
    }

    private static Transform FindPlayer()
    {
        CharacterBehaviour[] characters = FindObjectsByType<CharacterBehaviour>(FindObjectsSortMode.None);
        if (characters.Length > 0 && characters[0] != null)
            return characters[0].transform;

        CharController_Motor motor = FindFirstObjectByType<CharController_Motor>();
        if (motor != null)
            return motor.transform;

        GameObject tagged = GameObject.FindGameObjectWithTag("Player");
        return tagged != null ? tagged.transform : null;
    }
}
