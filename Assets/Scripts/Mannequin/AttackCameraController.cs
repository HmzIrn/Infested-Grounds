using InfimaGames.LowPolyShooterPack;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Takes exclusive control of the player camera for a scripted mannequin encounter.
/// Normal mouse-look, movement and player input are disabled (not the player or camera
/// GameObject), the camera is smoothly aimed at a target, optional shake is applied,
/// and everything is restored smoothly afterwards. Only one instance can hold the lock.
/// </summary>
[DisallowMultipleComponent]
public sealed class AttackCameraController : MonoBehaviour
{
    public enum LockPhase
    {
        None,
        BlendingIn,
        Holding,
        Restoring
    }

    [Header("Camera")]
    [SerializeField, Min(0.05f)] private float followSpeed = 9f;

    private Camera targetCamera;
    private Transform cameraTransform;
    private Transform cameraParent;
    private CameraLook cameraLook;
    private Movement movement;
    private CharacterBehaviour character;
    private PlayerInput playerInput;
    private Rigidbody body;

    private bool hasCameraLook;
    private bool hasMovement;
    private bool hasCharacter;
    private bool hasInput;
    private bool cameraLookWasEnabled;
    private bool movementWasEnabled;
    private bool characterWasEnabled;
    private bool inputWasEnabled;

    private Quaternion capturedLocalRotation;
    private Quaternion capturedWorldRotation;
    private Quaternion restoreStartWorld;
    private Quaternion baseWorldRotation;
    private Transform lookTarget;

    private object lockOwner;
    private LockPhase phase;
    private float phaseTime;
    private float blendDuration;
    private float restoreDuration;
    private AnimationCurve easing;

    private float shakeAmplitude;
    private float shakeFrequency = 20f;
    private float shakeEndTime;
    private float shakeDuration;

    private static AttackCameraController activeLock;

    public static AttackCameraController ActiveLock => activeLock;
    public static bool IsAnyLockActive => activeLock != null && activeLock.lockOwner != null;

    public bool IsLocked => lockOwner != null;
    public LockPhase Phase => phase;
    public object LockOwner => lockOwner;
    public Transform LookTarget => lookTarget;

    private void Awake()
    {
        CacheCamera();
        CachePlayerComponents();
    }

    private void CacheCamera()
    {
        if (targetCamera == null)
            targetCamera = GetComponentInChildren<Camera>();
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera != null)
        {
            cameraTransform = targetCamera.transform;
            cameraParent = cameraTransform.parent;
        }
    }

    private void CachePlayerComponents()
    {
        if (cameraTransform != null)
        {
            cameraLook = cameraTransform.GetComponentInParent<CameraLook>();
            if (cameraLook == null)
                cameraLook = GetComponentInChildren<CameraLook>(true);
        }

        movement = GetComponent<Movement>();
        if (movement == null)
            movement = GetComponentInChildren<Movement>(true);

        character = GetComponent<CharacterBehaviour>();
        if (character == null)
            character = GetComponentInChildren<CharacterBehaviour>(true);

        playerInput = GetComponent<PlayerInput>();
        if (playerInput == null)
            playerInput = GetComponentInChildren<PlayerInput>(true);

        body = GetComponent<Rigidbody>();
        if (body == null)
            body = GetComponentInParent<Rigidbody>();
    }

    /// <summary>
    /// Attempts to acquire the single camera lock. Returns false if another encounter
    /// (or another controller) already owns it.
    /// </summary>
    public bool BeginLock(object owner, Transform lookAt, float blend, AnimationCurve curve,
        float initialShakeAmplitude = 0f, float initialShakeFrequency = 20f,
        float initialShakeDuration = 0f)
    {
        if (lockOwner != null)
            return ReferenceEquals(lockOwner, owner);

        if (activeLock != null && activeLock != this)
            return false;

        CacheCamera();
        CachePlayerComponents();
        if (cameraTransform == null || lookAt == null)
            return false;

        lockOwner = owner;
        lookTarget = lookAt;
        blendDuration = Mathf.Max(0.05f, blend);
        restoreDuration = 0.5f;
        easing = curve != null ? curve : AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        phase = LockPhase.BlendingIn;
        phaseTime = 0f;

        capturedLocalRotation = cameraTransform.localRotation;
        capturedWorldRotation = cameraTransform.rotation;
        baseWorldRotation = capturedWorldRotation;

        hasCameraLook = cameraLook != null;
        hasMovement = movement != null;
        hasCharacter = character != null;
        hasInput = playerInput != null;

        if (hasCameraLook)
        {
            cameraLookWasEnabled = cameraLook.enabled;
            cameraLook.enabled = false;
        }
        if (hasMovement)
        {
            movementWasEnabled = movement.enabled;
            movement.enabled = false;
        }
        if (hasCharacter)
        {
            characterWasEnabled = character.enabled;
            character.enabled = false;
        }
        if (hasInput)
        {
            inputWasEnabled = playerInput.enabled;
            playerInput.enabled = false;
        }

        if (body != null)
        {
            Vector3 velocity = body.linearVelocity;
            body.linearVelocity = new Vector3(0f, velocity.y, 0f);
            body.angularVelocity = Vector3.zero;
        }

        shakeAmplitude = Mathf.Max(0f, initialShakeAmplitude);
        shakeFrequency = Mathf.Max(0.01f, initialShakeFrequency);
        shakeDuration = Mathf.Max(0.01f, initialShakeDuration);
        shakeEndTime = Time.unscaledTime + shakeDuration;

        activeLock = this;
        return true;
    }

    public void TriggerShake(float amplitude, float duration, float frequency = -1f)
    {
        shakeAmplitude = Mathf.Max(0f, amplitude);
        shakeDuration = Mathf.Max(0.01f, duration);
        shakeEndTime = Time.unscaledTime + shakeDuration;
        if (frequency > 0f)
            shakeFrequency = frequency;
    }

    public void EndLock(object owner, float restore, AnimationCurve curve)
    {
        if (!ReferenceEquals(lockOwner, owner))
            return;
        if (phase == LockPhase.Restoring)
            return;

        restoreDuration = Mathf.Max(0.05f, restore);
        easing = curve != null ? curve : AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        restoreStartWorld = cameraTransform != null ? cameraTransform.rotation : capturedWorldRotation;
        phase = LockPhase.Restoring;
        phaseTime = 0f;
    }

    public bool IsLockedBy(object owner)
    {
        return ReferenceEquals(lockOwner, owner) && phase != LockPhase.None;
    }

    public void ForceRestore()
    {
        if (lockOwner == null && phase == LockPhase.None)
            return;

        if (cameraTransform != null)
            cameraTransform.localRotation = capturedLocalRotation;

        RestorePlayerComponents();
        lockOwner = null;
        lookTarget = null;
        phase = LockPhase.None;
        phaseTime = 0f;
        shakeEndTime = 0f;
        if (activeLock == this)
            activeLock = null;
    }

    private void RestorePlayerComponents()
    {
        if (hasCameraLook && cameraLook != null)
            cameraLook.enabled = cameraLookWasEnabled;
        if (hasMovement && movement != null)
            movement.enabled = movementWasEnabled;
        if (hasCharacter && character != null)
            character.enabled = characterWasEnabled;
        if (hasInput && playerInput != null)
            playerInput.enabled = inputWasEnabled;
        hasCameraLook = false;
        hasMovement = false;
        hasCharacter = false;
        hasInput = false;
    }

    private void LateUpdate()
    {
        if (lockOwner == null || cameraTransform == null)
        {
            if (lockOwner != null)
                ForceRestore();
            return;
        }

        float dt = Time.deltaTime;
        if (phase == LockPhase.BlendingIn)
        {
            phaseTime += dt;
            float t = Mathf.Clamp01(phaseTime / blendDuration);
            Quaternion desired = LookAtTarget();
            baseWorldRotation = Quaternion.Slerp(capturedWorldRotation, desired, EvaluateEase(t));
            ApplyCamera(baseWorldRotation, Time.unscaledTime);
            if (t >= 1f)
            {
                phase = LockPhase.Holding;
                phaseTime = 0f;
            }
        }
        else if (phase == LockPhase.Holding)
        {
            Quaternion desired = LookAtTarget();
            float follow = 1f - Mathf.Exp(-followSpeed * dt);
            baseWorldRotation = Quaternion.Slerp(baseWorldRotation, desired, follow);
            ApplyCamera(baseWorldRotation, Time.unscaledTime);
        }
        else if (phase == LockPhase.Restoring)
        {
            phaseTime += dt;
            float t = Mathf.Clamp01(phaseTime / restoreDuration);
            Quaternion targetWorld = cameraParent != null
                ? cameraParent.rotation * capturedLocalRotation
                : capturedWorldRotation;
            baseWorldRotation = Quaternion.Slerp(restoreStartWorld, targetWorld, EvaluateEase(t));
            ApplyCamera(baseWorldRotation, 0f);
            if (t >= 1f)
            {
                cameraTransform.localRotation = capturedLocalRotation;
                RestorePlayerComponents();
                lockOwner = null;
                lookTarget = null;
                phase = LockPhase.None;
                if (activeLock == this)
                    activeLock = null;
            }
        }
    }

    private Quaternion LookAtTarget()
    {
        if (lookTarget == null)
            return baseWorldRotation;
        Vector3 direction = lookTarget.position - cameraTransform.position;
        if (direction.sqrMagnitude < 0.0001f)
            return baseWorldRotation;
        return Quaternion.LookRotation(direction.normalized, Vector3.up);
    }

    private void ApplyCamera(Quaternion worldRotation, float shakeTime)
    {
        Quaternion shake = Quaternion.identity;
        if (shakeEndTime > Time.unscaledTime && shakeAmplitude > 0f)
        {
            float remaining = shakeEndTime - Time.unscaledTime;
            float fade = Mathf.Clamp01(remaining / Mathf.Max(0.01f, shakeDuration));
            float x = (Mathf.PerlinNoise(shakeTime * shakeFrequency, 0.17f) * 2f - 1f) * shakeAmplitude * fade;
            float y = (Mathf.PerlinNoise(0.31f, shakeTime * shakeFrequency) * 2f - 1f) * shakeAmplitude * fade;
            float z = (Mathf.PerlinNoise(shakeTime * shakeFrequency, shakeTime * shakeFrequency) * 2f - 1f) *
                shakeAmplitude * 0.45f * fade;
            shake = Quaternion.Euler(x, y, z);
        }
        cameraTransform.rotation = worldRotation * shake;
    }

    private float EvaluateEase(float t)
    {
        if (easing == null || easing.length == 0)
            return Mathf.SmoothStep(0f, 1f, t);
        return Mathf.Clamp01(easing.Evaluate(t));
    }

    private void OnDisable()
    {
        if (lockOwner != null)
            ForceRestore();
    }

    private void OnDestroy()
    {
        if (lockOwner != null)
            ForceRestore();
    }

    public static void ForceRestoreActive()
    {
        if (activeLock != null)
            activeLock.ForceRestore();
    }
}
