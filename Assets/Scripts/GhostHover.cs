
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class GhostHover : MonoBehaviour
{
    [Header("Hover Settings")]
    [SerializeField] private float hoverHeight = 0.15f;
    [SerializeField] private float hoverSpeed = 1f;
    [SerializeField] private bool randomizePhase = true;

    private NavMeshAgent agent;
    private float originalBaseOffset;
    private float phaseOffset;

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();

        // Preserve the height configured in the Inspector.
        originalBaseOffset = agent.baseOffset;

        if (randomizePhase)
        {
            phaseOffset = Random.Range(
                0f,
                Mathf.PI * 2f
            );
        }
    }

    private void LateUpdate()
    {
        if (!agent.enabled || !agent.isOnNavMesh)
            return;

        float bob = Mathf.Sin(
            Time.time * hoverSpeed * Mathf.PI * 2f
            + phaseOffset
        ) * hoverHeight;

        // Only change the agent's vertical offset.
        // NavMesh continues controlling navigation.
        agent.baseOffset = originalBaseOffset + bob;
    }

    private void OnDisable()
    {
        if (agent != null)
        {
            agent.baseOffset = originalBaseOffset;
        }
    }
}
