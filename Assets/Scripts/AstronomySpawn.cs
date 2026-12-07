
using System.Collections;
using UnityEngine;
using Unity.XR.CoreUtils;

public class AstronomySpawn : MonoBehaviour
{
    [SerializeField] private XROrigin player;
    [SerializeField] private Transform spawnPoint;

    private IEnumerator Start()
    {
        // Let XR tracking initialize first.
        yield return null;

        if (player == null || spawnPoint == null ||
            player.Camera == null)
        {
            Debug.LogError("AstronomySpawn is missing references!");
            yield break;
        }

        CharacterController controller =
            player.GetComponent<CharacterController>();

        if (controller != null)
            controller.enabled = false;

        // Preserve the headset's height above the rig.
        float headsetHeight =
            player.Camera.transform.position.y -
            player.transform.position.y;

        Vector3 targetPosition =
            spawnPoint.position +
            Vector3.up * headsetHeight;

        // Move the active XR rig so the headset
        // starts above the designated spawn point.
        player.MoveCameraToWorldLocation(targetPosition);

        if (controller != null)
            controller.enabled = true;

        Debug.Log("AstronomyLab player positioned!");
    }
}
