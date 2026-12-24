using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Temporary play-mode test driver. It exercises the mannequin requirements and writes
/// a plain-text report next to this file. Not part of the shipped feature.
/// </summary>
public sealed class MannequinPlayModeTest : MonoBehaviour
{
    private readonly StringBuilder log = new StringBuilder();
    private string reportPath;
    private string screenshotDir;

    private Transform player;
    private Rigidbody playerBody;
    private Camera cameraComponent;
    private CameraLook cameraLook;
    private Movement movement;
    private CharacterBehaviour character;
    private PlayerInput playerInput;
    private InfestedPlayerHealth health;
    private MannequinEncounterManager manager;
    private GameObject prefab;

    private MannequinAIController mannequinA;
    private MannequinAIController mannequinB;
    private MannequinAIController mannequinC;

    private IEnumerator Start()
    {
        reportPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AgentScripts",
            "MannequinTestReport.txt"));
        screenshotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AgentScripts"));
        File.WriteAllText(reportPath, "MANNEQUIN PLAY MODE TEST\n");
        yield return null;
        yield return RunTests();
    }

    private IEnumerator RunTests()
    {
        Log("Setup: locating player and disabling unrelated enemies.");
        yield return null;

        foreach (ZombieEncounterBootstrap bootstrap in
                 FindObjectsByType<ZombieEncounterBootstrap>(FindObjectsSortMode.None))
            bootstrap.enabled = false;
        foreach (InfestedZombie zombie in FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None))
            Destroy(zombie.gameObject);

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
        cameraLook = cameraComponent.transform.GetComponentInParent<CameraLook>();
        movement = player.GetComponent<Movement>();
        character = found;
        playerInput = player.GetComponent<PlayerInput>();
        health = player.GetComponent<InfestedPlayerHealth>();
        if (health == null)
            health = FindFirstObjectByType<InfestedPlayerHealth>();
        if (health == null)
            health = player.gameObject.AddComponent<InfestedPlayerHealth>();
        manager = MannequinEncounterManager.Instance;
        prefab = Resources.Load<GameObject>("InfestedGrounds/Zombie/Prefabs/Mannequin");

        Check("player found", player != null, player != null ? player.name : "null");
        Check("camera found", cameraComponent != null);
        Check("camera look found", cameraLook != null);
        Check("movement found", movement != null);
        Check("player input found", playerInput != null);
        Check("health found", health != null);
        Check("prefab found", prefab != null);

        if (player == null || cameraComponent == null || prefab == null)
        {
            Finish();
            yield break;
        }

        SetHealth(100f);
        cameraLook.enabled = true;

        mannequinA = Spawn("Mannequin A", 12f, 0f);
        mannequinB = Spawn("Mannequin B", 30f, 180f);
        Check("mannequin A spawned", mannequinA != null);
        Check("mannequin B spawned", mannequinB != null);
        yield return new WaitForSeconds(0.6f);

        // ---------------- PHASE 1: stationary while observed ----------------
        AimAt(mannequinA.transform.position);
        yield return new WaitForSeconds(0.3f);
        float visibleDeadline = Time.time + 1.5f;
        while (!mannequinA.IsVisible && Time.time < visibleDeadline)
            yield return null;
        Check("A visible when looked at", mannequinA.IsVisible,
            "state=" + mannequinA.CurrentState + " angle=" +
            mannequinA.GetComponent<MannequinVisibilityDetector>().LastAngle.ToString("F1"));
        Vector3 observedPosition = mannequinA.transform.position;
        Quaternion observedRotation = mannequinA.transform.rotation;
        yield return new WaitForSeconds(1.0f);
        Check("A stays in Observed state", mannequinA.CurrentState == MannequinAIController.MannequinState.Observed,
            "state=" + mannequinA.CurrentState);
        Check("A does not move while observed",
            Vector3.Distance(observedPosition, mannequinA.transform.position) < 0.01f,
            "delta=" + Vector3.Distance(observedPosition, mannequinA.transform.position).ToString("F4"));
        Check("A does not rotate while observed",
            Quaternion.Angle(observedRotation, mannequinA.transform.rotation) < 0.5f,
            "angle=" + Quaternion.Angle(observedRotation, mannequinA.transform.rotation).ToString("F2"));
        Capture("mannequin_observed.png");

        // ---------------- PHASE 2: approaches when unseen ----------------
        float distanceBefore = HorizontalDistance(mannequinA.transform.position, player.position);
        AimAway(mannequinA.transform.position, 150f);
        yield return new WaitForSeconds(0.5f);
        Check("A leaves Observed when unseen",
            mannequinA.CurrentState == MannequinAIController.MannequinState.Approaching,
            "state=" + mannequinA.CurrentState + " visible=" + mannequinA.IsVisible);
        Vector3 approachStart = mannequinA.transform.position;
        yield return new WaitForSeconds(1.0f);
        float distanceAfter = HorizontalDistance(mannequinA.transform.position, player.position);
        float moved = Vector3.Distance(approachStart, mannequinA.transform.position);
        Check("A approaches while unseen", moved > 0.5f, "moved=" + moved.ToString("F2"));
        Check("A distance decreases", distanceAfter < distanceBefore - 0.5f,
            distanceBefore.ToString("F2") + " -> " + distanceAfter.ToString("F2"));
        Capture("mannequin_approaching.png");

        // ---------------- PHASE 3: freezes immediately when re-observed ----------------
        AimAt(mannequinA.transform.position);
        float reobserveDeadline = Time.time + 1.5f;
        while (!mannequinA.IsVisible && Time.time < reobserveDeadline)
            yield return null;
        Check("A visible again", mannequinA.IsVisible, "state=" + mannequinA.CurrentState);
        Vector3 frozenPosition = mannequinA.transform.position;
        Quaternion frozenRotation = mannequinA.transform.rotation;
        yield return new WaitForSeconds(0.7f);
        Check("A freezes in Observed after re-observe",
            mannequinA.CurrentState == MannequinAIController.MannequinState.Observed,
            "state=" + mannequinA.CurrentState);
        Check("A does not slide while frozen",
            Vector3.Distance(frozenPosition, mannequinA.transform.position) < 0.01f,
            "delta=" + Vector3.Distance(frozenPosition, mannequinA.transform.position).ToString("F4"));
        Check("A does not rotate while frozen",
            Quaternion.Angle(frozenRotation, mannequinA.transform.rotation) < 0.5f,
            "angle=" + Quaternion.Angle(frozenRotation, mannequinA.transform.rotation).ToString("F2"));

        // ---------------- PHASE 4: exclusive, camera-locked attack ----------------
        AimAway(mannequinA.transform.position, 150f);
        float encounterDeadline = Time.time + 8f;
        while (!manager.IsEncounterActive && Time.time < encounterDeadline)
            yield return null;
        bool encounterStarted = manager.IsEncounterActive;
        Check("encounter starts at attack distance", encounterStarted,
            "owner=" + (manager.ActiveOwner != null ? manager.ActiveOwner.name : "none") +
            " state=" + mannequinA.CurrentState);
        Check("encounter owner is A", manager.ActiveOwner == mannequinA);

        AttackCameraController lockController = AttackCameraController.ActiveLock;
        Check("camera lock acquired", lockController != null);
        Check("camera lock held by one controller",
            lockController != null && AttackCameraController.IsAnyLockActive);
        Check("mouse-look disabled during lock", cameraLook != null && !cameraLook.enabled);
        Check("movement disabled during lock", movement != null && !movement.enabled);
        Check("character actions disabled during lock", character != null && !character.enabled);
        Check("player input disabled during lock", playerInput != null && !playerInput.enabled);

        float healthBeforeAttack = health != null ? health.CurrentHealth : -1f;
        Check("player has full health before attack", Mathf.Abs(healthBeforeAttack - 100f) < 0.6f,
            healthBeforeAttack.ToString("F1"));

        if (mannequinB != null)
        {
            Check("B is suspended during A encounter", mannequinB.IsSuspended,
                "state=" + mannequinB.CurrentState);
            MannequinMovementController bMovement = mannequinB.GetComponent<MannequinMovementController>();
            Check("B movement is hard frozen", bMovement != null && bMovement.IsHardFrozen);
            Vector3 bPosition = mannequinB.transform.position;
            yield return new WaitForSeconds(0.5f);
            Check("B does not move while suspended",
                Vector3.Distance(bPosition, mannequinB.transform.position) < 0.01f,
                "delta=" + Vector3.Distance(bPosition, mannequinB.transform.position).ToString("F4"));
            Check("suspended B cannot start an encounter",
                !manager.TryBeginEncounter(mannequinB));
        }

        float damageDeadline = Time.time + 5f;
        while (mannequinA != null && !mannequinA.DamageApplied && Time.time < damageDeadline)
            yield return null;
        float healthAtDamage = health != null ? health.CurrentHealth : -1f;
        Check("attack applied damage", mannequinA != null && mannequinA.DamageApplied);
        Check("health reduced by exactly 50", Mathf.Abs((healthBeforeAttack - healthAtDamage) - 50f) < 0.6f,
            healthBeforeAttack.ToString("F1") + " -> " + healthAtDamage.ToString("F1"));

        MannequinAttackController attackController = mannequinA.GetComponent<MannequinAttackController>();
        for (int i = 0; i < 5; i++)
            attackController.ApplyAttackDamage();
        attackController.OnAttackDamageEvent();
        yield return null;
        float healthAfterRepeats = health != null ? health.CurrentHealth : -1f;
        Check("repeated damage events do not deal extra damage",
            Mathf.Abs(healthAfterRepeats - healthAtDamage) < 0.6f,
            healthAtDamage.ToString("F1") + " -> " + healthAfterRepeats.ToString("F1"));
        Capture("mannequin_attack.png");

        float endDeadline = Time.time + 8f;
        while (manager.IsEncounterActive && Time.time < endDeadline)
            yield return null;
        Check("encounter ends", !manager.IsEncounterActive);
        Check("camera lock released", AttackCameraController.ActiveLock == null);
        Check("mouse-look restored", cameraLook != null && cameraLook.enabled);
        Check("movement restored", movement != null && movement.enabled);
        Check("character actions restored", character != null && character.enabled);
        Check("player input restored", playerInput != null && playerInput.enabled);
        MannequinAnimationController animationA = mannequinA.GetComponent<MannequinAnimationController>();
        Check("attack animation played exactly once", animationA != null && animationA.AttackPlayCount == 1,
            "count=" + (animationA != null ? animationA.AttackPlayCount : -1));
        Check("mannequin B resumes after encounter", mannequinB == null || !mannequinB.IsSuspended);

        // ---------------- PHASE 5: interrupted encounter restores everything ----------------
        if (mannequinA != null)
            Destroy(mannequinA.gameObject);
        if (mannequinB != null)
            Destroy(mannequinB.gameObject);
        SetHealth(100f);
        yield return new WaitForSeconds(0.3f);

        mannequinC = Spawn("Mannequin C", 2.2f, 180f);
        Check("mannequin C spawned behind player", mannequinC != null);
        float interruptionDeadline = Time.time + 4f;
        while ((!manager.IsEncounterActive || manager.ActiveOwner != mannequinC) &&
               Time.time < interruptionDeadline)
            yield return null;
        Check("interrupted encounter started", manager.IsEncounterActive && manager.ActiveOwner == mannequinC,
            "owner=" + (manager.ActiveOwner != null ? manager.ActiveOwner.name : "none"));
        Check("interrupted encounter holds camera lock",
            AttackCameraController.ActiveLock != null && cameraLook != null && !cameraLook.enabled);
        float healthBeforeInterrupt = health != null ? health.CurrentHealth : -1f;

        if (mannequinC != null)
            Destroy(mannequinC.gameObject);
        yield return null;
        float restoreDeadline = Time.time + 3f;
        while (AttackCameraController.IsAnyLockActive && Time.time < restoreDeadline)
            yield return null;
        yield return new WaitForSeconds(0.2f);
        Check("interrupted lock is released", !AttackCameraController.IsAnyLockActive);
        Check("mouse-look restored after interruption", cameraLook != null && cameraLook.enabled);
        Check("movement restored after interruption", movement != null && movement.enabled);
        Check("character restored after interruption", character != null && character.enabled);
        Check("input restored after interruption", playerInput != null && playerInput.enabled);
        Check("manager has no owner after interruption", !manager.IsEncounterActive);
        float healthAfterInterrupt = health != null ? health.CurrentHealth : -1f;
        Check("interruption did not double-apply damage",
            Mathf.Abs(healthAfterInterrupt - healthBeforeInterrupt) < 0.6f,
            healthBeforeInterrupt.ToString("F1") + " -> " + healthAfterInterrupt.ToString("F1"));
        Capture("mannequin_restored.png");

        Finish();
    }

    private void Finish()
    {
        Log("DONE");
        Debug.Log("[MTEST] DONE");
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
            Debug.LogError("[MTEST] report write failed: " + exception.Message);
        }
        Debug.Log("[MTEST] " + line);
    }

    private void Check(string name, bool condition, string detail = "")
    {
        Log((condition ? "PASS" : "FAIL") + " | " + name +
            (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
    }

    private void Capture(string fileName)
    {
        try
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(screenshotDir, fileName));
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[MTEST] screenshot failed: " + exception.Message);
        }
    }

    private MannequinAIController Spawn(string name, float distance, float yawOffset)
    {
        if (prefab == null)
            return null;

        Vector3 forward = cameraComponent.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f)
            forward = player.forward;
        forward.Normalize();

        Vector3 direction = Quaternion.Euler(0f, yawOffset, 0f) * forward;
        Vector3 position = player.position + direction * distance;
        if (Physics.Raycast(position + Vector3.up * 5f, Vector3.down, out RaycastHit hit,
                30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            position.y = hit.point.y + 0.05f;
        else
            position.y = player.position.y + 0.05f;

        Quaternion rotation = Quaternion.LookRotation(-direction, Vector3.up);
        GameObject instance = Instantiate(prefab, position, rotation);
        instance.name = name;
        MannequinAIController ai = instance.GetComponent<MannequinAIController>();
        if (ai != null)
            ai.SetPlayer(player);
        return ai;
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
        BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(InfestedPlayerHealth)
            .GetField("<CurrentHealth>k__BackingField", flags)?.SetValue(health, value);
        typeof(InfestedPlayerHealth)
            .GetField("<IsDead>k__BackingField", flags)?.SetValue(health, false);
        health.enabled = true;
    }
}

public static class StartMannequinTest
{
    public static string Run()
    {
        if (!Application.isPlaying)
            return "NOT_PLAYING";
        if (UnityEngine.Object.FindFirstObjectByType<MannequinPlayModeTest>() != null)
            return "ALREADY_RUNNING";
        GameObject driver = new GameObject("Mannequin Test Driver");
        driver.AddComponent<MannequinPlayModeTest>();
        return "STARTED";
    }
}
