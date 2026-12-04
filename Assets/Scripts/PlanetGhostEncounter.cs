
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

public class PlanetGhostEncounter : MonoBehaviour
{
    [Header("Ghost Settings")]
    [SerializeField] private GameObject ghostPrefab;
    [SerializeField] private float ghostScaleMultiplier = 0.25f;
    [SerializeField] private Transform playerHead;

    [Header("Ghost Facing")]
    [SerializeField] private float ghostFacingOffset = 180f;
    [SerializeField] private float rotationSpeed = 360f;

    [Header("Planets")]
    [SerializeField] private Transform mercury;
    [SerializeField] private Transform saturn;
    [SerializeField] private Transform neptune;

    [Header("Ghost Spawn Points")]
    [SerializeField] private Transform mercurySpawn;
    [SerializeField] private Transform saturnSpawn;
    [SerializeField] private Transform neptuneSpawn;

    [Header("Active Wave Speeds")]
    [SerializeField] private float mercurySpeed = 2f;
    [SerializeField] private float saturnSpeed = 2.5f;
    [SerializeField] private float neptuneSpeed = 3f;

    [Header("Waiting Ghost Speeds")]
    [SerializeField] private float saturnWaitingSpeed = 0.75f;
    [SerializeField] private float neptuneWaitingSpeed = 0.4f;

    [Header("Wave Settings")]
    [SerializeField] private float waveDelay = 1f;
    [SerializeField] private float pathUpdateInterval = 0.25f;
    [SerializeField] private float spawnSearchDistance = 0.5f;

    [Header("Door")]
    [SerializeField] private GameObject doorToRemove;

    private readonly NavMeshAgent[] agents = new NavMeshAgent[3];
    private readonly ghostHealth[] health = new ghostHealth[3];

    private bool encounterStarted = false;
    private bool encounterCompleted = false;
    private int currentWave = -1;
    private float nextPathUpdate;

    public void BeginEncounter()
    {
        if (encounterStarted || encounterCompleted)
            return;

        Transform[] planets = {
            mercury, saturn, neptune
        };

        Transform[] spawns = {
            mercurySpawn, saturnSpawn, neptuneSpawn
        };

        if (ghostPrefab == null || playerHead == null)
        {
            Debug.LogError(
                "Missing Ghost Prefab or Player Head!"
            );
            return;
        }

        if (ghostPrefab.GetComponent<ghostHealth>() == null ||
            ghostPrefab.GetComponent<NavMeshAgent>() == null)
        {
            Debug.LogError(
                "Ghost prefab needs ghostHealth and NavMeshAgent!"
            );
            return;
        }

        Vector3[] positions = new Vector3[3];

        // Find a nearby NavMesh position for each marker.
        // The markers must already be inside the room.
        for (int i = 0; i < 3; i++)
        {
            if (planets[i] == null || spawns[i] == null)
            {
                Debug.LogError(
                    "Missing planet or ghost spawn point: " + i
                );
                return;
            }

            if (!NavMesh.SamplePosition(
                spawns[i].position,
                out NavMeshHit hit,
                spawnSearchDistance,
                NavMesh.AllAreas))
            {
                Debug.LogError(
                    "Ghost spawn " + i +
                    " is not close enough to the NavMesh!"
                );
                return;
            }

            positions[i] = hit.position;
        }

        encounterStarted = true;

        // Spawn all three ghosts at once.
        for (int i = 0; i < 3; i++)
        {
            // Hide the completed planet.
            planets[i].gameObject.SetActive(false);

            GameObject ghost = Instantiate(
                ghostPrefab,
                positions[i],
                Quaternion.identity
            );

            ghost.transform.localScale =
                ghostPrefab.transform.localScale *
                ghostScaleMultiplier;

            agents[i] = ghost.GetComponent<NavMeshAgent>();
            health[i] = ghost.GetComponent<ghostHealth>();

            // We control rotation instead of the agent.
            agents[i].updateRotation = false;

            if (!agents[i].isOnNavMesh)
            {
                Debug.LogError(
                    "Ghost " + i + " is not on the NavMesh!"
                );

                agents[i].enabled = false;
                continue;
            }

            // Assign starting movement speeds.
            switch (i)
            {
                case 0:
                    agents[i].speed = mercurySpeed;
                    break;

                case 1:
                    agents[i].speed = saturnWaitingSpeed;
                    break;

                case 2:
                    agents[i].speed = neptuneWaitingSpeed;
                    break;
            }

            agents[i].isStopped = false;

            // Waiting ghosts cannot take damage.
            health[i].SetVulnerable(false);

            int ghostIndex = i;

            health[i].OnDied += () =>
                HandleGhostDeath(ghostIndex);
        }

        ActivateWave(0);

        Debug.Log("All three ghosts spawned!");
    }

    private void ActivateWave(int index)
    {
        NavMeshAgent agent = agents[index];

        if (agent == null || !agent.isOnNavMesh)
        {
            Debug.LogError(
                "Cannot activate ghost wave " + index
            );
            return;
        }

        currentWave = index;

        // Increase speed when this ghost becomes active.
        switch (index)
        {
            case 0:
                agent.speed = mercurySpeed;
                break;

            case 1:
                agent.speed = saturnSpeed;
                break;

            case 2:
                agent.speed = neptuneSpeed;
                break;
        }

        agent.isStopped = false;
        health[index].SetVulnerable(true);

        Debug.Log(
            "Wave " + (index + 1) +
            " activated! Speed: " + agent.speed
        );
    }

    private void Update()
    {
        if (!encounterStarted || playerHead == null)
            return;

        if (Time.time < nextPathUpdate)
            return;

        nextPathUpdate =
            Time.time + pathUpdateInterval;

        // Every living ghost follows the VR player.
        for (int i = 0; i < agents.Length; i++)
        {
            NavMeshAgent agent = agents[i];

            if (agent == null ||
                !agent.isActiveAndEnabled ||
                !agent.isOnNavMesh ||
                agent.isStopped)
                continue;

            if (NavMesh.SamplePosition(
                playerHead.position,
                out NavMeshHit destination,
                3f,
                agent.areaMask))
            {
                agent.SetDestination(destination.position);
            }
        }
    }

    private void LateUpdate()
    {
        if (!encounterStarted || playerHead == null)
            return;

        // Rotate ghosts to face the VR player.
        for (int i = 0; i < agents.Length; i++)
        {
            NavMeshAgent agent = agents[i];

            if (agent == null ||
                !agent.isActiveAndEnabled ||
                !agent.isOnNavMesh)
                continue;

            Vector3 direction =
                playerHead.position -
                agent.transform.position;

            // Keep ghosts upright.
            direction.y = 0f;

            if (direction.sqrMagnitude < 0.01f)
                continue;

            Quaternion targetRotation =
                Quaternion.LookRotation(direction) *
                Quaternion.Euler(
                    0f,
                    ghostFacingOffset,
                    0f
                );

            agent.transform.rotation =
                Quaternion.RotateTowards(
                    agent.transform.rotation,
                    targetRotation,
                    rotationSpeed * Time.deltaTime
                );
        }
    }

    private void HandleGhostDeath(int ghostIndex)
    {
        if (ghostIndex != currentWave)
            return;

        Debug.Log(
            "Ghost " + (ghostIndex + 1) + " defeated!"
        );

        currentWave = -1;

        if (ghostIndex == 2)
        {
            CompleteEncounter();
        }
        else
        {
            StartCoroutine(
                StartNextWave(ghostIndex + 1)
            );
        }
    }

    private IEnumerator StartNextWave(int nextIndex)
    {
        yield return new WaitForSeconds(waveDelay);

        ActivateWave(nextIndex);
    }

    private void CompleteEncounter()
    {
        encounterStarted = false;
        encounterCompleted = true;
        currentWave = -1;

        Debug.Log(
            "All ghosts defeated! Door unlocked!"
        );

        if (doorToRemove != null)
        {
            doorToRemove.SetActive(false);
        }
    }
}
