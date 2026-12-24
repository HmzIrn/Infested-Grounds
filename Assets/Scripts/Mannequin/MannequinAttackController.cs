using UnityEngine;

/// <summary>
/// Owns the scripted portion of a mannequin encounter: camera lock, attack timing,
/// a single damage application per encounter, camera shake and recovery. Damage can be
/// triggered either by normalized clip time or by an Animation Event; both are guarded
/// by the same one-shot flag so repeated events never apply extra damage.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinAttackController : MonoBehaviour
{
    public enum AttackPhase
    {
        None,
        Preparing,
        Attacking,
        Recovering
    }

    [Header("Attack")]
    [SerializeField, Min(0f)] private float damage = 50f;
    [SerializeField, Range(0f, 1f)] private float damageNormalizedTime = 0.38f;
    [SerializeField, Min(0f)] private float attackHoldDuration = 0.35f;
    [SerializeField, Min(0.05f)] private float recoveryTimeout = 3f;

    [Header("Camera")]
    [SerializeField, Min(0.05f)] private float cameraBlendDuration = 0.65f;
    [SerializeField, Min(0.05f)] private float cameraRestoreDuration = 0.85f;
    [SerializeField] private AnimationCurve cameraEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [SerializeField, Min(0f)] private float impactShakeAmplitude = 2.4f;
    [SerializeField, Min(0.01f)] private float impactShakeFrequency = 22f;
    [SerializeField, Min(0f)] private float impactShakeDuration = 0.5f;

    [Header("References")]
    [SerializeField] private MannequinAnimationController animationController;
    [SerializeField] private Transform cameraLookTarget;
    [SerializeField] private Transform attackHitbox;

    private Transform player;
    private InfestedPlayerHealth playerHealth;
    private Camera playerCamera;
    private AttackCameraController cameraController;
    private AttackPhase phase;
    private bool encounterActive;
    private bool damageApplied;
    private float attackElapsed;
    private float recoveryElapsed;

    public AttackPhase Phase => phase;
    public bool EncounterActive => encounterActive;
    public bool DamageApplied => damageApplied;
    public float Damage => damage;
    public float DamageNormalizedTime => damageNormalizedTime;
    public float CameraBlendDuration => cameraBlendDuration;
    public float CameraRestoreDuration => cameraRestoreDuration;
    public AnimationCurve CameraEase => cameraEase;
    public AttackCameraController CameraController => cameraController;
    public Transform CameraLookTarget => cameraLookTarget;
    public Transform AttackHitbox => attackHitbox;

    public void Configure(MannequinAnimationController animation, Transform lookTarget, Transform hitbox)
    {
        animationController = animation;
        cameraLookTarget = lookTarget;
        attackHitbox = hitbox;
    }

    /// <summary>
    /// Acquires the player's camera lock and prepares the encounter. Returns false when
    /// another encounter owns the camera or required references are missing.
    /// </summary>
    public bool BeginEncounter(Transform playerTransform, InfestedPlayerHealth health, Camera camera)
    {
        if (encounterActive)
            return false;
        if (playerTransform == null || health == null || camera == null || cameraLookTarget == null)
            return false;

        player = playerTransform;
        playerHealth = health;
        playerCamera = camera;

        cameraController = player.GetComponent<AttackCameraController>();
        if (cameraController == null)
            cameraController = player.gameObject.AddComponent<AttackCameraController>();

        if (!cameraController.BeginLock(this, cameraLookTarget, cameraBlendDuration, cameraEase))
            return false;

        encounterActive = true;
        phase = AttackPhase.Preparing;
        damageApplied = false;
        attackElapsed = 0f;
        recoveryElapsed = 0f;
        return true;
    }

    public void BeginAttack()
    {
        if (!encounterActive)
            return;

        phase = AttackPhase.Attacking;
        attackElapsed = 0f;
        damageApplied = false;
        if (animationController != null)
            animationController.PlayAttack();
    }

    /// <summary>Advances the attack; returns true once the clip and hold have finished.</summary>
    public bool TickAttack(float deltaTime)
    {
        if (!encounterActive)
            return false;

        attackElapsed += deltaTime;
        float clipLength = animationController != null ? animationController.AttackClipLength : 1.2f;
        if (!damageApplied && attackElapsed >= clipLength * damageNormalizedTime)
            ApplyAttackDamage();

        return attackElapsed >= clipLength + attackHoldDuration;
    }

    public void BeginRecovery()
    {
        if (!encounterActive)
            return;

        phase = AttackPhase.Recovering;
        recoveryElapsed = 0f;
        if (cameraController != null)
            cameraController.EndLock(this, cameraRestoreDuration, cameraEase);
    }

    /// <summary>Returns true once the camera has finished restoring.</summary>
    public bool TickRecovery(float deltaTime)
    {
        if (!encounterActive)
            return true;

        recoveryElapsed += deltaTime;
        bool cameraRestored = cameraController == null || !cameraController.IsLockedBy(this);
        return cameraRestored || recoveryElapsed >= recoveryTimeout;
    }

    public void FinishEncounter()
    {
        encounterActive = false;
        phase = AttackPhase.None;
        if (animationController != null)
            animationController.EndAttack();
    }

    /// <summary>
    /// Applies the encounter's damage exactly once. Safe to call repeatedly from an
    /// Animation Event, a damage window, or both.
    /// </summary>
    public void ApplyAttackDamage()
    {
        if (!encounterActive || phase != AttackPhase.Attacking || damageApplied)
            return;

        damageApplied = true;
        if (playerHealth == null || playerHealth.IsDead || player == null)
            return;

        Vector3 origin = attackHitbox != null
            ? attackHitbox.position
            : transform.position + Vector3.up * 1.3f;
        Vector3 direction = player.position - origin;

        playerHealth.TakeDamage(damage, direction);
        if (cameraController != null)
            cameraController.TriggerShake(impactShakeAmplitude, impactShakeDuration, impactShakeFrequency);
    }

    /// <summary>Animation Event hook. The same one-shot guard protects this path.</summary>
    public void OnAttackDamageEvent()
    {
        ApplyAttackDamage();
    }

    public void AbortEncounter()
    {
        if (!encounterActive && phase == AttackPhase.None)
            return;

        encounterActive = false;
        phase = AttackPhase.None;
        damageApplied = false;
        if (animationController != null)
            animationController.EndAttack();
        if (cameraController != null)
            cameraController.EndLock(this, Mathf.Min(0.3f, cameraRestoreDuration), cameraEase);
    }
}
