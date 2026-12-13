using UnityEngine;

/// <summary>
/// Small wrapper around the mannequin Animator. The Animator is intentionally driven
/// with Generic (path-bound) clips so the mannequin can play the supplied
/// "Drunk Walking" clip without any zombie-specific animation. Root motion is disabled;
/// all movement is owned by the AI/movement components.
/// </summary>
[DisallowMultipleComponent]
public sealed class MannequinAnimationController : MonoBehaviour
{
    [Header("Animator")]
    [SerializeField] private Animator animator;
    [SerializeField] private string idleState = "Idle";
    [SerializeField] private string walkState = "Walk";
    [SerializeField] private string attackState = "Attack";
    [SerializeField, Min(0f)] private float crossFade = 0.15f;

    [Header("Clips")]
    [SerializeField] private AnimationClip idleClip;
    [SerializeField] private AnimationClip walkClip;
    [SerializeField] private AnimationClip attackClip;

    private bool attacking;
    private bool paused;
    private string currentLocomotionState;
    private int attackPlayCount;

    public Animator Animator => animator;
    public AnimationClip IdleClip => idleClip;
    public AnimationClip WalkClip => walkClip;
    public AnimationClip AttackClip => attackClip;
    public float AttackClipLength => attackClip != null ? Mathf.Max(0.1f, attackClip.length) : 1.2f;
    public bool IsAttacking => attacking;
    public bool IsPaused => paused;
    public int AttackPlayCount => attackPlayCount;

    private void Awake()
    {
        Initialize();
    }

    public void Initialize()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.applyRootMotion = false;
            // The mannequin model is imported as Humanoid, but its clips and the
            // supplied "Drunk Walking" clip are Generic. Clearing the avatar puts the
            // Animator in generic/path-bound mode so those clips bind correctly.
            if (animator.avatar != null)
                animator.avatar = null;
            animator.speed = paused ? 0f : 1f;
        }
    }

    public void SetLocomotion(bool moving)
    {
        if (animator == null || attacking)
            return;

        string targetState = moving ? walkState : idleState;
        if (currentLocomotionState != targetState)
        {
            currentLocomotionState = targetState;
            animator.CrossFadeInFixedTime(targetState, crossFade);
        }
        ApplyPause();
    }

    public void PlayAttack()
    {
        if (animator == null)
            return;

        attacking = true;
        paused = false;
        currentLocomotionState = null;
        animator.speed = 1f;
        animator.Play(attackState, 0, 0f);
        attackPlayCount++;
    }

    public void EndAttack()
    {
        if (!attacking)
            return;
        attacking = false;
        currentLocomotionState = null;
        SetLocomotion(false);
    }

    public void SetPaused(bool value)
    {
        paused = value;
        ApplyPause();
    }

    private void ApplyPause()
    {
        if (animator == null)
            return;
        animator.speed = paused ? 0f : 1f;
    }
}
