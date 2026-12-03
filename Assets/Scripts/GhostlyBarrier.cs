
using UnityEngine;

public class GhostlyBarrier : MonoBehaviour
{
    [SerializeField] private GameObject barrierRoot;

    private void OnTriggerEnter(Collider other)
    {
        GameObject potion = other.attachedRigidbody != null
            ? other.attachedRigidbody.gameObject
            : other.gameObject;

        if (!potion.CompareTag("FinishedPotion"))
            return;

        Destroy(potion);
        Destroy(barrierRoot);
    }
}
