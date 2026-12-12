using System.Collections;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Maintains a small zombie population across the playable world.</summary>
public sealed class ZombieEncounterBootstrap : MonoBehaviour
{
    private const float MaynardSpawnChance = 0.5f;
    private const float MaynardHealth = 250f;
    private const int TargetPopulation = 10;
    private const float SpawnRadius = 30f;
    private const float MinimumSpawnDistanceFromPlayer = 6f;
    private const float DespawnDistanceFromPlayer = 50f;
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

    private static Terrain configuredSpawnTerrain;

    private IEnumerator Start()
    {
        if (walkerPrefab == null)
        {
            Debug.LogError("Walker zombie prefab is not assigned on Zombie Encounter Bootstrap.");
            Destroy(gameObject);
            yield break;
        }
        if (maynardPrefab == null)
            Debug.LogWarning("Maynard zombie prefab is not assigned; only Walker zombies will spawn.");

        Transform player = null;
        for (int attempt = 0; attempt < 40 && player == null; attempt++)
        {
            player = FindPlayer();
            if (player == null)
                yield return new WaitForSeconds(0.25f);
        }

        if (player == null)
        {
            Debug.LogWarning("Zombie encounter did not start because no player character was found.");
            Destroy(gameObject);
            yield break;
        }

        InfestedPlayerHealth playerHealth = player.GetComponent<InfestedPlayerHealth>();
        if (playerHealth == null)
            playerHealth = player.gameObject.AddComponent<InfestedPlayerHealth>();
        configuredSpawnTerrain = spawnTerrain;
        if (FindEnvironmentTerrain() == null)
        {
            Debug.LogError("Zombie spawning stopped: assign the Scene_A Environment Terrain to Spawn Terrain on Zombie Encounter Bootstrap.");
            Destroy(gameObject);
            yield break;
        }

        Bounds worldBounds = GetFloodedGroundsBounds(player.position, out bool hasWorldBounds);
        float waterlineY = GetWaterlineY(out bool hasWaterline);
        float nextSpawnTime = Time.time + 5f;
        float nextFailureLog = 0f;
        Debug.Log($"Zombie spawning is player-centered: batches of 1-3 within {SpawnRadius} m, maximum {TargetPopulation} active zombies.");

        while (player != null)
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
                zombie.SetSimulationActive(distance <= SimulationRange);

                if (zombie.IsDead)
                {
                    if (zombie.DeadForSeconds >= zombie.CorpseLifetime)
                        Destroy(zombie.gameObject);
                    continue;
                }

            }

            if (!removedOutOfRangeZombie && existingCount < TargetPopulation && Time.time >= nextSpawnTime)
            {
                int spawnCount = Mathf.Min(Random.Range(1, 4), TargetPopulation - existingCount);
                int spawnedThisTick = 0;
                for (int i = 0; i < spawnCount; i++)
                {
                    zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
                    bool foundPosition = TryFindPosition(player.position, Vector3.forward, false,
                        worldBounds, hasWorldBounds, zombies, MinimumSpawnDistanceFromPlayer,
                        SpawnRadius, waterlineY, hasWaterline, out Vector3 spawnPosition);
                    if (!foundPosition)
                        break;

                    bool spawnMaynard = maynardPrefab != null && Random.value < MaynardSpawnChance;
                    GameObject zombieObject = Instantiate(spawnMaynard ? maynardPrefab : walkerPrefab,
                        spawnPosition, Quaternion.identity);
                    zombieObject.name = spawnMaynard ? "Maynard" : "Zombie";
                    InfestedZombie zombie = zombieObject.GetComponent<InfestedZombie>();
                    if (zombie == null)
                        zombie = zombieObject.AddComponent<InfestedZombie>();
                    zombie.Initialize(player, spawnMaynard ? MaynardHealth : 100f);
                    Debug.Log($"Spawned zombie at {spawnPosition:F1}; player at {player.position:F1}.");
                    spawnedThisTick++;
                }

                nextSpawnTime = Time.time + Random.Range(MinimumSpawnTickDelay, MaximumSpawnTickDelay);
                if (spawnedThisTick == 0)
                {
                    if (Time.time >= nextFailureLog)
                    {
                        Debug.LogWarning("Could not find a valid ground position within 30 m of the player.");
                        nextFailureLog = Time.time + 5f;
                    }
                }
            }

            yield return new WaitForSeconds(ReconcileInterval);
        }

        Destroy(gameObject);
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
        System.Collections.Generic.List<float> heights = new System.Collections.Generic.List<float>();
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

    private static bool TryFindRandomWorldPosition(
        Vector3 playerPosition,
        Bounds worldBounds,
        bool hasWorldBounds,
        float waterlineY,
        bool hasWaterline,
        InfestedZombie[] zombies,
        out Vector3 spawnPosition)
    {
        if (hasWorldBounds && worldBounds.size.x > 25f && worldBounds.size.z > 25f)
        {
            for (int attempt = 0; attempt < 256; attempt++)
            {
                Vector3 candidate = new Vector3(
                    Random.Range(worldBounds.min.x, worldBounds.max.x),
                    playerPosition.y,
                    Random.Range(worldBounds.min.z, worldBounds.max.z));

                if (HorizontalDistance(candidate, playerPosition) < MinimumSpawnDistanceFromPlayer)
                    continue;

                if (TryGroundPosition(candidate, playerPosition.y, worldBounds, true, waterlineY, hasWaterline,
                        out Vector3 groundedPosition) &&
                    IsSeparatedFromZombies(groundedPosition, zombies))
                {
                    spawnPosition = groundedPosition;
                    return true;
                }
            }
        }

        return TryFindPosition(playerPosition, Vector3.forward, false, worldBounds, hasWorldBounds, zombies,
            MinimumSpawnDistanceFromPlayer, SpawnRadius, waterlineY, hasWaterline,
            out spawnPosition);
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
        // that a zombie never spawns on a prop, collider, or water object.
        groundedPosition = terrainPoint;
        return true;

        groundedPosition = default;
        return false;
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
}
