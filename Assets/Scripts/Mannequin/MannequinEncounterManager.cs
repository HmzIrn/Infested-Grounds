using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Global arbiter for mannequin encounters. Exactly one mannequin may own an encounter
/// at a time; every other registered mannequin is suspended (agent, animation, rotation
/// and attack evaluation) until the encounter ends. The manager also force-releases the
/// encounter if its owner is destroyed or disabled, so the player is never left locked.
/// </summary>
[DefaultExecutionOrder(-200)]
[DisallowMultipleComponent]
public sealed class MannequinEncounterManager : MonoBehaviour
{
    private static MannequinEncounterManager instance;
    private static readonly HashSet<MannequinAIController> registered =
        new HashSet<MannequinAIController>();

    private MannequinAIController activeOwner;

    public static MannequinEncounterManager Instance
    {
        get
        {
            if (instance != null)
                return instance;

            instance = FindFirstObjectByType<MannequinEncounterManager>();
            if (instance != null)
                return instance;

            GameObject managerObject = new GameObject("Mannequin Encounter Manager");
            instance = managerObject.AddComponent<MannequinEncounterManager>();
            return instance;
        }
    }

    public static int RegisteredCount => registered.Count;
    public static bool IsEncounterActiveGlobal => instance != null && instance.activeOwner != null;

    public MannequinAIController ActiveOwner => activeOwner;
    public bool IsEncounterActive => activeOwner != null;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    public static void Register(MannequinAIController mannequin)
    {
        if (mannequin != null)
            registered.Add(mannequin);
    }

    public static void Unregister(MannequinAIController mannequin)
    {
        if (mannequin == null)
            return;
        registered.Remove(mannequin);
        if (instance != null && instance.activeOwner == mannequin)
            instance.ForceRelease();
    }

    public bool TryBeginEncounter(MannequinAIController owner)
    {
        if (owner == null || activeOwner != null)
            return false;
        if (owner.IsSuspended || owner.EncounterActive)
            return false;
        if (AttackCameraController.IsAnyLockActive)
            return false;

        registered.Add(owner);
        activeOwner = owner;

        foreach (MannequinAIController mannequin in registered)
        {
            if (mannequin == null || mannequin == owner)
                continue;
            if (mannequin.isActiveAndEnabled)
                mannequin.SuspendForEncounter();
        }

        return true;
    }

    public bool EndEncounter(MannequinAIController owner)
    {
        if (owner == null || activeOwner != owner)
            return false;

        activeOwner = null;
        ResumeOthers(owner);
        return true;
    }

    public bool IsOwner(MannequinAIController mannequin)
    {
        return mannequin != null && activeOwner == mannequin;
    }

    private void Update()
    {
        if (activeOwner == null)
            return;

        if (!activeOwner.isActiveAndEnabled || !activeOwner.EncounterActive)
            ForceRelease();
    }

    private void ForceRelease()
    {
        MannequinAIController lostOwner = activeOwner;
        activeOwner = null;
        AttackCameraController.ForceRestoreActive();
        ResumeOthers(lostOwner);
        if (lostOwner != null && lostOwner.isActiveAndEnabled)
            lostOwner.HandleEncounterLostByManager();
    }

    private static void ResumeOthers(MannequinAIController owner)
    {
        foreach (MannequinAIController mannequin in registered)
        {
            if (mannequin == null || mannequin == owner)
                continue;
            if (mannequin.isActiveAndEnabled)
                mannequin.ResumeAfterEncounter();
        }
    }

    private void OnDestroy()
    {
        if (instance != this)
            return;

        AttackCameraController.ForceRestoreActive();
        activeOwner = null;
        foreach (MannequinAIController mannequin in registered)
        {
            if (mannequin != null)
                mannequin.ResumeAfterEncounter();
        }
        instance = null;
    }
}
