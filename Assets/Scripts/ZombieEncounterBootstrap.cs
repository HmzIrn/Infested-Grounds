using System.Collections;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Maintains a small zombie population across the playable world.</summary>
public sealed class ZombieEncounterBootstrap : MonoBehaviour
{
    private const string ZombieResourcePath = "InfestedGrounds/Zombie/Models/Walker";
    private const string MaynardResourcePath = "InfestedGrounds/Zombie/Models/Maynard";
    private const float MaynardSpawnChance = 0.5f;
    private const float MaynardHealth = 250f;
    private const int TargetPopulation = 100;
    private const float MinimumSpawnDistanceFromPlayer = 25f;
    private const float FallbackSpawnMaximumDistance = 40f;
    private const int VisibleFarSpawnCount = 8;
    private const float VisibleFarSpawnMinimum = 40f;
    private const float VisibleFarSpawnMaximum = 80f;
    private const float SimulationRange = 50f;
    private const float CorpseLifetime = 30f;
    private const float ReconcileInterval = 0.1f;
    private const float MinimumZombieSpacing = 9f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateForLoadedScene()
    {
        new GameObject("Zombie Encounter Bootstrap").AddComponent<ZombieEncounterBootstrap>();
    }

    private IEnumerator Start()
    {
        GameObject zombieModel = Resources.Load<GameObject>(ZombieResourcePath);
        if (zombieModel == null)
        {
            Debug.LogError($"Zombie model missing from Resources/{ZombieResourcePath}.");
            Destroy(gameObject);
            yield break;
        }
        GameObject maynardModel = Resources.Load<GameObject>(MaynardResourcePath);
        if (maynardModel == null)
            Debug.LogWarning($"Maynard model missing from Resources/{MaynardResourcePath}; only Walker zombies will spawn.");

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

        if (player.GetComponent<InfestedPlayerHealth>() == null)
            player.gameObject.AddComponent<InfestedPlayerHealth>();

        Bounds worldBounds = GetFloodedGroundsBounds(player.position, out bool hasWorldBounds);
        float waterlineY = GetWaterlineY(out bool hasWaterline);
        int visibleFarSpawned = 0;
        float nextSpawnTime = 0f;
        float nextFailureLog = 0f;
        Debug.Log($"Flooded Grounds spawn region: {worldBounds}. Waterline: {(hasWaterline ? waterlineY.ToString("F1") : "not found")}. Target: {TargetPopulation}; minimum player distance: {MinimumSpawnDistanceFromPlayer} m.");

        while (player != null)
        {
            InfestedZombie[] zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
            int livingCount = 0;

            foreach (InfestedZombie zombie in zombies)
            {
                if (zombie == null)
                    continue;

                float distance = HorizontalDistance(zombie.transform.position, player.position);
                zombie.SetSimulationActive(distance <= SimulationRange);

                if (zombie.IsDead)
                {
                    if (distance > SimulationRange || zombie.DeadForSeconds >= CorpseLifetime)
                        Destroy(zombie.gameObject);
                    continue;
                }

                livingCount++;
            }

            if (livingCount < TargetPopulation && Time.time >= nextSpawnTime)
            {
                bool foundPosition = false;
                bool usedVisibleFarBand = visibleFarSpawned < VisibleFarSpawnCount;
                Vector3 spawnPosition = default;
                if (usedVisibleFarBand)
                {
                    foundPosition = TryFindPosition(player.position, player.forward, true, worldBounds,
                        hasWorldBounds, zombies, VisibleFarSpawnMinimum, VisibleFarSpawnMaximum,
                        waterlineY, hasWaterline, out spawnPosition);
                }
                if (!foundPosition)
                {
                    foundPosition = TryFindRandomWorldPosition(player.position, worldBounds,
                        hasWorldBounds, waterlineY, hasWaterline, zombies, out spawnPosition);
                    usedVisibleFarBand = false;
                }

                if (foundPosition)
                {
                    bool spawnMaynard = maynardModel != null && Random.value < MaynardSpawnChance;
                    GameObject zombieObject = Instantiate(spawnMaynard ? maynardModel : zombieModel,
                        spawnPosition, Quaternion.identity);
                    zombieObject.name = spawnMaynard ? "Maynard" : "Zombie";
                    InfestedZombie zombie = zombieObject.AddComponent<InfestedZombie>();
                    zombie.Initialize(player, spawnMaynard ? MaynardHealth : 100f);
                    zombie.SetSimulationActive(HorizontalDistance(spawnPosition, player.position) <= SimulationRange);
                    Debug.Log($"Spawned zombie at {spawnPosition:F1}; player at {player.position:F1}.");
                    if (usedVisibleFarBand)
                        visibleFarSpawned++;
                    nextSpawnTime = Time.time + ReconcileInterval;
                }
                else
                {
                    nextSpawnTime = Time.time + 2f;
                    if (Time.time >= nextFailureLog)
                    {
                        Debug.LogWarning("Could not find a valid ground position for a zombie. Check the world ground colliders or Terrain.");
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
            MinimumSpawnDistanceFromPlayer, FallbackSpawnMaximumDistance, waterlineY, hasWaterline,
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

            if (hasWorldBounds && !worldBounds.Contains(new Vector3(candidate.x, worldBounds.center.y, candidate.z)))
                continue;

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
        if (NavMesh.SamplePosition(candidate, out NavMeshHit navHit, 3f, NavMesh.AllAreas) &&
            (!hasWorldBounds || navHit.position.y >= worldBounds.min.y - 2f && navHit.position.y <= worldBounds.max.y + 4f) &&
            (!hasWaterline || navHit.position.y > waterlineY + 0.5f))
        {
            groundedPosition = navHit.position;
            return true;
        }

        float rayStartHeight = hasWorldBounds ? Mathf.Max(worldBounds.max.y + 100f, playerHeight + 100f) : playerHeight + 100f;
        Vector3 rayOrigin = new Vector3(candidate.x, rayStartHeight, candidate.z);
        float rayDistance = hasWorldBounds ? worldBounds.size.y + 250f : 500f;
        RaycastHit[] groundHits = Physics.RaycastAll(rayOrigin, Vector3.down, rayDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        System.Array.Sort(groundHits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit groundHit in groundHits)
        {
            if (IsWaterObject(groundHit.transform) || groundHit.normal.y < 0.45f ||
                hasWaterline && groundHit.point.y <= waterlineY + 0.5f ||
                hasWorldBounds && (groundHit.point.y < worldBounds.min.y - 2f || groundHit.point.y > worldBounds.max.y + 4f) ||
                !hasWorldBounds && Mathf.Abs(groundHit.point.y - playerHeight) > 12f)
                continue;

            groundedPosition = groundHit.point;
            return true;
        }

        groundedPosition = default;
        return false;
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
