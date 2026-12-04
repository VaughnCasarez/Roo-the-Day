
using System;
using UnityEngine;

public class ghostHealth : MonoBehaviour, IDamageable
{
    [SerializeField] private int maxHealth = 50;

    private int currentHealth;
    private bool canTakeDamage = true;
    private bool isDead = false;

    // Notifies PlanetGhostEncounter when a ghost dies.
    public event Action OnDied;

    private void Awake()
    {
        currentHealth = maxHealth;
    }

    public void SetVulnerable(bool vulnerable)
    {
        canTakeDamage = vulnerable;
    }

    public void Damage(int amount)
    {
        // Waiting ghosts cannot take damage.
        if (!canTakeDamage || isDead)
            return;

        currentHealth -= amount;

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    private void Die()
    {
        if (isDead)
            return;

        isDead = true;

        // Tell the encounter to start the next wave.
        OnDied?.Invoke();

        Destroy(gameObject);
    }
}
