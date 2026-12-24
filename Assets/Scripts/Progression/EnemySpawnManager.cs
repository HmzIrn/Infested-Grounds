using System.Collections;
using System.Collections.Generic;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Reusable enemy spawn manager for the level progression. It extends the original
/// zombie encounter bootstrap (same prefab/terrain fields and placement rules) and adds a
/// mannequin section with a hard simultaneous limit, spacing checks and safe despawn.
/// Only one instance exists; <see cref="LevelProgressionManager"/> selects the mode.
/// </summary>
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public sealed class EnemySpawnManager : MonoBehaviour
{
    public enum SpawnMode
    {
        None,
        Zombies,
        Mannequins,
        Mixed
    }

    private const float MaynardSpawnChance = 0.5f;
    private const float MaynardHealth = 250f;
    private const int TargetPopulation = 10;
    private const float SpawnRadius = 30f;
    private const float MinimumSpawnDistanceFromPlayer = 6f;
    private const float DespawnDistanceFromPlayer = 50f;
    private const float MannequinDespawnDistanceFromPlayer = 40f;
    private const float SimulationRange = 50f;
    private const float ReconcileInterval = 0.25f;
    private const float MinimumZombieSpacing = 6f;
    private const float MinimumSpawnTickDelay = 5f;
    private const float MaximumSpawnTickDelay = 10f;

    [Header("Zombie Prefabs")]
    [SerializeField] private GameObject walkerPrefab;
    [SerializeField] private GameObject maynardPrefab;

    [Header("Spawn Surface")]
    [SerializeField] private Terrain spawnTerrain;

    [Header("Mode")]
    [SerializeField] private SpawnMode initialMode = SpawnMode.Zombies;

    [Header("Mannequin Spawning")]
    [SerializeField] private GameObject mannequinPrefab;
    [SerializeField, Min(1)] private int mannequinMaxActive = 5;
    [SerializeField, Min(0.5f)] private float mannequinSpawnInterval = 12f;
    [SerializeField, Min(0f)] private float mannequinFirstSpawnDelay = 1.5f;
    [SerializeField, Min(2f)] private float mannequinMinimumSpawnDistance = 10f;
    [SerializeField, Min(2f)] private float mannequinMaximumSpawnDistance = 18f;
    [SerializeField, Min(0f)] private float mannequinSpacing = 4f;
    [SerializeField, Min(0f)] private float minimumMannequinSpawnSeparation = 2f;

    private static Terrain configuredSpawnTerrain;

    private Transform player;
    private SpawnMode mode = SpawnMode.None;
    private bool spawningSuspended;
    private float nextZombieSpawnTime;
    private float nextMannequinSpawnTime;
    private float nextFailureLogTime;
    private Vector3 lastMannequinSpawnPosition;
    private bool hasLastMannequinSpawnPosition;
    private readonly List<MannequinAIController> mannequins = new List<MannequinAIController>();
    private readonly WaitForSeconds reconcileWait = new WaitForSeconds(ReconcileInterval);

    public SpawnMode CurrentMode => mode;
    public bool IsSpawningSuspended => spawningSuspended;
    public int MannequinMaxActive => mannequinMaxActive;
    public int ActiveMannequinCount => mannequins.Count;
    public IReadOnlyList<MannequinAIController> ActiveMannequins => mannequins;

    private IEnumerator Start()
    {
        if (walkerPrefab == null)
            Debug.LogWarning("EnemySpawnManager has no walker prefab; the zombie section will not spawn.");
        if (maynardPrefab == null)
            Debug.LogWarning("EnemySpawnManager has no Maynard prefab; only Walker zombies will spawn.");
        if (mannequinPrefab == null)
            Debug.LogWarning("EnemySpawnManager has no mannequin prefab; the mannequin section will not spawn.");

        for (int attempt = 0; attempt < 40 && player == null; attempt++)
        {
            player = FindPlayer();
            if (player == null)
                yield return new WaitForSeconds(0.25f);
        }

        if (player == null)
        {
            Debug.LogWarning("Enemy spawning did not start because no player character was found.");
            yield break;
        }

        InfestedPlayerHealth playerHealth = player.GetComponent<InfestedPlayerHealth>();
        if (playerHealth == null)
            playerHealth = player.gameObject.AddComponent<InfestedPlayerHealth>();

        configuredSpawnTerrain = spawnTerrain;
        if (FindEnvironmentTerrain() == null)
            Debug.LogWarning("EnemySpawnManager has no environment terrain; ground raycasts will be used.");

        // Standalone use (no progression manager) keeps the original zombie behaviour.
        if (LevelProgressionManager.Instance == null)
            SetSpawnMode(initialMode);

        while (player != null)
        {
            Tick();
            yield return reconcileWait;
        }

        DespawnAllEnemies();
    }

    /// <summary>Selects the active section. Switching sections removes the previous type.</summary>
    public void SetSpawnMode(SpawnMode newMode)
    {
        if (mode == newMode)
        {
            ApplySpawnTiming(newMode);
            return;
        }

        if (mode == SpawnMode.Zombies)
            DespawnAllZombies();
        else if (mode == SpawnMode.Mannequins)
            DespawnAllMannequins();
        else if (mode == SpawnMode.Mixed)
            ClearEnemies();

        mode = newMode;
        ApplySpawnTiming(newMode);
        Debug.Log($"Enemy spawn mode: {newMode}.");
    }

    private void ApplySpawnTiming(SpawnMode newMode)
    {
        nextZombieSpawnTime = Time.time + 2f;
        if (newMode == SpawnMode.Mannequins)
            nextMannequinSpawnTime = Time.time + mannequinFirstSpawnDelay;
    }

    /// <summary>Stops all spawning (used during the existing player death flow).</summary>
    public void SuspendSpawning(bool abortEncounters)
    {
        spawningSuspended = true;
        if (!abortEncounters)
            return;

        for (int i = 0; i < mannequins.Count; i++)
            if (mannequins[i] != null)
                mannequins[i].AbortEncounter();
        AttackCameraController.ForceRestoreActive();
    }

    /// <summary>Resumes spawning after a respawn with a configurable quiet period.</summary>
    public void ResumeSpawning(float graceSeconds)
    {
        spawningSuspended = false;
        float grace = Mathf.Max(0f, graceSeconds);
        nextZombieSpawnTime = Time.time + grace;
        nextMannequinSpawnTime = Time.time + grace;
    }

    /// <summary>Removes every zombie and mannequin owned by this manager.</summary>
    public void ClearEnemies()
    {
        DespawnAllZombies();
        DespawnAllMannequins();
    }

    public void DespawnAllEnemies()
    {
        ClearEnemies();
    }

    private void Tick()
    {
        PruneMannequinList();

        if (player == null)
            return;

        InfestedPlayerHealth health = player.GetComponent<InfestedPlayerHealth>();
        bool playerDead = health != null && health.IsDead;

        switch (mode)
        {
            case SpawnMode.Zombies:
                TickZombies(playerDead);
                DespawnAllMannequins();
                break;
            case SpawnMode.Mannequins:
                TickMannequins(playerDead);
                DespawnAllZombies();
                break;
            case SpawnMode.Mixed:
                TickZombies(playerDead);
                TickMannequins(playerDead);
                break;
            default:
                DespawnAllZombies();
                DespawnAllMannequins();
                break;
        }
    }

    private void TickZombies(bool playerDead)
    {
        InfestedZombie[] zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
        int existingCount = 0;
        bool removedOutOfRangeZombie = false;

        foreach (InfestedZombie zombie in zombies)
        {
            if (zombie == null)
                continue;

            float distance = HorizontalDistance(zombie.transform.position, player.position);
            if (distance > DespawnDistanceFromPlayer)
            {
                Destroy(zombie.gameObject);
                removedOutOfRangeZombie = true;
                continue;
            }

            existingCount++;
            zombie.SetSimulationActive(distance <= SimulationRange && !playerDead);

            if (zombie.IsDead)
            {
                if (zombie.DeadForSeconds >= zombie.CorpseLifetime)
                    Destroy(zombie.gameObject);
                continue;
            }

            if (playerDead)
                zombie.StopTargetingPlayer();
        }

        if (spawningSuspended || playerDead || removedOutOfRangeZombie)
            return;
        if (existingCount >= TargetPopulation || Time.time < nextZombieSpawnTime)
            return;
        if (walkerPrefab == null)
            return;

        Bounds worldBounds = GetFloodedGroundsBounds(player.position, out bool hasWorldBounds);
        float waterlineY = GetWaterlineY(out bool hasWaterline);
        int spawnCount = Mathf.Min(Random.Range(1, 4), TargetPopulation - existingCount);
        int spawnedThisTick = 0;

        for (int i = 0; i < spawnCount; i++)
        {
            zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
            if (!TryFindPosition(player.position, Vector3.forward, false, worldBounds, hasWorldBounds,
                    zombies, MinimumSpawnDistanceFromPlayer, SpawnRadius, waterlineY, hasWaterline,
                    out Vector3 spawnPosition))
                break;

            bool spawnMaynard = maynardPrefab != null && Random.value < MaynardSpawnChance;
            GameObject zombieObject = Instantiate(spawnMaynard ? maynardPrefab : walkerPrefab,
                spawnPosition, Quaternion.identity);
            zombieObject.name = spawnMaynard ? "Maynard" : "Zombie";
            InfestedZombie zombie = zombieObject.GetComponent<InfestedZombie>();
            if (zombie == null)
                zombie = zombieObject.AddComponent<InfestedZombie>();
            zombie.Initialize(player, spawnMaynard ? MaynardHealth : 100f);
            spawnedThisTick++;
        }

        nextZombieSpawnTime = Time.time + Random.Range(MinimumSpawnTickDelay, MaximumSpawnTickDelay);
        if (spawnedThisTick == 0 && Time.time >= nextFailureLogTime)
        {
            Debug.LogWarning("EnemySpawnManager could not find a valid zombie spawn position near the player.");
            nextFailureLogTime = Time.time + 5f;
        }
    }

    private void TickMannequins(bool playerDead)
    {
        if (spawningSuspended || playerDead)
            return;
        PruneDistantMannequins();
        if (mannequinPrefab == null || mannequins.Count >= mannequinMaxActive)
            return;
        if (Time.time < nextMannequinSpawnTime)
            return;

        if (SpawnMannequinNow() != null)
            nextMannequinSpawnTime = Time.time + mannequinSpawnInterval;
        else if (Time.time >= nextFailureLogTime)
        {
            Debug.LogWarning("EnemySpawnManager could not find a valid mannequin spawn position near the player.");
            nextFailureLogTime = Time.time + 5f;
        }
    }

    /// <summary>Spawns one mannequin respecting the active limit. Returns null on failure.</summary>
    public MannequinAIController SpawnMannequinNow()
    {
        if (mannequinPrefab == null || player == null)
            return null;

        PruneMannequinList();
        if (mannequins.Count >= mannequinMaxActive)
            return null;

        Bounds worldBounds = GetFloodedGroundsBounds(player.position, out bool hasWorldBounds);
        float waterlineY = GetWaterlineY(out bool hasWaterline);
        if (!TryFindMannequinPosition(worldBounds, hasWorldBounds, waterlineY, hasWaterline,
                out Vector3 position))
            return null;

        Vector3 forward = player.position - position;
        forward.y = 0f;
        Quaternion rotation = forward.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(forward.normalized, Vector3.up)
            : Quaternion.identity;

        GameObject instance = Instantiate(mannequinPrefab, position, rotation);
        instance.name = "Mannequin";
        MannequinAIController ai = instance.GetComponent<MannequinAIController>();
        if (ai == null)
            ai = instance.GetComponentInChildren<MannequinAIController>();
        if (ai == null)
        {
            Destroy(instance);
            return null;
        }

        ai.SetPlayer(player);
        mannequins.Add(ai);
        lastMannequinSpawnPosition = position;
        hasLastMannequinSpawnPosition = true;
        return ai;
    }

    private bool TryFindMannequinPosition(Bounds worldBounds, bool hasWorldBounds,
        float waterlineY, bool hasWaterline, out Vector3 position)
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            Vector2 direction = Random.insideUnitCircle.normalized;
            if (direction.sqrMagnitude < 0.01f)
                continue;

            float distance = Random.Range(mannequinMinimumSpawnDistance, mannequinMaximumSpawnDistance);
            Vector3 candidate = player.position + new Vector3(direction.x, 0f, direction.y) * distance;

            if (!TryGroundPosition(candidate, player.position.y, worldBounds, hasWorldBounds,
                    waterlineY, hasWaterline, out Vector3 grounded))
                continue;

            if (HorizontalDistance(grounded, player.position) < mannequinMinimumSpawnDistance)
                continue;
            if (!IsClearOfMannequins(grounded))
                continue;

            position = grounded + Vector3.up * 0.05f;
            return true;
        }

        position = default;
        return false;
    }

    private bool IsClearOfMannequins(Vector3 position)
    {
        float spacing = Mathf.Max(0f, mannequinSpacing);
        for (int i = 0; i < mannequins.Count; i++)
        {
            MannequinAIController mannequin = mannequins[i];
            if (mannequin == null)
                continue;
            if (HorizontalDistance(mannequin.transform.position, position) < spacing)
                return false;
        }

        if (hasLastMannequinSpawnPosition &&
            Vector3.Distance(lastMannequinSpawnPosition, position) < minimumMannequinSpawnSeparation)
            return false;

        return true;
    }

    private void PruneMannequinList()
    {
        for (int i = mannequins.Count - 1; i >= 0; i--)
            if (mannequins[i] == null)
                mannequins.RemoveAt(i);
    }

    private void PruneDistantMannequins()
    {
        if (player == null)
            return;

        for (int i = mannequins.Count - 1; i >= 0; i--)
        {
            MannequinAIController mannequin = mannequins[i];
            if (mannequin == null)
            {
                mannequins.RemoveAt(i);
                continue;
            }

            if (HorizontalDistance(mannequin.transform.position, player.position) > MannequinDespawnDistanceFromPlayer)
                DespawnMannequin(mannequin);
        }
    }

    public void DespawnAllZombies()
    {
        InfestedZombie[] zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
        for (int i = 0; i < zombies.Length; i++)
            if (zombies[i] != null)
                Destroy(zombies[i].gameObject);
    }

    public void DespawnAllMannequins()
    {
        MannequinAIController[] found = FindObjectsByType<MannequinAIController>(FindObjectsSortMode.None);
        for (int i = 0; i < found.Length; i++)
            DespawnMannequin(found[i]);

        for (int i = mannequins.Count - 1; i >= 0; i--)
            DespawnMannequin(mannequins[i]);

        mannequins.Clear();
    }

    /// <summary>
    /// Releases the encounter/camera, stops AI, animation and coroutines, then destroys
    /// the mannequin and removes every spawn-manager/encounter-manager reference.
    /// </summary>
    public void DespawnMannequin(MannequinAIController mannequin)
    {
        if (mannequin == null)
            return;

        mannequin.AbortEncounter();
        mannequin.enabled = false;
        mannequin.StopAllCoroutines();

        NavMeshAgent agent = mannequin.GetComponent<NavMeshAgent>();
        if (agent != null)
        {
            if (agent.enabled && agent.isOnNavMesh)
                agent.ResetPath();
            agent.enabled = false;
        }

        Animator animator = mannequin.GetComponentInChildren<Animator>(true);
        if (animator != null)
            animator.enabled = false;

        AttackCameraController.ForceRestoreActive();
        MannequinEncounterManager.Unregister(mannequin);
        mannequins.Remove(mannequin);
        Destroy(mannequin.gameObject);
    }

    private static Transform FindPlayer()
    {
        CharacterBehaviour[] characters = FindObjectsByType<CharacterBehaviour>(FindObjectsSortMode.None);
        if (characters.Length > 0)
            return characters[0].transform;

        Camera playerCamera = Camera.main;
        if (playerCamera != null)
        {
            CharController_Motor motor = playerCamera.GetComponentInParent<CharController_Motor>();
            if (motor != null)
                return motor.transform;
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform : null;
    }

    private static Bounds GetFloodedGroundsBounds(Vector3 playerPosition, out bool foundBounds)
    {
        Bounds mapBounds = default;
        bool hasMapBounds = false;
        foreach (Renderer mapRenderer in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (IsWaterObject(mapRenderer.transform) || mapRenderer is ParticleSystemRenderer)
                continue;

            if (!hasMapBounds)
            {
                mapBounds = mapRenderer.bounds;
                hasMapBounds = true;
            }
            else
            {
                mapBounds.Encapsulate(mapRenderer.bounds);
            }
        }

        if (hasMapBounds && mapBounds.size.x > 25f && mapBounds.size.z > 25f)
        {
            Terrain mapTerrain = Terrain.activeTerrain;
            if (mapTerrain != null)
            {
                Vector3 terrainSize = mapTerrain.terrainData.size;
                Bounds terrainBounds = new Bounds(mapTerrain.transform.position + terrainSize * 0.5f, terrainSize);
                float minX = Mathf.Max(mapBounds.min.x, terrainBounds.min.x);
                float maxX = Mathf.Min(mapBounds.max.x, terrainBounds.max.x);
                float minZ = Mathf.Max(mapBounds.min.z, terrainBounds.min.z);
                float maxZ = Mathf.Min(mapBounds.max.z, terrainBounds.max.z);
                if (maxX - minX > 25f && maxZ - minZ > 25f)
                {
                    mapBounds.SetMinMax(new Vector3(minX, mapBounds.min.y, minZ),
                        new Vector3(maxX, mapBounds.max.y, maxZ));
                    foundBounds = true;
                    return mapBounds;
                }
            }
            else
            {
                foundBounds = true;
                return mapBounds;
            }
        }

        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
        {
            Vector3 size = terrain.terrainData.size;
            foundBounds = true;
            return new Bounds(terrain.transform.position + size * 0.5f, size);
        }

        Bounds largestBounds = default;
        float largestGroundArea = 400f;
        Collider[] colliders = FindObjectsByType<Collider>(FindObjectsSortMode.None);
        foreach (Collider worldCollider in colliders)
        {
            if (worldCollider.isTrigger || worldCollider.bounds.extents.y > 8f ||
                Mathf.Abs(worldCollider.bounds.center.y - playerPosition.y) > 12f)
                continue;

            Bounds candidateBounds = worldCollider.bounds;
            float area = candidateBounds.size.x * candidateBounds.size.z;
            if (area > largestGroundArea)
            {
                largestGroundArea = area;
                largestBounds = candidateBounds;
            }
        }

        foundBounds = largestGroundArea > 400f;
        return largestBounds;
    }

    private static float GetWaterlineY(out bool foundWater)
    {
        Transform[] transforms = FindObjectsByType<Transform>(FindObjectsSortMode.None);
        List<float> heights = new List<float>();
        foreach (Transform item in transforms)
        {
            if (item.name.IndexOf("3D_Water", System.StringComparison.OrdinalIgnoreCase) >= 0)
                heights.Add(item.position.y);
        }

        if (heights.Count == 0)
        {
            foundWater = false;
            return 0f;
        }

        heights.Sort();
        foundWater = true;
        return heights[heights.Count / 2];
    }

    private static bool IsWaterObject(Transform item)
    {
        for (Transform current = item; current != null; current = current.parent)
        {
            if (current.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private static bool TryFindPosition(
        Vector3 playerPosition,
        Vector3 preferredDirection,
        bool preferForward,
        Bounds worldBounds,
        bool hasWorldBounds,
        InfestedZombie[] zombies,
        float minimumDistance,
        float maximumDistance,
        float waterlineY,
        bool hasWaterline,
        out Vector3 spawnPosition)
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            Vector2 direction;
            if (preferForward)
            {
                float angle = Random.Range(-65f, 65f);
                Vector3 direction3D = Quaternion.Euler(0f, angle, 0f) * preferredDirection;
                direction = new Vector2(direction3D.x, direction3D.z).normalized;
            }
            else
            {
                direction = Random.insideUnitCircle.normalized;
            }

            if (direction.sqrMagnitude < 0.001f)
                continue;
            float distance = Mathf.Sqrt(Random.Range(minimumDistance * minimumDistance, maximumDistance * maximumDistance));
            Vector3 candidate = playerPosition + new Vector3(direction.x, 0f, direction.y) * distance;

            if (TryGroundPosition(candidate, playerPosition.y, worldBounds, hasWorldBounds, waterlineY,
                    hasWaterline, out Vector3 groundedPosition) &&
                HorizontalDistance(groundedPosition, playerPosition) >= minimumDistance &&
                HorizontalDistance(groundedPosition, playerPosition) <= maximumDistance &&
                IsSeparatedFromZombies(groundedPosition, zombies))
            {
                spawnPosition = groundedPosition;
                return true;
            }
        }

        spawnPosition = default;
        return false;
    }

    private static bool TryGroundPosition(
        Vector3 candidate,
        float playerHeight,
        Bounds worldBounds,
        bool hasWorldBounds,
        float waterlineY,
        bool hasWaterline,
        out Vector3 groundedPosition)
    {
        Terrain terrain = FindEnvironmentTerrain();
        if (terrain == null || !IsInsideTerrain(terrain, candidate))
        {
            groundedPosition = default;
            return false;
        }

        float terrainHeight = terrain.SampleHeight(candidate) + terrain.transform.position.y;
        Vector3 terrainPoint = new Vector3(candidate.x, terrainHeight, candidate.z);
        if (hasWaterline && terrainPoint.y <= waterlineY + 0.5f)
        {
            groundedPosition = default;
            return false;
        }

        if (NavMesh.SamplePosition(terrainPoint, out NavMeshHit navHit, 3f, NavMesh.AllAreas) &&
            IsInsideTerrain(terrain, navHit.position))
        {
            groundedPosition = navHit.position;
            return true;
        }

        // The terrain itself is authoritative; this fallback still guarantees
        // that an enemy never spawns on a prop, collider, or water object.
        groundedPosition = terrainPoint;
        return true;
    }

    private static Terrain FindEnvironmentTerrain()
    {
        if (configuredSpawnTerrain != null)
            return configuredSpawnTerrain;

        Terrain[] terrains = FindObjectsByType<Terrain>(FindObjectsSortMode.None);
        foreach (Terrain terrain in terrains)
        {
            if (!string.Equals(terrain.gameObject.scene.name, "Scene_A", System.StringComparison.OrdinalIgnoreCase))
                continue;

            for (Transform current = terrain.transform; current != null; current = current.parent)
            {
                if (string.Equals(current.name, "Environment", System.StringComparison.OrdinalIgnoreCase))
                    return terrain;
            }
        }

        return null;
    }

    private static bool IsInsideTerrain(Terrain terrain, Vector3 position)
    {
        Vector3 terrainOrigin = terrain.transform.position;
        Vector3 terrainSize = terrain.terrainData.size;
        return position.x >= terrainOrigin.x && position.x <= terrainOrigin.x + terrainSize.x &&
            position.z >= terrainOrigin.z && position.z <= terrainOrigin.z + terrainSize.z;
    }

    private static bool IsSeparatedFromZombies(Vector3 position, InfestedZombie[] zombies)
    {
        foreach (InfestedZombie zombie in zombies)
        {
            if (zombie != null && !zombie.IsDead &&
                HorizontalDistance(zombie.transform.position, position) < MinimumZombieSpacing)
                return false;
        }

        return true;
    }

    private static float HorizontalDistance(Vector3 first, Vector3 second)
    {
        first.y = 0f;
        second.y = 0f;
        return Vector3.Distance(first, second);
    }

    private void OnValidate()
    {
        mannequinMaxActive = Mathf.Max(1, mannequinMaxActive);
        mannequinSpawnInterval = Mathf.Max(0.5f, mannequinSpawnInterval);
        mannequinMaximumSpawnDistance = Mathf.Max(mannequinMinimumSpawnDistance + 1f, mannequinMaximumSpawnDistance);
    }
}
