
using UnityEngine;

public class ManipulateProjectile : MonoBehaviour
{
    private ManipulateSpell owner;
    private bool hasHit;

    public void Initialize(ManipulateSpell spell)
    {
        owner = spell;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (hasHit || owner == null)
            return;

        // Find the Rigidbody, even if the collider is on a child.
        Rigidbody body = other.attachedRigidbody;

        if (body == null)
            return;

        // Only consume the projectile if we acquired a target.
        if (owner.TryAcquireTarget(body))
        {
            hasHit = true;
            Destroy(gameObject);
        }
    }
}
