using UnityEngine;

/// <summary>Tracks zombie damage without adding an on-screen health bar.</summary>
public sealed class InfestedPlayerHealth : MonoBehaviour
{
    [SerializeField, Min(1f)] private float maximumHealth = 100f;

    public float CurrentHealth { get; private set; }
    public bool IsDead { get; private set; }

    private void Awake()
    {
        CurrentHealth = maximumHealth;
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
}
