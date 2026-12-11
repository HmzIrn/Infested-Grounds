using UnityEngine;
using UnityEngine.AI;

/// <summary>Controls zombie awareness, pursuit, attacks, and hidden health.</summary>
[RequireComponent(typeof(CapsuleCollider))]
public sealed class InfestedZombie : MonoBehaviour
{
    private static readonly string[] TexturePaths =
    {
        "InfestedGrounds/Zombie/Model/Zombie.fbm/Zombi_Body_diffuse",
        "InfestedGrounds/Zombie/Model/Zombie.fbm/Zombi_Top_diffuse",
        "InfestedGrounds/Zombie/Model/Zombie.fbm/Zombi_Bottom_diffuse"
    };
    private static readonly string[] MaterialNames = { "Body", "Tops", "Bottoms" };
    private const string GrowlResourcePath = "InfestedGrounds/Zombie/DeepRattle";
    private static Material[] zombieMaterials;
    private static AudioClip growlClip;
    [Header("Combat")]
    [SerializeField, Min(1f)] private float maximumHealth = 100f;
    [SerializeField, Min(1f)] private float damagePerBullet = 15f;
    [SerializeField, Min(0.5f)] private float awarenessRange = 28f;
    [SerializeField, Min(0.5f)] private float attackRange = 1.7f;
    [SerializeField, Min(0.1f)] private float attackInterval = 1.1f;
    [SerializeField, Min(0f)] private float attackDamage = 10f;
    [SerializeField, Min(0.1f)] private float chaseSpeed = 2.8f;

    private Transform player;
    private Animator animator;
    private NavMeshAgent agent;
    private CapsuleCollider bodyCollider;
    private InfestedPlayerHealth playerHealth;
    private AudioSource growlSource;
    private float health;
    private float nextAttackTime;
    private float nextPathUpdate;
    private bool dead;
    private int currentAnimation;
    private float deathTime;
    private bool simulationActive = true;
    private float nextGrowlTime;

    public float DamagePerBullet => damagePerBullet;
    public bool IsDead => dead;
    public float DeadForSeconds => dead ? Time.time - deathTime : 0f;

    public void Initialize(Transform playerTransform)
    {
        player = playerTransform;
        playerHealth = player != null ? player.GetComponent<InfestedPlayerHealth>() : null;
    }

    private void Awake()
    {
        health = maximumHealth;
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
                animator.runtimeAnimatorController = controller;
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

        if (distance <= attackRange)
        {
            StopMoving();
            Face(toPlayer);
            Play("Z_Attack");
            if (Time.time >= nextAttackTime)
            {
                nextAttackTime = Time.time + attackInterval;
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
        if (dead || damage <= 0f)
            return;

        health = Mathf.Max(0f, health - damage);
        if (health <= 0f)
            Die(hitDirection);
    }

    private void Die(Vector3 hitDirection)
    {
        dead = true;
        deathTime = Time.time;
        if (agent != null && agent.enabled)
            agent.enabled = false;
        bodyCollider.enabled = false;
        string deathAnimation = Vector3.Dot(transform.forward, hitDirection.normalized) >= 0f
            ? "Z_FallingForward"
            : "Z_FallingBack";
        Play(deathAnimation, true);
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
}
