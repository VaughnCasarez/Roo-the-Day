using UnityEngine;
using Unity.XR.CoreUtils;
using UnityEngine.Rendering;

/// <summary>
/// Handles proper teleportation between set portals and rendering of the visuals from its side.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class Teleporter : MonoBehaviour
{
    [SerializeField, Tooltip("Assign the portal that sends you back the the portal you came though (like your orange to your blue)")]
    private Teleporter m_linkedPortal;

    public bool IsPortalReady { get; set; }

    private BoxCollider m_trigger;
    private XROrigin m_player;
    private float m_previousSide;
    private bool m_hasPreviousSide;

    private void Awake()
    {
        m_trigger = GetComponent<BoxCollider>();
        IsPortalReady = true;
    }

    // The rig's CharacterController stays at the origin and doesn't follow the headset, so the head (camera)
    // crossing the portal plane is what triggers the teleport instead of a physics trigger.
    private void Update()
    {
        if (m_trigger == null)
        {
            return;
        }

        if (m_player == null)
        {
            m_player = FindFirstObjectByType<XROrigin>();
        }

        if (m_player == null || m_player.Camera == null)
        {
            m_hasPreviousSide = false;
            return;
        }

        // The box is thin along local X, so X is the portal plane's normal.
        Vector3 head = transform.InverseTransformPoint(m_player.Camera.transform.position);
        Vector3 local = head - m_trigger.center;
        float halfWidth = m_trigger.size.z * 0.5f;
        float halfHeight = m_trigger.size.y * 0.5f;

        bool withinOpening = Mathf.Abs(local.z) <= halfWidth && Mathf.Abs(local.y) <= halfHeight;
        float side = local.x;

        bool crossed = m_hasPreviousSide && IsPortalReady && withinOpening && Mathf.Sign(side) != Mathf.Sign(m_previousSide);

        m_previousSide = side;
        m_hasPreviousSide = withinOpening;

        if (crossed)
        {
            m_hasPreviousSide = false;
            if (m_linkedPortal != null)
            {
                m_linkedPortal.m_hasPreviousSide = false;
            }
            Teleport(m_player);
        }
    }

    void Teleport(XROrigin player)
    {
        IsPortalReady = false;

        if (m_linkedPortal != null)
        {
            m_linkedPortal.IsPortalReady = false;
        } 

        // This is used to find where the player is compared to the portal so it can have a seamless teleport
        Vector3 offset = player.transform.position - transform.position;
        offset.y = 0;

        // If portal A is rotated in a different direction then portal B, the offset above is calculated
        Quaternion rotation = m_linkedPortal.transform.rotation * Quaternion.Inverse(transform.rotation);
        offset = rotation * offset;

        // Update what the player's new position should be based on the offset calculated above
        Vector3 newPosition = m_linkedPortal.transform.position + offset;

        // Make sure th player is facing the same direction they were facing when entering A as they exit from B
        Quaternion newRotation = rotation * player.transform.rotation;

        CharacterController controller = player.GetComponent<CharacterController>();

        if (controller != null)
        {
            controller.enabled = false;
        }

        player.transform.SetPositionAndRotation(newPosition, newRotation);

        if (controller != null)
        {
            controller.enabled = true;
        }

        // Makes sure the player can't get teleported back immediately since destionation and portals are stacked on each other
        Invoke("ResetPortal", 0.3f);

        if (m_linkedPortal != null)
        {
            m_linkedPortal.Invoke("ResetPortal", 0.3f);
        }
    }

    void ResetPortal()
    {
        IsPortalReady = true;
    }
}