using System.Collections.Generic;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Controls zombie awareness, pursuit, attacks, and hidden health.</summary>
[RequireComponent(typeof(CapsuleCollider))]
public sealed class InfestedZombie : MonoBehaviour
{
    private static readonly string[] TexturePaths =
    {
        "InfestedGrounds/Zombie/Models/Walker.fbm/Zombi_Body_diffuse",
        "InfestedGrounds/Zombie/Models/Walker.fbm/Zombi_Top_diffuse",
        "InfestedGrounds/Zombie/Models/Walker.fbm/Zombi_Bottom_diffuse"
    };
    private static readonly string[] MaterialNames = { "Body", "Tops", "Bottoms" };
    private const string GrowlResourcePath = "InfestedGrounds/Zombie/DeepRattle";
    private const string Pack1Path = "InfestedGrounds/Zombie/Animations/Pack1";
    private const string Pack2Path = "InfestedGrounds/Zombie/Animations/Pack2";
    private static Material[] zombieMaterials;
    private static AudioClip growlClip;
    private static readonly Dictionary<string, AnimationClip> clipAssetCache = new Dictionary<string, AnimationClip>();
    private static float nextGlobalNeckBiteTime;
    [Header("Combat")]
    [SerializeField, Min(1f)] private float maximumHealth = 100f;
    [SerializeField, Min(1f)] private float damagePerBullet = 15f;
    [SerializeField, Min(0.5f)] private float awarenessRange = 28f;
    [SerializeField, Min(0.5f)] private float attackRange = 1.7f;
    [SerializeField, Min(0.1f)] private float attackInterval = 1.1f;
    [SerializeField, Min(0f)] private float attackDamage = 10f;
    [SerializeField, Min(0.1f)] private float chaseSpeed = 2.8f;
    [SerializeField, Range(0f, 1f)] private float neckBiteChancePerAttack = 0.05f;

    [Header("Hit Recoil")]
    [SerializeField, Min(0f)] private float hitRecoilImpulse = 0.025f;
    [SerializeField, Min(0.1f)] private float hitRecoilDuration = 0.12f;
    [SerializeField, Min(0.1f)] private float hitRecoilMass = 70f;
    [SerializeField, Min(0f)] private float hitRecoilDamping = 12f;

    [Header("Death and Hit VFX")]
    [SerializeField] private bool spawnDeathFlames = true;
    [SerializeField] private bool spawnBloodOnHit = true;
    [SerializeField, Min(0.1f)] private float deathFlameDuration = 1.2f;
    [SerializeField, Min(0.1f)] private float deathFlameSize = 1.2f;
    [SerializeField, Range(1, 24)] private int bloodParticleCount = 8;

    private Transform player;
    private Animator animator;
    private NavMeshAgent agent;
    private CapsuleCollider bodyCollider;
    private Rigidbody corpseRigidbody;
    private Coroutine hitRecoilRoutine;
    private InfestedPlayerHealth playerHealth;
    private AudioSource growlSource;
    private float health;
    private float nextAttackTime;
    private float nextPathUpdate;
    private bool dead;
    private int currentAnimation;
    private float deathTime;
    private float corpseLifetime;
    private bool simulationActive = true;
    private float nextGrowlTime;
    private float specialAnimationUntil;
    private bool hasScreamed;
    private string temporaryState;
    private AnimationClip neckBiteClip;
    private AnimationClip screamClip;
    private AnimatorOverrideController overrideController;
    private List<KeyValuePair<AnimationClip, AnimationClip>> animationOverrides;
    private Dictionary<string, AnimationClip> defaultStateClips;
    private bool neckBiting;

    public float DamagePerBullet => damagePerBullet;
    public bool IsDead => dead;
    public float DeadForSeconds => dead ? Time.time - deathTime : 0f;
    public float CorpseLifetime => corpseLifetime;

    public void Initialize(Transform playerTransform, float healthOverride = 0f)
    {
        player = playerTransform;
        playerHealth = player != null ? player.GetComponent<InfestedPlayerHealth>() : null;
        if (healthOverride > 0f)
        {
            maximumHealth = healthOverride;
            health = maximumHealth;
        }
    }

    private void Awake()
    {
        health = maximumHealth;
        corpseLifetime = Random.Range(3f, 5f);
        if (gameObject.name == "Zombie" ||
            gameObject.name.StartsWith("Walker", System.StringComparison.OrdinalIgnoreCase))
            ApplyZombieMaterials();
        animator = GetComponentInChildren<Animator>();
        bodyCollider = GetComponent<CapsuleCollider>();
        bodyCollider.center = new Vector3(0f, 0.9f, 0f);
        bodyCollider.height = 1.8f;
        bodyCollider.radius = 0.38f;
        if (growlClip == null)
            growlClip = Resources.Load<AudioClip>(GrowlResourcePath);
        if (growlClip != null)
        {
            growlSource = gameObject.AddComponent<AudioSource>();
            growlSource.clip = growlClip;
            growlSource.playOnAwake = false;
            growlSource.loop = false;
            growlSource.spatialBlend = 1f;
            growlSource.minDistance = 4f;
            growlSource.maxDistance = 32f;
            growlSource.volume = 0.7f;
            nextGrowlTime = Time.time + Random.Range(1.5f, 4f);
        }

        if (NavMesh.SamplePosition(transform.position, out NavMeshHit navHit, 2f, NavMesh.AllAreas))
        {
            agent = GetComponent<NavMeshAgent>();
            if (agent == null)
                agent = gameObject.AddComponent<NavMeshAgent>();

            agent.speed = chaseSpeed;
            agent.acceleration = 12f;
            agent.angularSpeed = 540f;
            agent.stoppingDistance = attackRange * 0.8f;
            agent.updateRotation = false;
            agent.updatePosition = true;
            agent.height = 1.8f;
            agent.radius = 0.38f;
            agent.Warp(navHit.position);
        }

        if (animator != null)
        {
            RuntimeAnimatorController controller = Resources.Load<RuntimeAnimatorController>("InfestedGrounds/Zombie/Animations/Zombie");
            if (controller != null)
            {
                overrideController = new AnimatorOverrideController(controller);
                animator.runtimeAnimatorController = overrideController;
                ConfigureAnimationDiversity();
            }
            animator.applyRootMotion = false;
            if (animator.layerCount > 0)
                animator.SetLayerWeight(0, 1f);
        }
    }

    private void ApplyZombieMaterials()
    {
        if (zombieMaterials == null)
        {
            Material[] loadedMaterials = new Material[TexturePaths.Length];
            for (int i = 0; i < TexturePaths.Length; i++)
            {
                Texture2D texture = Resources.Load<Texture2D>(TexturePaths[i]);
                if (texture == null)
                {
                    Debug.LogError($"Zombie diffuse texture missing: Resources/{TexturePaths[i]}.png");
                    return;
                }

                Shader shader = Shader.Find("Standard");
                if (shader == null)
                {
                    Debug.LogError("Standard shader missing; cannot restore zombie textures.");
                    return;
                }

                loadedMaterials[i] = new Material(shader)
                {
                    name = $"Zombie {MaterialNames[i]} Runtime Material"
                };
                loadedMaterials[i].SetTexture("_MainTex", texture);
                loadedMaterials[i].SetFloat("_Glossiness", 0.12f);
            }
            zombieMaterials = loadedMaterials;
        }

        foreach (Renderer modelRenderer in GetComponentsInChildren<Renderer>(true))
        {
            Material[] original = modelRenderer.sharedMaterials;
            Material[] restored = new Material[original.Length];
            for (int slot = 0; slot < restored.Length; slot++)
            {
                string sourceName = original[slot] != null ? original[slot].name : modelRenderer.name;
                int materialIndex = sourceName.IndexOf("top", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 1 :
                    sourceName.IndexOf("bottom", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 2 :
                    restored.Length == 3 ? slot : 0;
                restored[slot] = zombieMaterials[materialIndex];
            }
            modelRenderer.sharedMaterials = restored;
        }
    }

    private void Start()
    {
        if (player != null)
            playerHealth = player.GetComponent<InfestedPlayerHealth>();
        Play("Z_Idle", true);
        if (animator != null)
            animator.Update(0f);

    }

    private void Update()
    {
        if (dead || !simulationActive || player == null)
            return;

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;

        if (distance <= 24f && growlSource != null && Time.time >= nextGrowlTime)
        {
            growlSource.Play();
            nextGrowlTime = Time.time + Random.Range(8f, 15f);
        }

        if (specialAnimationUntil > 0f)
        {
            if (Time.time < specialAnimationUntil)
            {
                StopMoving();
                return;
            }
            EndTemporaryAnimation();
        }

        if (neckBiting)
        {
            StopMoving();
            return;
        }

        if (!hasScreamed && distance <= awarenessRange && screamClip != null)
        {
            hasScreamed = true;
            Face(toPlayer);
            StartTemporaryAnimation("Z_Idle", screamClip);
            StopMoving();
            return;
        }

        if (distance <= attackRange)
        {
            StopMoving();
            Face(toPlayer);
            Play("Z_Attack");
            if (Time.time >= nextAttackTime)
            {
                nextAttackTime = Time.time + attackInterval;
                if (Time.time >= nextGlobalNeckBiteTime && neckBiteClip != null && playerHealth != null &&
                    Random.value < neckBiteChancePerAttack && playerHealth.TryStartNeckBite(this))
                {
                    nextGlobalNeckBiteTime = Time.time + 45f;
                    neckBiting = true;
                    StartTemporaryAnimation("Z_Attack", neckBiteClip);
                    return;
                }
                Play("Z_Attack", true);
                if (playerHealth != null)
                    playerHealth.TakeDamage(attackDamage);
            }
            return;
        }

        if (distance <= awarenessRange)
        {
            Play("Z_Run_InPlace");
            if (agent != null && agent.enabled && agent.isOnNavMesh)
            {
                if (Time.time >= nextPathUpdate)
                {
                    nextPathUpdate = Time.time + 0.2f;
                    agent.SetDestination(player.position);
                }
            }
            else
            {
                MoveWithoutNavMesh(toPlayer.normalized);
            }
            return;
        }

        StopMoving();
        Play("Z_Idle");
    }

    public void TakeDamage(float damage, Vector3 hitDirection)
    {
        TakeDamage(damage, hitDirection, transform.position + Vector3.up * 0.95f);
    }

    public void TakeDamage(float damage, Vector3 hitDirection, Vector3 hitPoint)
    {
        if (dead || damage <= 0f)
            return;

        health = Mathf.Max(0f, health - damage);
        if (spawnBloodOnHit)
            SpawnBloodBurst(hitDirection, hitPoint);
        if (health <= 0f)
            Die(hitDirection);
        else
            StartHitRecoil(hitDirection);
    }

    public void EndNeckBite(bool escaped)
    {
        if (!neckBiting)
            return;

        neckBiting = false;
        EndTemporaryAnimation();
        nextAttackTime = Time.time + (escaped ? 2.5f : attackInterval);
        Play("Z_Idle", true);
    }

    private void Die(Vector3 hitDirection)
    {
        dead = true;
        deathTime = Time.time;
        if (hitRecoilRoutine != null)
        {
            StopCoroutine(hitRecoilRoutine);
            hitRecoilRoutine = null;
        }
        if (agent != null && agent.enabled)
            agent.enabled = false;
        bodyCollider.enabled = true;
        string deathAnimation = Vector3.Dot(transform.forward, hitDirection.normalized) >= 0f
            ? "Z_FallingForward"
            : "Z_FallingBack";
        Play(deathAnimation, true);
        if (spawnDeathFlames)
            SpawnDeathFlames();
        StartCoroutine(EnableDeathPhysics(hitDirection));
    }

    private void StartHitRecoil(Vector3 hitDirection)
    {
        if (hitRecoilRoutine == null && hitDirection.sqrMagnitude > 0.001f)
            hitRecoilRoutine = StartCoroutine(HitRecoil(hitDirection));
    }

    private IEnumerator HitRecoil(Vector3 hitDirection)
    {
        if (agent != null && agent.enabled)
            agent.enabled = false;
        if (animator != null)
            animator.enabled = false;

        corpseRigidbody = GetComponent<Rigidbody>();
        if (corpseRigidbody == null)
            corpseRigidbody = gameObject.AddComponent<Rigidbody>();

        corpseRigidbody.mass = hitRecoilMass;
        corpseRigidbody.linearVelocity = Vector3.zero;
        corpseRigidbody.angularVelocity = Vector3.zero;
        corpseRigidbody.isKinematic = false;
        corpseRigidbody.useGravity = true;
        corpseRigidbody.linearDamping = hitRecoilDamping;
        corpseRigidbody.angularDamping = hitRecoilDamping;
        corpseRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
        corpseRigidbody.AddForce(hitDirection.normalized * hitRecoilImpulse,
            ForceMode.Impulse);

        yield return new WaitForSeconds(hitRecoilDuration);

        if (dead)
            yield break;

        corpseRigidbody.linearVelocity = Vector3.zero;
        corpseRigidbody.angularVelocity = Vector3.zero;
        corpseRigidbody.isKinematic = true;
        if (animator != null)
            animator.enabled = simulationActive;

        if (agent != null && NavMesh.SamplePosition(transform.position, out NavMeshHit navHit,
                2f, NavMesh.AllAreas))
        {
            agent.enabled = true;
            agent.Warp(navHit.position);
        }

        hitRecoilRoutine = null;
    }

    private void SpawnDeathFlames()
    {
        GameObject effectObject = new GameObject("Death Black Flames");
        effectObject.transform.SetParent(transform, false);
        effectObject.transform.localPosition = Vector3.up * 0.9f;
        ParticleSystem particles = effectObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.duration = deathFlameDuration;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.65f);
        main.startSize = new ParticleSystem.MinMaxCurve(deathFlameSize * 0.45f, deathFlameSize);
        main.startColor = new Color(0.12f, 0.008f, 0.004f, 0.95f);
        main.gravityModifier = -0.08f;
        main.maxParticles = 18;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 14f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 22f;
        shape.radius = 0.35f;
        ParticleSystem.VelocityOverLifetimeModule velocity = particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.y = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f,
            new AnimationCurve(new Keyframe(0f, 0.25f), new Keyframe(0.35f, 1f),
                new Keyframe(1f, 0f)));
        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(new Gradient
        {
            colorKeys = new[]
            {
                new GradientColorKey(new Color(0.18f, 0.01f, 0.005f), 0f),
                new GradientColorKey(new Color(0.035f, 0.002f, 0.001f), 0.55f),
                new GradientColorKey(Color.black, 1f)
            },
            alphaKeys = new[]
            {
                new GradientAlphaKey(0.9f, 0f),
                new GradientAlphaKey(0.65f, 0.55f),
                new GradientAlphaKey(0f, 1f)
            }
        });
        ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
        Shader shader = Shader.Find("Particles/Alpha Blended");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader != null)
        {
            Material particleMaterial = new Material(shader);
            particleMaterial.mainTexture = Texture2D.whiteTexture;
            renderer.material = particleMaterial;
        }
        particles.Play();
        effectObject.transform.SetParent(null, true);
        Destroy(effectObject, deathFlameDuration + 1f);
    }

    private void SpawnBloodBurst(Vector3 hitDirection, Vector3 hitPoint)
    {
        GameObject effectObject = new GameObject("Zombie Blood Burst");
        effectObject.transform.position = hitPoint;
        if (hitDirection.sqrMagnitude > 0.001f)
            effectObject.transform.rotation = Quaternion.LookRotation(hitDirection.normalized);
        ParticleSystem particles = effectObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.15f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.07f);
        main.startColor = new Color(0.32f, 0.005f, 0.002f, 0.95f);
        main.maxParticles = bloodParticleCount;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)bloodParticleCount) });
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 25f;
        shape.radius = 0.03f;
        ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
        Shader shader = Shader.Find("Particles/Alpha Blended");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader != null)
        {
            Material particleMaterial = new Material(shader);
            particleMaterial.mainTexture = Texture2D.whiteTexture;
            renderer.material = particleMaterial;
        }
        particles.Play();
        Destroy(effectObject, 1f);
    }

    private IEnumerator EnableDeathPhysics(Vector3 hitDirection)
    {
        yield return new WaitForSeconds(0.8f);

        if (this == null)
            yield break;

        if (animator != null)
            animator.enabled = false;

        SnapCorpseToGround();

        corpseRigidbody = GetComponent<Rigidbody>();
        if (corpseRigidbody == null)
            corpseRigidbody = gameObject.AddComponent<Rigidbody>();

        corpseRigidbody.mass = 70f;
        corpseRigidbody.linearDamping = 2.5f;
        corpseRigidbody.angularDamping = 4f;
        corpseRigidbody.useGravity = true;
        corpseRigidbody.isKinematic = false;
        corpseRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
        corpseRigidbody.AddForce(hitDirection.normalized * 0.35f + Vector3.up * 0.15f,
            ForceMode.Impulse);
        corpseRigidbody.AddTorque(Random.insideUnitSphere * 0.08f, ForceMode.Impulse);
    }

    private void SnapCorpseToGround()
    {
        bool colliderWasEnabled = bodyCollider != null && bodyCollider.enabled;
        if (bodyCollider != null)
            bodyCollider.enabled = false;

        if (Physics.Raycast(transform.position + Vector3.up * 2.5f, Vector3.down,
                out RaycastHit groundHit, 8f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
        {
            Vector3 groundedPosition = transform.position;
            groundedPosition.y = groundHit.point.y;
            transform.position = groundedPosition;
        }

        if (bodyCollider != null)
            bodyCollider.enabled = colliderWasEnabled;
    }

    private void StopMoving()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.ResetPath();
    }

    public void SetSimulationActive(bool active)
    {
        simulationActive = active;
        if (animator != null)
            animator.enabled = active;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.isStopped = !active;
        enabled = active && !dead;
    }

    private void Face(Vector3 direction)
    {
        if (direction.sqrMagnitude < 0.001f)
            return;
        Quaternion target = Quaternion.LookRotation(direction);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, 540f * Time.deltaTime);
    }

    private void MoveWithoutNavMesh(Vector3 targetDirection)
    {
        float stepDistance = chaseSpeed * Time.deltaTime;
        float[] turnOptions = { 0f, -40f, 40f, -80f, 80f, -125f, 125f, 180f };

        foreach (float turn in turnOptions)
        {
            Vector3 direction = Quaternion.Euler(0f, turn, 0f) * targetDirection;
            if (Physics.SphereCast(transform.position + Vector3.up * 0.7f, 0.3f, direction,
                    out _, stepDistance + 0.45f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                continue;

            Vector3 nextPosition = transform.position + direction * stepDistance;
            if (!Physics.Raycast(nextPosition + Vector3.up * 1.5f, Vector3.down,
                    out RaycastHit groundHit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                Mathf.Abs(groundHit.point.y - transform.position.y) > 1.25f)
                continue;
            nextPosition.y = groundHit.point.y;

            transform.position = nextPosition;
            Face(direction);
            return;
        }
    }

    private void Play(string stateName, bool restart = false)
    {
        if (animator == null)
            return;
        int stateHash = Animator.StringToHash(stateName);
        if (!restart && stateHash == currentAnimation)
            return;
        currentAnimation = stateHash;
        animator.CrossFadeInFixedTime(stateHash, 0.15f);
    }

    private void ConfigureAnimationDiversity()
    {
        defaultStateClips = new Dictionary<string, AnimationClip>
        {
            ["Z_Idle"] = ChooseClip(
                LoadClips(Pack1Path, "zombie idle", "zombie idle (2)", "zombie idle (3)",
                    "zombie idle (4)", "zombie scratch idle"),
                LoadClips(Pack2Path, "zombie idle")),
            ["Z_Run_InPlace"] = ChooseClip(
                LoadClips(Pack1Path, "zombie running", "walking", "walking (2)"),
                LoadClips(Pack2Path, "zombie run", "zombie walk")),
            ["Z_Walk_InPlace"] = ChooseClip(
                LoadClips(Pack1Path, "walking", "walking (2)"),
                LoadClips(Pack2Path, "zombie walk")),
            ["Z_Attack"] = ChooseClip(
                LoadClips(Pack1Path, "zombie attack", "zombie headbutt", "zombie punching",
                    "zombie punching (2)", "zombie kicking", "zombie kicking (2)"),
                LoadClips(Pack2Path, "zombie attack", "zombie biting", "zombie biting (2)")),
            ["Z_FallingForward"] = ChooseClip(
                LoadClips(Pack1Path, "zombie agonizing"),
                LoadClips(Pack2Path, "zombie death", "zombie dying")),
            ["Z_FallingBack"] = ChooseClip(
                LoadClips(Pack1Path, "zombie agonizing"),
                LoadClips(Pack2Path, "zombie dying", "zombie death"))
        };

        animationOverrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
        overrideController.GetOverrides(animationOverrides);
        for (int i = 0; i < animationOverrides.Count; i++)
        {
            KeyValuePair<AnimationClip, AnimationClip> pair = animationOverrides[i];
            if (pair.Key != null && defaultStateClips.TryGetValue(pair.Key.name, out AnimationClip replacement) && replacement != null)
                animationOverrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(pair.Key, replacement);
        }
        overrideController.ApplyOverrides(animationOverrides);
        neckBiteClip = LoadClip(Pack2Path, "zombie neck bite");
        screamClip = LoadClip(Pack2Path, "zombie scream");
    }

    private void StartTemporaryAnimation(string stateName, AnimationClip clip)
    {
        if (animator == null || overrideController == null || clip == null)
            return;

        SetClipForState(stateName, clip);
        temporaryState = stateName;
        specialAnimationUntil = Time.time + Mathf.Max(0.25f, clip.length);
        Play(stateName, true);
    }

    private void EndTemporaryAnimation()
    {
        if (string.IsNullOrEmpty(temporaryState))
            return;

        SetClipForState(temporaryState,
            defaultStateClips != null && defaultStateClips.TryGetValue(temporaryState, out AnimationClip replacement)
                ? replacement
                : null);
        temporaryState = null;
        specialAnimationUntil = 0f;
        currentAnimation = 0;
    }

    private void SetClipForState(string stateName, AnimationClip clip)
    {
        if (animationOverrides == null || overrideController == null)
            return;

        for (int i = 0; i < animationOverrides.Count; i++)
        {
            KeyValuePair<AnimationClip, AnimationClip> pair = animationOverrides[i];
            if (pair.Key != null && pair.Key.name == stateName)
                animationOverrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(pair.Key, clip);
        }
        overrideController.ApplyOverrides(animationOverrides);
    }

    private static AnimationClip[] LoadClips(string folder, params string[] assetNames)
    {
        List<AnimationClip> clips = new List<AnimationClip>();
        foreach (string assetName in assetNames)
        {
            AnimationClip clip = LoadClip(folder, assetName);
            if (clip != null)
                clips.Add(clip);
        }
        return clips.ToArray();
    }

    private static AnimationClip LoadClip(string folder, string assetName)
    {
        string resourcePath = $"{folder}/{assetName}";
        if (clipAssetCache.TryGetValue(resourcePath, out AnimationClip cached))
            return cached;

        AnimationClip[] assets = Resources.LoadAll<AnimationClip>(resourcePath);
        AnimationClip clip = assets.Length > 0 ? assets[0] : null;
        clipAssetCache[resourcePath] = clip;
        if (clip == null)
            Debug.LogWarning($"Zombie animation clip missing: Resources/{resourcePath}.fbx");
        return clip;
    }

    private static AnimationClip ChooseClip(params AnimationClip[][] candidates)
    {
        List<AnimationClip> options = new List<AnimationClip>();
        foreach (AnimationClip[] group in candidates)
        {
            if (group == null)
                continue;
            foreach (AnimationClip clip in group)
                if (clip != null)
                    options.Add(clip);
        }
        return options.Count > 0 ? options[Random.Range(0, options.Count)] : null;
    }

}
