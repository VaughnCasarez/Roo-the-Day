using System.Collections.Generic;
using UnityEngine;
using Unity.XR.CoreUtils;

/// <summary>
/// Handles proper teleportation between set portals and rendering of the visuals from its side.
/// For both player and ghosts
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class Teleporter : MonoBehaviour
{
    [SerializeField, Tooltip("Assign the portal that sends you back the the portal you came though (like your orange to your blue)")]
    private Teleporter m_linkedPortal;

    
    //[SerializeField, Tooltip("The corresponding ghost node")]  // assigned in awake
    private GhostNode m_ghostNode;
    
    [SerializeField] private float m_cooldown = 0.3f;
    private readonly Dictionary<Transform, float> m_ignoreUntil = new Dictionary<Transform, float>();

    private void Awake()
    {
        if (!TryGetComponent(out m_ghostNode))
            Debug.LogError($"{name} lacking ghostnode, despite Teleporter component attached. incomplete portal node");
    }

    private void OnTriggerEnter(Collider other)
    {
        Transform traveller;
        bool isGhost;

        if (other.CompareTag("Ghost"))
        {
            // Make sure to ref the rigidbody
            traveller = other.attachedRigidbody ? other.attachedRigidbody.transform : other.transform;
            isGhost = true;
        }
        else
        {
            XROrigin player = other.GetComponentInParent<XROrigin>();
            if (player == null) return; // not player or ghost
            traveller = player.transform;
            isGhost = false;
        }

        // 
       // if (m_ignoreUntil.TryGetValue(traveller, out float until) && Time.time < until) return;
        
        // just exited the portal, ignore until enough time passes
        if (m_ignoreUntil.TryGetValue(traveller, out float until))
        {
            if (Time.time < until) 
                return;
            m_ignoreUntil.Remove(traveller);
        }

        Teleport(traveller, isGhost);
    }
    
    

    void Teleport(Transform tf, bool isGhost)
    {
        // mentions of player also include potential ghost entity. ghost entity doesn't use character controller
        
        if (m_linkedPortal == null)  // doesn't have a partner portal
            return;
        
        // set absolute time at which unit can next use portal
        m_linkedPortal.m_ignoreUntil[tf] = Time.time + m_cooldown;

        // This is used to find where the player is compared to the portal so it can have a seamless teleport
        Vector3 offset = tf.position - transform.position;
        offset.y = 0;

        // If portal A is rotated in a different direction then portal B, the offset above is calculated
        Quaternion rotation = m_linkedPortal.transform.rotation * Quaternion.Inverse(transform.rotation);
        offset = rotation * offset;

        // Update what the player's new position should be based on the offset calculated above
        Vector3 newPosition = m_linkedPortal.transform.position + offset;

        if (pushDistance > 0f)
        {
            Vector3 push = rotation * travelDirection;
            push.y = 0;
            newPosition += push.normalized * pushDistance;
        }

        // Make sure th player is facing the same direction they were facing when entering A as they exit from B
        Quaternion newRotation = rotation * tf.rotation;
        
        
        // Get destination room
        GhostNode linkedNode = m_linkedPortal.m_ghostNode;
        if (linkedNode == null)
            return;

        if (!isGhost) // Player uses CC and ghost uses rigidbody
        {
            CharacterController controller = tf.GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.enabled = false;
            }

            // teleportation happens here
            // updates player's roomID
            tf.SetPositionAndRotation(newPosition, newRotation);
            RoomGrapher.PlayerRoomID = linkedNode.roomID;

            if (controller != null)
            {
                controller.enabled = true;
            }
        }
        else
        {
            // teleport ghost
            tf.SetPositionAndRotation(newPosition, newRotation);
        }
    }
}