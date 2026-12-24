using System;
using UnityEngine;

/// <summary>
/// Owns the level's linear progression. It listens to the checkpoint system, advances
/// only forward, and configures the enemy spawn manager and objective marker for the
/// active section:
/// Start -> Point1 (zombies), Point1 -> Point2 (mannequins), Point2 -> Point3 (mixed).
/// </summary>
[DefaultExecutionOrder(-150)]
[DisallowMultipleComponent]
public sealed class LevelProgressionManager : MonoBehaviour
{
    public enum LevelState
    {
        StartToPoint1,
        Point1ToPoint2,
        Point2ToPoint3,
        LevelCompleted
    }

    public static LevelProgressionManager Instance { get; private set; }

    [Header("References")]
    [SerializeField] private CheckpointManager checkpointManager;
    [SerializeField] private EnemySpawnManager enemySpawnManager;
    [SerializeField] private ObjectiveMarkerController objectiveMarkerController;

    [Header("Section Spawning")]
    [SerializeField] private bool configureSpawnerOnStart = true;

    private LevelState currentState = LevelState.StartToPoint1;

    public LevelState CurrentState => currentState;
    public CheckpointManager CheckpointManager => checkpointManager;
    public EnemySpawnManager EnemySpawnManager => enemySpawnManager;
    public event Action<LevelState> StateChanged;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Start()
    {
        if (checkpointManager == null)
            checkpointManager = FindFirstObjectByType<CheckpointManager>();
        if (enemySpawnManager == null)
            enemySpawnManager = FindFirstObjectByType<EnemySpawnManager>();
        if (objectiveMarkerController == null)
            objectiveMarkerController = FindFirstObjectByType<ObjectiveMarkerController>();

        if (checkpointManager != null)
            checkpointManager.CheckpointActivated += HandleCheckpointActivated;

        LevelState startingState = ResolveStateFromCheckpoints();
        currentState = startingState;
        if (configureSpawnerOnStart)
            ApplyState(startingState);
        StateChanged?.Invoke(startingState);
    }

    private void OnDisable()
    {
        if (checkpointManager != null)
            checkpointManager.CheckpointActivated -= HandleCheckpointActivated;
    }

    private LevelState ResolveStateFromCheckpoints()
    {
        int activated = checkpointManager != null ? checkpointManager.ActivatedCount : 0;
        switch (activated)
        {
            case 0: return LevelState.StartToPoint1;
            case 1: return LevelState.Point1ToPoint2;
            case 2: return LevelState.Point2ToPoint3;
            default: return LevelState.LevelCompleted;
        }
    }

    private void HandleCheckpointActivated(CheckpointTrigger checkpoint, int index)
    {
        LevelState nextState = index switch
        {
            0 => LevelState.Point1ToPoint2,
            1 => LevelState.Point2ToPoint3,
            _ => LevelState.LevelCompleted
        };
        AdvanceTo(nextState);
    }

    /// <summary>
    /// Moves the level forward. Backward requests are ignored by design.
    /// </summary>
    public bool AdvanceTo(LevelState nextState)
    {
        if ((int)nextState <= (int)currentState)
            return false;

        currentState = nextState;
        ApplyState(nextState);
        Debug.Log($"Level progression state: {nextState}.");
        StateChanged?.Invoke(nextState);
        return true;
    }

    private void ApplyState(LevelState state)
    {
        if (enemySpawnManager != null)
        {
            switch (state)
            {
                case LevelState.StartToPoint1:
                    enemySpawnManager.SetSpawnMode(EnemySpawnManager.SpawnMode.Zombies);
                    break;
                case LevelState.Point1ToPoint2:
                    enemySpawnManager.SetSpawnMode(EnemySpawnManager.SpawnMode.Mannequins);
                    break;
                case LevelState.Point2ToPoint3:
                    enemySpawnManager.SetSpawnMode(EnemySpawnManager.SpawnMode.Mixed);
                    break;
                default:
                    enemySpawnManager.SetSpawnMode(EnemySpawnManager.SpawnMode.None);
                    break;
            }
        }

        if (objectiveMarkerController == null)
            return;

        switch (state)
        {
            case LevelState.StartToPoint1:
                ShowCheckpointMarker(0);
                break;
            case LevelState.Point1ToPoint2:
                ShowCheckpointMarker(1);
                break;
            case LevelState.Point2ToPoint3:
                ShowCheckpointMarker(2);
                break;
            default:
                objectiveMarkerController.ClearObjective();
                break;
        }
    }

    private void ShowCheckpointMarker(int index)
    {
        if (checkpointManager == null || index < 0 || index >= checkpointManager.Checkpoints.Count)
        {
            objectiveMarkerController.ClearObjective();
            return;
        }

        CheckpointTrigger checkpoint = checkpointManager.Checkpoints[index];
        if (checkpoint == null || checkpoint.IsActivated)
        {
            objectiveMarkerController.ClearObjective();
            return;
        }

        objectiveMarkerController.SetObjective(checkpoint.ObjectiveMarker, checkpoint.DisplayName);
    }
}
