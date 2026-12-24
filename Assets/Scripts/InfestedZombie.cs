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
    private static Material bloodSplashMaterial;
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

    [Header("Zombie Effects")]
    [SerializeField] private Color bloodSplashColor = new Color(0.28f, 0.005f, 0.002f, 0.95f);
    [SerializeField, Min(0.01f)] private float bloodSplashSize = 0.12f;
    [SerializeField, Min(0.05f)] private float bloodSplashLifetime = 0.28f;
    [SerializeField] private Material dissolveMaterial;
    [SerializeField, Min(0.1f)] private float dissolveDuration = 1.25f;
    [SerializeField] private Color dissolveEdgeColor = new Color(0.35f, 0.008f, 0.003f, 1f);

    private Transform player;
    private Animator animator;
    private NavMeshAgent agent;
    private CapsuleCollider bodyCollider;
    private Rigidbody corpseRigidbody;
    private Coroutine hitRecoilRoutine;
    private readonly List<Material> dissolveMaterials = new List<Material>();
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
        corpseRigidbody = GetComponent<Rigidbody>();
        if (corpseRigidbody == null)
            corpseRigidbody = gameObject.AddComponent<Rigidbody>();
        corpseRigidbody.mass = hitRecoilMass;
        corpseRigidbody.useGravity = true;
        corpseRigidbody.isKinematic = true;
        corpseRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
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
            // Stop at the player's collider, not at an arbitrary visual distance.
            // This lets the contact test below be the only attack gate.
            agent.stoppingDistance = 0.05f;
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

                // URP Lit is the project's pipeline shader; fall back to Standard
                // only if the material is ever used in a Built-in project.
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                    shader = Shader.Find("Standard");
                if (shader == null)
                {
                    Debug.LogError("No supported lit shader found; cannot restore zombie textures.");
                    return;
                }

                Material runtimeMaterial = new Material(shader)
                {
                    name = $"Zombie {MaterialNames[i]} Runtime Material"
                };
                if (runtimeMaterial.HasProperty("_BaseMap"))
                    runtimeMaterial.SetTexture("_BaseMap", texture);
                else
                    runtimeMaterial.SetTexture("_MainTex", texture);
                if (runtimeMaterial.HasProperty("_BaseColor"))
                    runtimeMaterial.SetColor("_BaseColor", Color.white);
                if (runtimeMaterial.HasProperty("_Smoothness"))
                    runtimeMaterial.SetFloat("_Smoothness", 0.12f);
                else if (runtimeMaterial.HasProperty("_Glossiness"))
                    runtimeMaterial.SetFloat("_Glossiness", 0.12f);
                loadedMaterials[i] = runtimeMaterial;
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

        if (distance <= attackRange && IsPlayerInAttackContact())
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
                {
                    Vector3 hitDirection = player.position - transform.position;
                    hitDirection.y = 0f;
                    playerHealth.TakeDamage(attackDamage, hitDirection);
                }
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
        TakeDamage(damage, hitDirection, transform.position);
    }

    public void TakeDamage(float damage, Vector3 hitDirection, Vector3 hitPoint)
    {
        if (dead || damage <= 0f)
            return;

        SpawnBloodSplash(hitPoint, hitDirection);
        health = Mathf.Max(0f, health - damage);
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

    public void StopTargetingPlayer()
    {
        player = null;
        playerHealth = null;
        neckBiting = false;
        specialAnimationUntil = 0f;
        StopMoving();
        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.ResetPath();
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
        StartDissolve();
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

    private void SpawnBloodSplash(Vector3 hitPoint, Vector3 hitDirection)
    {
        Shader splashShader = Shader.Find("Infested/BloodSplashCircle");
        if (splashShader == null)
            return;

        Vector3 normal = hitDirection.sqrMagnitude > 0.001f ? -hitDirection.normalized : Vector3.up;
        GameObject splash = new GameObject("Blood Splash Circle");
        splash.transform.SetPositionAndRotation(hitPoint + normal * 0.01f,
            Quaternion.LookRotation(normal));

        ParticleSystem particles = splash.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.duration = bloodSplashLifetime;
        main.loop = false;
        main.startLifetime = bloodSplashLifetime;
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(bloodSplashSize * 0.65f, bloodSplashSize);
        main.startColor = bloodSplashColor;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 5, 7) });

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = bloodSplashSize * 0.18f;

        ParticleSystemRenderer renderer = splash.GetComponent<ParticleSystemRenderer>();
        if (bloodSplashMaterial == null)
        {
            bloodSplashMaterial = new Material(splashShader)
            {
                name = "Runtime Blood Splash Circle Material",
                hideFlags = HideFlags.HideAndDontSave
            };
        }
        if (bloodSplashMaterial.HasProperty("_BaseColor"))
            bloodSplashMaterial.SetColor("_BaseColor", bloodSplashColor);
        renderer.material = bloodSplashMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        particles.Play();
        Destroy(splash, bloodSplashLifetime + 0.1f);
    }

    private IEnumerator EnableDeathPhysics(Vector3 hitDirection)
    {
        if (animator != null)
            animator.enabled = false;

        SnapCorpseToGround();

        corpseRigidbody = GetComponent<Rigidbody>();
        if (corpseRigidbody == null)
            corpseRigidbody = gameObject.AddComponent<Rigidbody>();

        corpseRigidbody.mass = 70f;
        corpseRigidbody.linearDamping = 0.8f;
        corpseRigidbody.angularDamping = 0.8f;
        corpseRigidbody.useGravity = true;
        corpseRigidbody.isKinematic = false;
        corpseRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
        corpseRigidbody.AddForce(hitDirection.normalized * 0.35f + Vector3.up * 0.15f,
            ForceMode.Impulse);
        corpseRigidbody.AddTorque(Random.insideUnitSphere * 0.08f, ForceMode.Impulse);

        const float activeRagdollDuration = 1.2f;
        float elapsed = 0f;
        while (elapsed < activeRagdollDuration)
        {
            elapsed += Time.deltaTime;
            float passiveBlend = Mathf.Clamp01(elapsed / activeRagdollDuration);
            corpseRigidbody.linearDamping = Mathf.Lerp(0.8f, 6f, passiveBlend);
            corpseRigidbody.angularDamping = Mathf.Lerp(0.8f, 6f, passiveBlend);
            yield return null;
        }
    }

    private void StartDissolve()
    {
        if (dissolveMaterial == null)
            return;

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            Material original = renderer.material;
            Material instance = new Material(dissolveMaterial);
            if (original.HasProperty("_BaseMap") && instance.HasProperty("_BaseMap"))
                instance.SetTexture("_BaseMap", original.GetTexture("_BaseMap"));
            if (original.HasProperty("_BaseColor") && instance.HasProperty("_BaseColor"))
                instance.SetColor("_BaseColor", original.GetColor("_BaseColor"));
            if (instance.HasProperty("_EdgeColor"))
                instance.SetColor("_EdgeColor", dissolveEdgeColor);
            if (instance.HasProperty("_DissolveAmount"))
            {
                instance.SetFloat("_DissolveAmount", 0f);
                renderer.material = instance;
                dissolveMaterials.Add(instance);
            }
            else
            {
                Destroy(instance);
            }
        }

        if (dissolveMaterials.Count > 0)
            StartCoroutine(DissolveRoutine());
    }

    private IEnumerator DissolveRoutine()
    {
        float elapsed = 0f;
        while (elapsed < dissolveDuration)
        {
            elapsed += Time.deltaTime;
            float amount = Mathf.Clamp01(elapsed / dissolveDuration);
            for (int i = 0; i < dissolveMaterials.Count; i++)
                if (dissolveMaterials[i] != null)
                    dissolveMaterials[i].SetFloat("_DissolveAmount", amount);
            yield return null;
        }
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

    private bool IsPlayerInAttackContact()
    {
        if (bodyCollider == null || !bodyCollider.enabled || playerHealth == null)
            return false;

        Collider[] playerColliders = playerHealth.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < playerColliders.Length; i++)
        {
            Collider playerCollider = playerColliders[i];
            if (playerCollider == null || !playerCollider.enabled || !playerCollider.gameObject.activeInHierarchy)
                continue;

            // Bounds provide a cheap vertical and horizontal broad-phase check.
            // ComputePenetration confirms that the two actual collider shapes overlap.
            if (!bodyCollider.bounds.Intersects(playerCollider.bounds))
                continue;

            if (Physics.ComputePenetration(
                    bodyCollider, bodyCollider.transform.position, bodyCollider.transform.rotation,
                    playerCollider, playerCollider.transform.position, playerCollider.transform.rotation,
                    out _, out _))
                return true;
        }

        return false;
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
