using System;
using System.Collections.Generic;
using InfimaGames.LowPolyShooterPack;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

/// <summary>Tracks zombie damage, drives the health HUD, and owns the player death state.</summary>
public sealed class InfestedPlayerHealth : MonoBehaviour
{
    [SerializeField, Min(1f)] private float maximumHealth = 100f;
    [SerializeField, Min(1)] private int spacePressesToEscape = 10;
    [SerializeField, Min(0.5f)] private float neckBiteDuration = 6f;
    [SerializeField, Min(0f)] private float neckBiteStartingDamage = 10f;
    [SerializeField, Min(0f)] private float neckBiteDamagePerTick = 8f;
    [SerializeField, Min(0.1f)] private float neckBiteDamageInterval = 0.85f;
    [SerializeField, Min(0f)] private float damageImpulse = 1.5f;
    [SerializeField, Min(0f)] private float vignetteMinimumIntensity = 0f;
    [SerializeField, Range(0f, 0.4f)] private float vignetteMaximumIntensity = 0.25f;
    [SerializeField, Min(0f)] private float healthRegenPerSecond = 5f;
    [SerializeField, Min(0f)] private float healthRegenDelay = 3f;
    [SerializeField, Min(0.5f)] private float deathFallDuration = 2.5f;
    [SerializeField, Min(0.1f)] private float deathFadeDuration = 1.5f;
    [SerializeField, Min(0f)] private float deathDownwardImpulse = 2f;
    [SerializeField, Min(0f)] private float armRagdollMass = 0.45f;
    [SerializeField, Min(0f)] private float deathSwayAngle = 14f;
    [SerializeField, Min(0.1f)] private float deathSwaySpeed = 4.5f;

    public float CurrentHealth { get; private set; }
    public bool IsDead { get; private set; }
    public bool IsGrappled { get; private set; }
    public float MaximumHealth => maximumHealth;
    public bool IsInvulnerable => Time.time < invulnerableUntil;
    public event Action<InfestedPlayerHealth> Died;
    public event Action<InfestedPlayerHealth> Revived;

    private InfestedZombie grappler;
    private readonly List<Behaviour> lockedBehaviours = new List<Behaviour>();
    private readonly List<bool> previousBehaviourStates = new List<bool>();
    private float escapeDeadline;
    private float nextBiteDamage;
    private float lastDamageTime = float.NegativeInfinity;
    private int escapePresses;
    private Canvas hudCanvas;
    private Image healthFill;
    private TMP_Text healthText;
    private TMP_Text deathText;
    private Image blackoutImage;
    private Material vignetteMaterial;
    private bool ragdollActive;
    private Coroutine deathSwayRoutine;
    private Coroutine deathSequenceRoutine;
    private float invulnerableUntil;

    private Behaviour[] cachedBehaviours;
    private bool[] cachedBehaviourStates;
    private Rigidbody cachedRigidbody;
    private RigidbodyConstraints cachedConstraints;
    private bool cachedIsKinematic;
    private bool cachedUseGravity;
    private float cachedMass;
    private RigidbodyInterpolation cachedInterpolation;
    private CollisionDetectionMode cachedCollisionDetection;
    private CharacterController cachedCharacterController;
    private bool cachedCharacterControllerEnabled;

    private readonly List<Rigidbody> ragdollRigidbodies = new List<Rigidbody>();
    private readonly List<Collider> ragdollColliders = new List<Collider>();
    private readonly List<Joint> ragdollJoints = new List<Joint>();
    private readonly List<Transform> ragdollBones = new List<Transform>();
    private readonly List<Vector3> ragdollBonePositions = new List<Vector3>();
    private readonly List<Quaternion> ragdollBoneRotations = new List<Quaternion>();

    private AudioSource[] fadedAudioSources;
    private float[] fadedAudioVolumes;
    private CapsuleCollider addedDeathCollider;
    private Rigidbody addedDeathBody;

    private void Awake()
    {
        CurrentHealth = maximumHealth;
        BuildHud();
        RefreshHud();
    }

    private void Update()
    {
        if (!IsDead && !IsGrappled && CurrentHealth < maximumHealth &&
            Time.time >= lastDamageTime + healthRegenDelay)
        {
            CurrentHealth = Mathf.Min(maximumHealth, CurrentHealth + healthRegenPerSecond * Time.deltaTime);
            RefreshHud();
        }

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
            Vector3 biteDirection = grappler != null ? transform.position - grappler.transform.position : -transform.forward;
            TakeDamage(neckBiteDamagePerTick, biteDirection);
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
        TakeDamage(damage, Vector3.zero);
    }

    public void TakeDamage(float damage, Vector3 hitDirection)
    {
        if (IsDead || damage <= 0f || Time.time < invulnerableUntil)
            return;

        lastDamageTime = Time.time;
        ApplyDamageImpulse(hitDirection);
        CurrentHealth = Mathf.Max(0f, CurrentHealth - damage);
        RefreshHud();
        if (CurrentHealth <= 0f)
        {
            IsDead = true;
            ActivateDeathState();
        }
    }

    private void ApplyDamageImpulse(Vector3 hitDirection)
    {
        if (damageImpulse <= 0f)
            return;

        Rigidbody body = GetComponent<Rigidbody>();
        if (body == null || body.isKinematic)
            return;

        Vector3 direction = hitDirection;
        if (direction.sqrMagnitude < 0.001f)
            direction = -transform.forward;

        direction.y = 0.12f;
        body.AddForce(direction.normalized * damageImpulse, ForceMode.Impulse);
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
        TakeDamage(neckBiteStartingDamage, transform.position - zombie.transform.position);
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

    private void ActivateDeathState()
    {
        if (ragdollActive)
            return;

        // A mannequin encounter may own the camera when the player dies. Release it
        // first so the cached behaviour states below describe the normal player.
        AttackCameraController.ForceRestoreActive();
        CapturePreDeathState();

        ragdollActive = true;
        InfestedZombie releasedBy = grappler;
        grappler = null;
        IsGrappled = false;
        SetMovementLocked(true);
        if (releasedBy != null)
            releasedBy.EndNeckBite(false);

        InfestedZombie[] zombies = FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None);
        for (int i = 0; i < zombies.Length; i++)
            if (zombies[i] != null)
                zombies[i].StopTargetingPlayer();

        CharacterController controller = GetComponent<CharacterController>();
        if (controller != null)
            controller.enabled = false;

        CapsuleCollider ragdollCollider = GetComponent<CapsuleCollider>();
        if (ragdollCollider == null)
        {
            ragdollCollider = gameObject.AddComponent<CapsuleCollider>();
            addedDeathCollider = ragdollCollider;
        }
        ragdollCollider.center = new Vector3(0f, 1f, 0f);
        ragdollCollider.height = 2f;
        ragdollCollider.radius = 0.5f;

        Behaviour[] behaviours = GetComponentsInChildren<Behaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            if (behaviours[i] != null && behaviours[i] != this &&
                !(behaviours[i] is Camera) && !(behaviours[i] is AudioListener))
                behaviours[i].enabled = false;
        }

        ActivateArmRagdoll();

        Rigidbody body = GetComponent<Rigidbody>();
        if (body == null)
        {
            body = gameObject.AddComponent<Rigidbody>();
            addedDeathBody = body;
        }
        Vector3 inheritedVelocity = body.linearVelocity;
        body.constraints = RigidbodyConstraints.None;
        body.isKinematic = false;
        body.useGravity = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.Continuous;
        body.mass = 70f;
        body.linearVelocity = inheritedVelocity;
        body.AddForce(-transform.forward * 0.2f + Vector3.down * deathDownwardImpulse, ForceMode.Impulse);
        body.AddTorque(Random.insideUnitSphere * 0.1f, ForceMode.Impulse);

        deathSwayRoutine = StartCoroutine(DeathSwayRoutine());

        if (deathText != null)
        {
            deathText.text = "PLAYER DEAD";
            deathText.gameObject.SetActive(true);
        }

        deathSequenceRoutine = StartCoroutine(DeathSequence());
        Died?.Invoke(this);
    }

    private void ActivateArmRagdoll()
    {
        ragdollBones.Clear();
        ragdollBonePositions.Clear();
        ragdollBoneRotations.Clear();
        ragdollRigidbodies.Clear();
        ragdollColliders.Clear();
        ragdollJoints.Clear();

        Transform[] bones = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < bones.Length; i++)
        {
            Transform bone = bones[i];
            string boneName = bone.name.ToLowerInvariant();
            bool isArmBone = boneName.Contains("upperarm") || boneName.Contains("lowerarm") ||
                boneName.Contains("forearm") || boneName == "hand_l" || boneName == "hand_r";
            if (!isArmBone || bone == transform)
                continue;

            ragdollBones.Add(bone);
            ragdollBonePositions.Add(bone.localPosition);
            ragdollBoneRotations.Add(bone.localRotation);

            Rigidbody limbBody = bone.GetComponent<Rigidbody>();
            if (limbBody == null)
            {
                limbBody = bone.gameObject.AddComponent<Rigidbody>();
                ragdollRigidbodies.Add(limbBody);
            }
            limbBody.mass = armRagdollMass;
            limbBody.useGravity = true;
            limbBody.interpolation = RigidbodyInterpolation.Interpolate;
            limbBody.collisionDetectionMode = CollisionDetectionMode.Continuous;
            limbBody.constraints = RigidbodyConstraints.None;

            CapsuleCollider limbCollider = bone.GetComponent<CapsuleCollider>();
            if (limbCollider == null)
            {
                limbCollider = bone.gameObject.AddComponent<CapsuleCollider>();
                ragdollColliders.Add(limbCollider);
            }
            limbCollider.direction = 1;
            limbCollider.radius = boneName.Contains("hand") ? 0.08f : 0.12f;
            limbCollider.height = boneName.Contains("hand") ? 0.2f : 0.35f;
            limbCollider.center = new Vector3(0f, limbCollider.height * 0.5f, 0f);

            Rigidbody connectedBody = FindParentRigidbody(bone, limbBody);
            if (connectedBody != null && bone.GetComponent<CharacterJoint>() == null)
            {
                CharacterJoint joint = bone.gameObject.AddComponent<CharacterJoint>();
                ragdollJoints.Add(joint);
                joint.connectedBody = connectedBody;
                joint.enableCollision = false;
                SoftJointLimit limit = joint.swing1Limit;
                limit.limit = 45f;
                joint.swing1Limit = limit;
                limit = joint.swing2Limit;
                limit.limit = 45f;
                joint.swing2Limit = limit;
                limit = joint.lowTwistLimit;
                limit.limit = -35f;
                joint.lowTwistLimit = limit;
                limit = joint.highTwistLimit;
                limit.limit = 35f;
                joint.highTwistLimit = limit;
            }

            limbBody.AddTorque(Random.insideUnitSphere * 0.08f, ForceMode.Impulse);
        }
    }

    private static Rigidbody FindParentRigidbody(Transform child, Rigidbody childBody)
    {
        Transform parent = child.parent;
        while (parent != null)
        {
            Rigidbody body = parent.GetComponent<Rigidbody>();
            if (body != null && body != childBody)
                return body;
            parent = parent.parent;
        }
        return null;
    }

    private System.Collections.IEnumerator DeathSwayRoutine()
    {
        Camera deathCamera = GetComponentInChildren<Camera>(true);
        Transform weapon = null;
        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            string childName = children[i].name.ToLowerInvariant();
            if (childName.Contains("weapon") || childName.Contains("rifle") || childName.Contains("gun"))
            {
                weapon = children[i];
                break;
            }
        }

        Quaternion cameraStart = deathCamera != null ? deathCamera.transform.localRotation : Quaternion.identity;
        Quaternion weaponStart = weapon != null ? weapon.localRotation : Quaternion.identity;
        float elapsed = 0f;
        while (ragdollActive && elapsed < deathFallDuration)
        {
            elapsed += Time.deltaTime;
            float sway = Mathf.Sin(elapsed * deathSwaySpeed) * deathSwayAngle;
            float roll = Mathf.Sin(elapsed * deathSwaySpeed * 0.63f) * deathSwayAngle * 0.55f;
            if (deathCamera != null)
                deathCamera.transform.localRotation = cameraStart * Quaternion.Euler(sway, roll, roll * 0.5f);
            if (weapon != null)
                weapon.localRotation = weaponStart * Quaternion.Euler(sway * 0.65f, roll * 0.4f, -roll);
            yield return null;
        }
    }

    private System.Collections.IEnumerator DeathSequence()
    {
        yield return new WaitForSeconds(deathFallDuration);

        AudioSource[] audioSources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        float[] startingVolumes = new float[audioSources.Length];
        for (int i = 0; i < audioSources.Length; i++)
            if (audioSources[i] != null)
                startingVolumes[i] = audioSources[i].volume;

        fadedAudioSources = audioSources;
        fadedAudioVolumes = startingVolumes;

        float elapsed = 0f;
        while (elapsed < deathFadeDuration)
        {
            elapsed += Time.deltaTime;
            float blend = Mathf.Clamp01(elapsed / deathFadeDuration);
            if (blackoutImage != null)
            {
                Color color = blackoutImage.color;
                color.a = blend;
                blackoutImage.color = color;
            }

            for (int i = 0; i < audioSources.Length; i++)
                if (audioSources[i] != null)
                    audioSources[i].volume = Mathf.Lerp(startingVolumes[i], 0f, blend);

            yield return null;
        }
    }

    private void CapturePreDeathState()
    {
        cachedBehaviours = GetComponentsInChildren<Behaviour>(true);
        cachedBehaviourStates = new bool[cachedBehaviours.Length];
        for (int i = 0; i < cachedBehaviours.Length; i++)
            cachedBehaviourStates[i] = cachedBehaviours[i] != null && cachedBehaviours[i].enabled;

        cachedRigidbody = GetComponent<Rigidbody>();
        if (cachedRigidbody != null)
        {
            cachedConstraints = cachedRigidbody.constraints;
            cachedIsKinematic = cachedRigidbody.isKinematic;
            cachedUseGravity = cachedRigidbody.useGravity;
            cachedMass = cachedRigidbody.mass;
            cachedInterpolation = cachedRigidbody.interpolation;
            cachedCollisionDetection = cachedRigidbody.collisionDetectionMode;
        }

        cachedCharacterController = GetComponent<CharacterController>();
        cachedCharacterControllerEnabled = cachedCharacterController != null &&
            cachedCharacterController.enabled;
    }

    /// <summary>
    /// Grants short damage immunity after a checkpoint respawn so the player is not
    /// immediately killed again by an enemy that was still nearby.
    /// </summary>
    public void GrantInvulnerability(float seconds)
    {
        if (seconds > 0f)
            invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + seconds);
    }

    /// <summary>
    /// Restores the player from the existing death state at a checkpoint. This does
    /// not introduce a second death flow: it reverses exactly what
    /// <see cref="ActivateDeathState"/> changed and keeps the health HUD authoritative.
    /// </summary>
    public void Respawn(Vector3 position, Quaternion rotation)
    {
        if (deathSequenceRoutine != null)
        {
            StopCoroutine(deathSequenceRoutine);
            deathSequenceRoutine = null;
        }
        if (deathSwayRoutine != null)
        {
            StopCoroutine(deathSwayRoutine);
            deathSwayRoutine = null;
        }

        RestoreFadedAudio();

        if (blackoutImage != null)
        {
            Color color = blackoutImage.color;
            color.a = 0f;
            blackoutImage.color = color;
        }
        if (deathText != null)
            deathText.gameObject.SetActive(false);

        RemoveRagdoll();
        RestoreBonePoses();
        RestoreRigidbodyState();
        RestoreCachedBehaviours();

        lockedBehaviours.Clear();
        previousBehaviourStates.Clear();
        grappler = null;
        IsGrappled = false;
        escapePresses = 0;
        ragdollActive = false;
        IsDead = false;
        CurrentHealth = maximumHealth;
        lastDamageTime = float.NegativeInfinity;

        Teleport(position, rotation);
        RefreshHud();
        Revived?.Invoke(this);
    }

    private void Teleport(Vector3 position, Quaternion rotation)
    {
        if (cachedCharacterController != null)
            cachedCharacterController.enabled = false;

        Rigidbody body = GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = rotation;
        }
        transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms();

        if (cachedCharacterController != null)
            cachedCharacterController.enabled = cachedCharacterControllerEnabled;
    }

    private void RestoreRigidbodyState()
    {
        Rigidbody body = cachedRigidbody != null ? cachedRigidbody : GetComponent<Rigidbody>();
        if (body == null)
            return;

        body.constraints = cachedConstraints;
        body.isKinematic = cachedIsKinematic;
        body.useGravity = cachedUseGravity;
        body.mass = cachedMass;
        body.interpolation = cachedInterpolation;
        body.collisionDetectionMode = cachedCollisionDetection;
    }

    private void RestoreCachedBehaviours()
    {
        if (cachedBehaviours == null || cachedBehaviourStates == null)
            return;

        for (int i = 0; i < cachedBehaviours.Length; i++)
        {
            Behaviour behaviour = cachedBehaviours[i];
            if (behaviour == null || behaviour == this)
                continue;
            behaviour.enabled = cachedBehaviourStates[i];
        }

        enabled = true;
    }

    private void RestoreBonePoses()
    {
        for (int i = 0; i < ragdollBones.Count; i++)
        {
            Transform bone = ragdollBones[i];
            if (bone == null)
                continue;
            bone.localPosition = ragdollBonePositions[i];
            bone.localRotation = ragdollBoneRotations[i];
        }
    }

    private void RemoveRagdoll()
    {
        for (int i = 0; i < ragdollJoints.Count; i++)
        {
            Joint joint = ragdollJoints[i];
            if (joint == null)
                continue;
            joint.connectedBody = null;
            Destroy(joint);
        }
        for (int i = 0; i < ragdollRigidbodies.Count; i++)
        {
            Rigidbody body = ragdollRigidbodies[i];
            if (body == null)
                continue;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.detectCollisions = false;
            Destroy(body);
        }
        for (int i = 0; i < ragdollColliders.Count; i++)
        {
            Collider collider = ragdollColliders[i];
            if (collider == null)
                continue;
            collider.enabled = false;
            Destroy(collider);
        }

        ragdollJoints.Clear();
        ragdollRigidbodies.Clear();
        ragdollColliders.Clear();
        ragdollBones.Clear();
        ragdollBonePositions.Clear();
        ragdollBoneRotations.Clear();

        if (addedDeathCollider != null)
        {
            addedDeathCollider.enabled = false;
            Destroy(addedDeathCollider);
            addedDeathCollider = null;
        }
        if (addedDeathBody != null)
        {
            addedDeathBody.isKinematic = true;
            addedDeathBody.detectCollisions = false;
            Destroy(addedDeathBody);
            addedDeathBody = null;
        }
    }

    private void RestoreFadedAudio()
    {
        if (fadedAudioSources == null || fadedAudioVolumes == null)
            return;

        for (int i = 0; i < fadedAudioSources.Length; i++)
            if (fadedAudioSources[i] != null && i < fadedAudioVolumes.Length)
                fadedAudioSources[i].volume = fadedAudioVolumes[i];

        fadedAudioSources = null;
        fadedAudioVolumes = null;
    }

    private void BuildHud()
    {
        GameObject canvasObject = new GameObject("Player Health Canvas");
        hudCanvas = canvasObject.AddComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 100;
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasObject.AddComponent<GraphicRaycaster>();

        Image vignette = CreateImage("Blood Vignette", canvasObject.transform, new Color(1f, 0f, 0f, 1f));
        Stretch(vignette.rectTransform);
        vignetteMaterial = new Material(Shader.Find("UI/BleedVignette"));
        vignette.material = vignetteMaterial;
        vignette.raycastTarget = false;

        Image panel = CreateImage("Health Panel", canvasObject.transform, new Color(0.02f, 0.02f, 0.02f, 0.78f));
        RectTransform panelRect = panel.rectTransform;
        panelRect.anchorMin = new Vector2(1f, 0f);
        panelRect.anchorMax = new Vector2(1f, 0f);
        panelRect.pivot = new Vector2(1f, 0f);
        panelRect.anchoredPosition = new Vector2(-32f, 32f);
        panelRect.sizeDelta = new Vector2(320f, 72f);
        panel.raycastTarget = false;

        Image fillBackground = CreateImage("Health Background", panel.transform, new Color(0.12f, 0.01f, 0.01f, 1f));
        RectTransform bgRect = fillBackground.rectTransform;
        bgRect.anchorMin = new Vector2(0f, 0f);
        bgRect.anchorMax = new Vector2(1f, 0f);
        bgRect.pivot = new Vector2(0.5f, 0f);
        bgRect.offsetMin = new Vector2(16f, 14f);
        bgRect.offsetMax = new Vector2(-16f, 30f);
        fillBackground.raycastTarget = false;

        healthFill = CreateImage("Health Fill", fillBackground.transform, new Color(0.8f, 0.03f, 0.02f, 1f));
        healthFill.type = Image.Type.Filled;
        healthFill.fillMethod = Image.FillMethod.Horizontal;
        healthFill.fillOrigin = 0;
        Stretch(healthFill.rectTransform);
        healthFill.rectTransform.offsetMin = Vector2.zero;
        healthFill.rectTransform.offsetMax = Vector2.zero;
        healthFill.raycastTarget = false;

        healthText = CreateText("Health Text", panel.transform, 24, TextAlignmentOptions.Left);
        RectTransform healthTextRect = healthText.rectTransform;
        healthTextRect.anchorMin = new Vector2(0f, 1f);
        healthTextRect.anchorMax = new Vector2(1f, 1f);
        healthTextRect.pivot = new Vector2(0.5f, 1f);
        healthTextRect.offsetMin = new Vector2(16f, -42f);
        healthTextRect.offsetMax = new Vector2(-16f, -8f);

        blackoutImage = CreateImage("Death Blackout", canvasObject.transform, new Color(0f, 0f, 0f, 0f));
        Stretch(blackoutImage.rectTransform);
        blackoutImage.raycastTarget = false;

        deathText = CreateText("Death Text", canvasObject.transform, 56, TextAlignmentOptions.Center);
        Stretch(deathText.rectTransform);
        deathText.gameObject.SetActive(false);
        DontDestroyOnLoad(canvasObject);
    }

    private void RefreshHud()
    {
        float health01 = maximumHealth <= 0f ? 0f : CurrentHealth / maximumHealth;
        if (healthFill != null)
            healthFill.fillAmount = health01;
        if (healthText != null)
            healthText.text = $"HEALTH  {Mathf.CeilToInt(CurrentHealth)} / {Mathf.CeilToInt(maximumHealth)}";
        if (vignetteMaterial != null)
            vignetteMaterial.SetFloat("_Intensity", Mathf.Lerp(vignetteMinimumIntensity, vignetteMaximumIntensity, 1f - health01));
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        image.color = color;
        return image;
    }

    private static TMP_Text CreateText(string name, Transform parent, float size, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.alignment = alignment;
        text.color = Color.white;
        text.outlineWidth = 0.2f;
        text.raycastTarget = false;
        return text;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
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
