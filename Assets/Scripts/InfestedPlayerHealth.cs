using System.Collections.Generic;
using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Tracks zombie damage without adding an on-screen health bar.</summary>
public sealed class InfestedPlayerHealth : MonoBehaviour
{
    [SerializeField, Min(1f)] private float maximumHealth = 100f;
    [SerializeField, Min(1)] private int spacePressesToEscape = 10;
    [SerializeField, Min(0.5f)] private float neckBiteDuration = 6f;
    [SerializeField, Min(0f)] private float neckBiteStartingDamage = 10f;
    [SerializeField, Min(0f)] private float neckBiteDamagePerTick = 8f;
    [SerializeField, Min(0.1f)] private float neckBiteDamageInterval = 0.85f;

    public float CurrentHealth { get; private set; }
    public bool IsDead { get; private set; }
    public bool IsGrappled { get; private set; }

    private InfestedZombie grappler;
    private readonly List<Behaviour> lockedBehaviours = new List<Behaviour>();
    private readonly List<bool> previousBehaviourStates = new List<bool>();
    private float escapeDeadline;
    private float nextBiteDamage;
    private int escapePresses;

    private void Awake()
    {
        CurrentHealth = maximumHealth;
    }

    private void Update()
    {
        if (!IsGrappled)
            return;

        if (grappler == null || IsDead)
        {
            EndNeckBite(false);
            return;
        }

        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            escapePresses++;
            if (escapePresses >= spacePressesToEscape)
            {
                EndNeckBite(true);
                return;
            }
        }

        if (Time.time >= nextBiteDamage)
        {
            nextBiteDamage = Time.time + neckBiteDamageInterval;
            TakeDamage(neckBiteDamagePerTick);
            if (IsDead)
            {
                EndNeckBite(false);
                return;
            }
        }

        if (Time.time >= escapeDeadline)
            EndNeckBite(false);
    }

    public void TakeDamage(float damage)
    {
        if (IsDead || damage <= 0f)
            return;

        CurrentHealth = Mathf.Max(0f, CurrentHealth - damage);
        if (CurrentHealth <= 0f)
        {
            IsDead = true;
            Debug.Log("Player health reached zero.", this);
        }
    }

    public bool TryStartNeckBite(InfestedZombie zombie)
    {
        if (IsDead || IsGrappled || zombie == null)
            return false;

        grappler = zombie;
        IsGrappled = true;
        escapePresses = 0;
        escapeDeadline = Time.time + neckBiteDuration;
        nextBiteDamage = Time.time + neckBiteDamageInterval;
        SetMovementLocked(true);
        TakeDamage(neckBiteStartingDamage);
        if (IsDead)
        {
            EndNeckBite(false);
            return false;
        }
        return true;
    }

    private void EndNeckBite(bool escaped)
    {
        if (!IsGrappled)
            return;

        InfestedZombie releasedBy = grappler;
        grappler = null;
        IsGrappled = false;
        SetMovementLocked(false);
        if (releasedBy != null)
            releasedBy.EndNeckBite(escaped);
    }

    private void SetMovementLocked(bool locked)
    {
        if (locked)
        {
            CharController_Motor motor = GetComponent<CharController_Motor>();
            if (motor == null)
                motor = GetComponentInChildren<CharController_Motor>(true);
            CharacterBehaviour character = GetComponent<CharacterBehaviour>();
            if (character == null)
                character = GetComponentInChildren<CharacterBehaviour>(true);

            if (motor != null)
                LockBehaviour(motor);
            if (character != null)
                LockBehaviour(character);
        }
        else
        {
            for (int i = 0; i < lockedBehaviours.Count; i++)
                if (lockedBehaviours[i] != null)
                    lockedBehaviours[i].enabled = previousBehaviourStates[i];
            lockedBehaviours.Clear();
            previousBehaviourStates.Clear();
        }
    }

    private void LockBehaviour(Behaviour behaviour)
    {
        lockedBehaviours.Add(behaviour);
        previousBehaviourStates.Add(behaviour.enabled);
        behaviour.enabled = false;
    }

    private void OnGUI()
    {
        if (!IsGrappled)
            return;

        const float width = 360f;
        const float height = 70f;
        Rect panel = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.72f, width, height);
        GUI.Box(panel, $"NECK BITE!  Smash SPACE to break free  {escapePresses}/{spacePressesToEscape}");
    }
}
