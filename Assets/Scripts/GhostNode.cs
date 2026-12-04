using UnityEngine;
using System;

/// <summary>
/// Node for ghost to navigate through room via
/// 
/// Add slight random offset for variance?
/// </summary>


public class GhostNode : MonoBehaviour
{
    public GhostNode[] neighbourNodes;
    public int roomID { get; internal set; } = -1;
    [Tooltip("Coinciding portal nodes are partners")]
    public GhostNode partner;
    public int index { get; internal set; } = -1;
    [NonSerialized] public float[] edgeCosts;   // edge cost is distance to respective neighbour node by index
    // TODO visibility isn't used anywhere yet. group isn't a ghost's attribute
    [Tooltip("0 is visible to all, 1 is visible to only group 1, 2 to only group 2 etc. Group defined in Ghost's attributes")]
    public int[] visibilityToGhosts;
    public bool IsPortalNode => GetComponent<Teleporter>() != null;
    
    // draw based on if portal node, and paths to nieghbours, and if broken as oneway path
    private void OnDrawGizmos()
    {
        Vector3 pos = transform.position;

        // Gray until rooms built in edit mode button
        // then one colour per room
        Color nodeColor = 
            roomID == -1 ? Color.gray : Color.HSVToRGB(roomID * 0.618f % 1f, 0.8f, 1f);
        Gizmos.color = nodeColor;
        
        if (IsPortalNode) 
            Gizmos.DrawCube(pos, Vector3.one * 0.3f);
        else 
            Gizmos.DrawSphere(pos, 0.15f);

        if (neighbourNodes == null) return;
        foreach (GhostNode n in neighbourNodes)
        {
            if (n == null) continue;

            bool isTwoWay = n.neighbourNodes != null && Array.IndexOf(n.neighbourNodes, this) >= 0;

            // draw only one way once for twoway links, should work
            if (isTwoWay && GetInstanceID() > n.GetInstanceID()) continue;

            if (!isTwoWay)
                Gizmos.color = Color.red; // broken, shouldn't be oneway
            else if (n == partner) 
                Gizmos.color = Color.white; // door edge
            else
                Gizmos.color = nodeColor; // normal edge

            Gizmos.DrawLine(pos, n.transform.position);
        }
    }
}