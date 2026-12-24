using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;

/// <summary>
/// Temporary play-mode test for line-of-sight occlusion and obstacle navigation.
/// Not part of the shipped feature.
/// </summary>
public sealed class MannequinOcclusionTest : MonoBehaviour
{
    private readonly StringBuilder log = new StringBuilder();
    private string reportPath;

    private Transform player;
    private Rigidbody playerBody;
    private Camera cameraComponent;
    private InfestedPlayerHealth health;
    private GameObject prefab;

    private IEnumerator Start()
    {
        reportPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AgentScripts",
            "MannequinOcclusionReport.txt"));
        File.WriteAllText(reportPath, "MANNEQUIN OCCLUSION / NAVIGATION TEST\n");
        yield return null;
        yield return RunTests();
    }

    private IEnumerator RunTests()
    {
        foreach (ZombieEncounterBootstrap bootstrap in
                 FindObjectsByType<ZombieEncounterBootstrap>(FindObjectsSortMode.None))
            bootstrap.enabled = false;
        foreach (MannequinEncounterBootstrap bootstrap in
                 FindObjectsByType<MannequinEncounterBootstrap>(FindObjectsSortMode.None))
            bootstrap.enabled = false;
        foreach (InfestedZombie zombie in FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None))
            Destroy(zombie.gameObject);
        foreach (MannequinAIController existing in
                 FindObjectsByType<MannequinAIController>(FindObjectsSortMode.None))
            Destroy(existing.gameObject);
        yield return null;

        CharacterBehaviour found = FindFirstObjectByType<CharacterBehaviour>();
        if (found == null)
        {
            Log("FAIL | player | CharacterBehaviour not found");
            Finish();
            yield break;
        }

        player = found.transform;
        playerBody = player.GetComponent<Rigidbody>();
        cameraComponent = player.GetComponentInChildren<Camera>(true);
        health = player.GetComponent<InfestedPlayerHealth>();
        if (health == null)
            health = FindFirstObjectByType<InfestedPlayerHealth>();
        prefab = Resources.Load<GameObject>("InfestedGrounds/Zombie/Prefabs/Mannequin");

        Check("player found", player != null);
        Check("camera found", cameraComponent != null);
        Check("prefab found", prefab != null);
        if (cameraComponent == null || prefab == null)
        {
            Finish();
            yield break;
        }

        SetHealth(100f);
        yield return new WaitForSeconds(0.2f);

        Vector3 forward = FlatForward();
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 spawnDirection = forward;

        // ------------------------------------------------------------------
        // PHASE 1: a wall between camera and mannequin blocks visibility.
        // ------------------------------------------------------------------
        MannequinAIController wallMannequin = Spawn("Wall Mannequin",
            player.position + spawnDirection * 6.5f, Quaternion.LookRotation(-spawnDirection, Vector3.up));
        Check("wall mannequin spawned", wallMannequin != null);
        if (wallMannequin == null)
        {
            Finish();
            yield break;
        }

        GameObject wall = CreateBox("Test Wall",
            player.position + spawnDirection * 3.0f + Vector3.up * 1.6f,
            Quaternion.LookRotation(spawnDirection, Vector3.up),
            new Vector3(4f, 3.2f, 0.4f));
        yield return new WaitForSeconds(0.3f);

        AimAt(wallMannequin.transform.position);
        yield return new WaitForSeconds(0.6f);
        Check("wall blocks line of sight", !wallMannequin.IsVisible,
            "visible=" + wallMannequin.IsVisible +
            " blocker=" + (wallMannequin.GetComponent<MannequinVisibilityDetector>().LastBlocker != null
                ? wallMannequin.GetComponent<MannequinVisibilityDetector>().LastBlocker.name
                : "none"));
        Check("wall makes mannequin enter Approaching", 
            wallMannequin.CurrentState != MannequinAIController.MannequinState.Observed,
            "state=" + wallMannequin.CurrentState);

        // ------------------------------------------------------------------
        // PHASE 2: removing the wall makes the same mannequin visible again.
        // ------------------------------------------------------------------
        Destroy(wall);
        yield return new WaitForSeconds(0.25f);
        AimAt(wallMannequin.transform.position);
        float visibleDeadline = Time.time + 2f;
        while (!wallMannequin.IsVisible && Time.time < visibleDeadline)
            yield return null;
        Check("line of sight restored when wall removed", wallMannequin.IsVisible,
            "state=" + wallMannequin.CurrentState +
            " angle=" + wallMannequin.GetComponent<MannequinVisibilityDetector>().LastAngle.ToString("F1"));
        Vector3 observedPosition = wallMannequin.transform.position;
        yield return new WaitForSeconds(0.6f);
        Check("mannequin freezes once wall is removed",
            wallMannequin.CurrentState == MannequinAIController.MannequinState.Observed,
            "state=" + wallMannequin.CurrentState);
        Check("mannequin does not move while newly visible",
            Vector3.Distance(observedPosition, wallMannequin.transform.position) < 0.01f);

        // ------------------------------------------------------------------
        // PHASE 3: obstacle navigation (pillar on the direct path).
        // ------------------------------------------------------------------
        Destroy(wallMannequin.gameObject);
        yield return null;

        Vector3 navDirection = FlatForward();
        Vector3 startPosition = player.position + navDirection * 9f;
        MannequinAIController navMannequin = Spawn("Nav Mannequin", startPosition,
            Quaternion.LookRotation(-navDirection, Vector3.up));
        Check("nav mannequin spawned", navMannequin != null);
        if (navMannequin == null)
        {
            Finish();
            yield break;
        }

        Vector3 pillarCenter = player.position + navDirection * 5f;
        GameObject pillar = CreateBox("Test Pillar", pillarCenter + Vector3.up * 1.1f,
            Quaternion.identity, new Vector3(0.9f, 2.2f, 0.9f));
        AimAway(pillarCenter, 150f);
        yield return new WaitForSeconds(0.4f);

        float initialDistance = HorizontalDistance(navMannequin.transform.position, player.position);
        float maxLateral = 0f;
        float maxFrameStep = 0f;
        float minPillarDistance = float.PositiveInfinity;
        Vector3 lineOrigin = player.position;
        Vector3 lineDirection = (navMannequin.transform.position - player.position);
        lineDirection.y = 0f;
        lineDirection.Normalize();
        Vector3 previousPosition = navMannequin.transform.position;

        float navDeadline = Time.time + 2.4f;
        while (Time.time < navDeadline)
        {
            yield return null;
            Vector3 current = navMannequin.transform.position;
            float step = Vector3.Distance(previousPosition, current);
            if (step > maxFrameStep)
                maxFrameStep = step;
            previousPosition = current;

            Vector3 fromLine = current - lineOrigin;
            fromLine.y = 0f;
            float lateral = Vector3.Cross(lineDirection, fromLine).magnitude;
            if (lateral > maxLateral)
                maxLateral = lateral;

            Vector3 toPillar = current - pillarCenter;
            toPillar.y = 0f;
            float pillarDistance = toPillar.magnitude;
            if (pillarDistance < minPillarDistance)
                minPillarDistance = pillarDistance;
        }

        float finalDistance = HorizontalDistance(navMannequin.transform.position, player.position);
        Check("mannequin navigates around obstacle", finalDistance < initialDistance - 1.5f,
            initialDistance.ToString("F2") + " -> " + finalDistance.ToString("F2"));
        Check("mannequin deviates laterally around obstacle", maxLateral > 0.35f,
            "max lateral=" + maxLateral.ToString("F2"));
        Check("mannequin does not pass through pillar",
            minPillarDistance > 0.45f, "min pillar distance=" + minPillarDistance.ToString("F2"));
        Check("mannequin does not teleport", maxFrameStep < 0.6f,
            "max frame step=" + maxFrameStep.ToString("F3"));

        Destroy(pillar);
        if (navMannequin != null)
            Destroy(navMannequin.gameObject);

        Finish();
    }

    private void Finish()
    {
        Log("DONE");
        Debug.Log("[OTEST] DONE");
    }

    private void Log(string line)
    {
        log.AppendLine(line);
        try
        {
            File.WriteAllText(reportPath, log.ToString());
        }
        catch (Exception exception)
        {
            Debug.LogError("[OTEST] report write failed: " + exception.Message);
        }
        Debug.Log("[OTEST] " + line);
    }

    private void Check(string name, bool condition, string detail = "")
    {
        Log((condition ? "PASS" : "FAIL") + " | " + name +
            (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    private GameObject CreateBox(string name, Vector3 center, Quaternion rotation, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.position = center;
        box.transform.rotation = rotation;
        box.transform.localScale = size;
        return box;
    }

    private MannequinAIController Spawn(string name, Vector3 position, Quaternion rotation)
    {
        if (Physics.Raycast(position + Vector3.up * 3f, Vector3.down, out RaycastHit hit,
                8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            position.y = hit.point.y + 0.05f;

        GameObject instance = Instantiate(prefab, position, rotation);
        instance.name = name;
        MannequinAIController ai = instance.GetComponent<MannequinAIController>();
        if (ai != null)
            ai.SetPlayer(player);
        return ai;
    }

    private Vector3 FlatForward()
    {
        Vector3 forward = cameraComponent.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f)
            forward = player.forward;
        forward.Normalize();
        return forward;
    }

    private float YawTo(Vector3 target)
    {
        Vector3 delta = target - player.position;
        delta.y = 0f;
        return Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
    }

    private float CameraYaw()
    {
        Vector3 forward = cameraComponent.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f)
            return player.eulerAngles.y;
        return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }

    private void AimAt(Vector3 target)
    {
        RotateViewTo(YawTo(target));
    }

    private void AimAway(Vector3 target, float offset)
    {
        RotateViewTo(YawTo(target) + offset);
    }

    private void RotateViewTo(float desiredYaw)
    {
        float delta = Mathf.DeltaAngle(CameraYaw(), desiredYaw);
        if (playerBody != null)
            playerBody.rotation = Quaternion.Euler(0f, playerBody.rotation.eulerAngles.y + delta, 0f);
        else
            player.rotation = Quaternion.Euler(0f, player.eulerAngles.y + delta, 0f);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void SetHealth(float value)
    {
        if (health == null)
            return;
        System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic;
        typeof(InfestedPlayerHealth)
            .GetField("<CurrentHealth>k__BackingField", flags)?.SetValue(health, value);
        typeof(InfestedPlayerHealth)
            .GetField("<IsDead>k__BackingField", flags)?.SetValue(health, false);
        health.enabled = true;
    }
}

public static class StartMannequinOcclusionTest
{
    public static string Run()
    {
        if (!Application.isPlaying)
            return "NOT_PLAYING";
        if (UnityEngine.Object.FindFirstObjectByType<MannequinOcclusionTest>() != null)
            return "ALREADY_RUNNING";
        GameObject driver = new GameObject("Mannequin Occlusion Test Driver");
        driver.AddComponent<MannequinOcclusionTest>();
        return "STARTED";
    }
}
