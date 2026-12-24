using System.Collections;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;

/// <summary>
/// Places the mannequin encounter in Scene_A. Mannequins are spawned on the terrain
/// around the player at a comfortable distance so the "moves when unseen" behaviour can
/// be observed. No respawning or despawning happens; the encounter manager and the
/// mannequin AI handle the rest. The bootstrap is intentionally small and is not
/// required for the mannequin prefab to work.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinEncounterBootstrap : MonoBehaviour
{
    [Header("Mannequin")]
    [SerializeField] private GameObject mannequinPrefab;
    [SerializeField, Min(1)] private int mannequinCount = 1;

    [Header("Spawn")]
    [SerializeField] private Terrain spawnTerrain;
    [SerializeField, Min(2f)] private float minimumSpawnDistance = 9f;
    [SerializeField, Min(2f)] private float maximumSpawnDistance = 16f;
    [SerializeField, Min(0f)] private float minimumMannequinSpacing = 4f;
    [SerializeField, Min(0f)] private float waterClearance = 0.6f;

    [Header("Timing")]
    [SerializeField, Min(0f)] private float spawnDelay = 1f;

    private static readonly string[] PlayerComponentNames = { "Character", "CharController_Motor" };

    private IEnumerator Start()
    {
        if (mannequinPrefab == null)
        {
            Debug.LogError("MannequinEncounterBootstrap has no mannequin prefab assigned.");
            yield break;
        }

        if (spawnDelay > 0f)
            yield return new WaitForSeconds(spawnDelay);

        Transform player = FindPlayer();
        if (player == null)
        {
            Debug.LogWarning("MannequinEncounterBootstrap could not find a player; no mannequins were spawned.");
            yield break;
        }

        Terrain terrain = spawnTerrain != null ? spawnTerrain : Terrain.activeTerrain;
        if (terrain == null)
        {
            Debug.LogWarning("MannequinEncounterBootstrap has no terrain; spawning mannequins at the player's height.");
        }

        int spawned = 0;
        int attempts = 0;
        while (spawned < mannequinCount && attempts < mannequinCount * 24)
        {
            attempts++;
            if (!TryFindSpawnPosition(player.position, terrain, out Vector3 position))
                continue;

            Vector3 forward = player.position - position;
            forward.y = 0f;
            Quaternion rotation = forward.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                : Quaternion.identity;

            GameObject instance = Instantiate(mannequinPrefab, position, rotation);
            instance.name = mannequinCount > 1 ? $"Mannequin {spawned + 1}" : "Mannequin";

            MannequinAIController ai = instance.GetComponent<MannequinAIController>();
            if (ai == null)
                ai = instance.GetComponentInChildren<MannequinAIController>();
            if (ai != null)
                ai.SetPlayer(player);

            spawned++;
        }

        if (spawned < mannequinCount)
            Debug.LogWarning($"MannequinEncounterBootstrap spawned {spawned}/{mannequinCount} mannequins.");
        else
            Debug.Log($"MannequinEncounterBootstrap spawned {spawned} mannequin(s) around the player.");
    }

    private bool TryFindSpawnPosition(Vector3 playerPosition, Terrain terrain, out Vector3 position)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector2 direction = Random.insideUnitCircle.normalized;
            if (direction.sqrMagnitude < 0.01f)
                continue;

            float distance = Random.Range(minimumSpawnDistance, maximumSpawnDistance);
            Vector3 candidate = playerPosition + new Vector3(direction.x, 0f, direction.y) * distance;

            if (terrain != null)
            {
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (candidate.x < origin.x || candidate.x > origin.x + size.x ||
                    candidate.z < origin.z || candidate.z > origin.z + size.z)
                    continue;

                candidate.y = terrain.SampleHeight(candidate) + origin.y;
            }

            if (Physics.Raycast(candidate + Vector3.up * 4f, Vector3.down, out RaycastHit hit,
                    12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                candidate = hit.point;

            if (IsWater(candidate, waterClearance))
                continue;

            if (!IsClearOfOtherMannequins(candidate, minimumMannequinSpacing))
                continue;

            position = candidate;
            return true;
        }

        position = default;
        return false;
    }

    private static bool IsWater(Vector3 position, float clearance)
    {
        foreach (Transform candidate in FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (candidate.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (position.y <= candidate.position.y + clearance)
                return true;
        }
        return false;
    }

    private static bool IsClearOfOtherMannequins(Vector3 position, float spacing)
    {
        if (spacing <= 0f)
            return true;

        MannequinAIController[] mannequins =
            FindObjectsByType<MannequinAIController>(FindObjectsSortMode.None);
        foreach (MannequinAIController mannequin in mannequins)
        {
            if (mannequin == null)
                continue;
            Vector3 delta = mannequin.transform.position - position;
            delta.y = 0f;
            if (delta.sqrMagnitude < spacing * spacing)
                return false;
        }
        return true;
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
