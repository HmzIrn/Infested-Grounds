using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SetupProgressionScene
{
    public static string Run()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (scene.path != "Assets/Flooded_Grounds/Scenes/Scene_A.unity")
            return "WRONG_SCENE: " + scene.path;

        GameObject[] roots = scene.GetRootGameObjects();
        GameObject point1 = roots.FirstOrDefault(g => g.name == "Point1");
        GameObject point2 = roots.FirstOrDefault(g => g.name == "Point2");
        GameObject point3 = roots.FirstOrDefault(g => g.name == "Point3");
        if (point1 == null || point2 == null || point3 == null)
            return "POINTS_MISSING";
        if (!point1.activeSelf) point1.SetActive(true);
        if (!point2.activeSelf) point2.SetActive(true);
        if (!point3.activeSelf) point3.SetActive(true);

        List<CheckpointTrigger> triggers = new List<CheckpointTrigger>
        {
            ConfigurePoint(point1, "POINT 1", 0, point2.transform.position),
            ConfigurePoint(point2, "POINT 2", 1, point3.transform.position),
            ConfigurePoint(point3, "POINT 3", 2, point3.transform.position + point3.transform.forward)
        };

        GameObject spawnObject = roots.FirstOrDefault(g => g.name == "Zombie Encounter Bootstrap") ??
                                 roots.FirstOrDefault(g => g.name == "Enemy Spawn Manager");
        if (spawnObject == null)
        {
            spawnObject = new GameObject("Enemy Spawn Manager");
            SceneManager.MoveGameObjectToScene(spawnObject, scene);
        }
        spawnObject.name = "Enemy Spawn Manager";
        EnemySpawnManager spawnManager = spawnObject.GetComponent<EnemySpawnManager>();
        if (spawnManager == null)
            spawnManager = spawnObject.AddComponent<EnemySpawnManager>();

        SerializedObject spawnSo = new SerializedObject(spawnManager);
        AssignIfNull(spawnSo, "walkerPrefab",
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/InfestedGrounds/Zombie/Prefabs/Walker.prefab"));
        AssignIfNull(spawnSo, "maynardPrefab",
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/InfestedGrounds/Zombie/Prefabs/Maynard.prefab"));
        SetObject(spawnSo, "mannequinPrefab",
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/InfestedGrounds/Zombie/Prefabs/Mannequin.prefab"));
        SetInt(spawnSo, "mannequinMaxActive", 3);
        SetFloat(spawnSo, "mannequinSpawnInterval", 12f);
        SetFloat(spawnSo, "mannequinFirstSpawnDelay", 1.5f);
        SetFloat(spawnSo, "mannequinMinimumSpawnDistance", 10f);
        SetFloat(spawnSo, "mannequinMaximumSpawnDistance", 18f);
        SetFloat(spawnSo, "mannequinSpacing", 4f);
        SetInt(spawnSo, "initialMode", (int)EnemySpawnManager.SpawnMode.Zombies);
        spawnSo.ApplyModifiedPropertiesWithoutUndo();

        GameObject managerObject = roots.FirstOrDefault(g => g.name == "Level Progression");
        if (managerObject == null)
        {
            managerObject = new GameObject("Level Progression");
            SceneManager.MoveGameObjectToScene(managerObject, scene);
        }

        CheckpointManager checkpointManager = managerObject.GetComponent<CheckpointManager>();
        if (checkpointManager == null)
            checkpointManager = managerObject.AddComponent<CheckpointManager>();
        LevelProgressionManager progression = managerObject.GetComponent<LevelProgressionManager>();
        if (progression == null)
            progression = managerObject.AddComponent<LevelProgressionManager>();
        ObjectiveMarkerController marker = managerObject.GetComponent<ObjectiveMarkerController>();
        if (marker == null)
            marker = managerObject.AddComponent<ObjectiveMarkerController>();

        Canvas canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .FirstOrDefault(c => c.gameObject.scene == scene && c.renderMode == RenderMode.ScreenSpaceOverlay &&
                                 c.name == "Canvas");
        if (canvas == null)
            canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(c => c.gameObject.scene == scene && c.renderMode == RenderMode.ScreenSpaceOverlay);

        SerializedObject checkpointSo = new SerializedObject(checkpointManager);
        SerializedProperty checkpointList = checkpointSo.FindProperty("checkpoints");
        checkpointList.arraySize = triggers.Count;
        for (int i = 0; i < triggers.Count; i++)
            checkpointList.GetArrayElementAtIndex(i).objectReferenceValue = triggers[i];
        SetObject(checkpointSo, "enemySpawnManager", spawnManager);
        SetObject(checkpointSo, "progressionManager", progression);
        checkpointSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject progressionSo = new SerializedObject(progression);
        SetObject(progressionSo, "checkpointManager", checkpointManager);
        SetObject(progressionSo, "enemySpawnManager", spawnManager);
        SetObject(progressionSo, "objectiveMarkerController", marker);
        progressionSo.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject markerSo = new SerializedObject(marker);
        if (canvas != null)
            SetObject(markerSo, "targetCanvas", canvas);
        SetFloat(markerSo, "edgeMargin", 72f);
        SetFloat(markerSo, "markerSize", 64f);
        SetBool(markerSo, "showDistance", true);
        markerSo.ApplyModifiedPropertiesWithoutUndo();

        // The spawn manager owns mannequin spawning by section now. The old one-shot
        // bootstrap would put mannequins in section 1, so it is removed from the scene.
        foreach (MannequinEncounterBootstrap oldBootstrap in
                 Object.FindObjectsByType<MannequinEncounterBootstrap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (oldBootstrap.gameObject.scene == scene)
                Object.DestroyImmediate(oldBootstrap, true);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return "OK canvas=" + (canvas != null ? canvas.name : "none") +
               " triggers=" + triggers.Count + " spawn=" + spawnManager.name;
    }

    private static CheckpointTrigger ConfigurePoint(GameObject point, string displayName,
        int index, Vector3 lookTarget)
    {
        SphereCollider triggerCollider = point.GetComponent<SphereCollider>();
        if (triggerCollider == null)
            triggerCollider = point.AddComponent<SphereCollider>();
        triggerCollider.isTrigger = true;

        Transform respawn = EnsureChild(point.transform, "RespawnPoint", new Vector3(0f, 0.1f, 0f));
        Vector3 forward = lookTarget - point.transform.position;
        forward.y = 0f;
        if (forward.sqrMagnitude > 0.001f)
            respawn.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        else
            respawn.rotation = point.transform.rotation;

        Transform marker = EnsureChild(point.transform, "ObjectiveMarker", new Vector3(0f, 2.2f, 0f));

        Transform existingBeacon = point.transform.Find("Activation Beacon");
        GameObject beacon;
        if (existingBeacon != null)
        {
            beacon = existingBeacon.gameObject;
        }
        else
        {
            beacon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            beacon.name = "Activation Beacon";
            beacon.transform.SetParent(point.transform, false);
            Collider beaconCollider = beacon.GetComponent<Collider>();
            if (beaconCollider != null)
                Object.DestroyImmediate(beaconCollider);
            beacon.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            beacon.transform.localScale = Vector3.one * 0.35f;
        }

        Light light = beacon.GetComponent<Light>();
        if (light == null)
            light = beacon.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 8f;
        light.intensity = 0.6f;
        light.color = new Color(0.25f, 1f, 0.5f, 1f);
        light.shadows = LightShadows.None;
        beacon.SetActive(false);

        CheckpointTrigger trigger = point.GetComponent<CheckpointTrigger>();
        if (trigger == null)
            trigger = point.AddComponent<CheckpointTrigger>();

        SerializedObject so = new SerializedObject(trigger);
        SetInt(so, "progressionIndex", index);
        SetString(so, "displayName", displayName);
        SetFloat(so, "activationRadius", 4.5f);
        SetObject(so, "triggerCollider", triggerCollider);
        SetObject(so, "respawnPoint", respawn);
        SetObject(so, "objectiveMarker", marker);
        SetObject(so, "visualToEnable", beacon);
        SetObject(so, "activationLight", light);
        SetColor(so, "activatedLightColor", new Color(0.25f, 1f, 0.5f, 1f));
        SetFloat(so, "activatedLightIntensity", 3f);
        so.ApplyModifiedPropertiesWithoutUndo();

        return trigger;
    }

    private static Transform EnsureChild(Transform parent, string childName, Vector3 localPosition)
    {
        Transform existing = parent.Find(childName);
        if (existing != null)
            return existing;

        GameObject child = new GameObject(childName);
        child.transform.SetParent(parent, false);
        child.transform.localPosition = localPosition;
        child.transform.localRotation = Quaternion.identity;
        return child.transform;
    }

    private static void AssignIfNull(SerializedObject so, string propertyName, Object value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null && property.objectReferenceValue == null && value != null)
            property.objectReferenceValue = value;
    }

    private static void SetObject(SerializedObject so, string propertyName, Object value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.objectReferenceValue = value;
    }

    private static void SetInt(SerializedObject so, string propertyName, int value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.intValue = value;
    }

    private static void SetFloat(SerializedObject so, string propertyName, float value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.floatValue = value;
    }

    private static void SetBool(SerializedObject so, string propertyName, bool value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.boolValue = value;
    }

    private static void SetString(SerializedObject so, string propertyName, string value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.stringValue = value;
    }

    private static void SetColor(SerializedObject so, string propertyName, Color value)
    {
        SerializedProperty property = so.FindProperty(propertyName);
        if (property != null)
            property.colorValue = value;
    }
}
