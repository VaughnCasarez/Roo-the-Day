using UnityEngine;
using System;

/// <summary>
/// Node for ghost to navigate through room via
/// 
/// Add slight random offset for variance?
///
/// TODO
/// leave graph, rejoin graph to chase player
/// affect player
/// ghost spawner
/// </summary>


public class GhostNode : MonoBehaviour
{
    public GhostNode[] neighbourNodes;
    public int roomID { get; internal set; } = -1;
    public GhostNode Partner { get; internal set; }   // set by RoomGrapher.BuildRooms from the Teleporter link
    public int index { get; internal set; } = -1;
    [NonSerialized] public float[] edgeCosts;   // edge cost is distance to respective neighbour node by index
    [Tooltip("0 is visible to all, 1 is visible to only group 1, 2 to only group 2 etc. Group defined in Ghost's attributes")]
    public int[] visibilityToGhosts;
    public bool IsPortalNode => GetComponent<Teleporter>() != null;

    // partner according to Teleporter compnent. null for non portal nodes
    internal GhostNode FindPartner()
    {
        Teleporter tp = GetComponent<Teleporter>();
        return tp != null && tp.LinkedPortal != null ? tp.LinkedPortal.GhostNode : null;
    }

    // for gizmos and debugging
#if UNITY_EDITOR
    private static GUIStyle s_reachable, s_unreachable;
#endif
    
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

#if UNITY_EDITOR
        // labels distace to player for debug group
        if (Application.isPlaying && index >= 0)
        {
            DistanceField field = RoomGrapher.GetField(RoomGrapher.DebugGroup);
            if (field != null && index < field.dist.Length)
            {
                float d = field.dist[index];
                bool unreachable = float.IsPositiveInfinity(d);

                // assign if null
                s_reachable ??= new GUIStyle { normal = { textColor = Color.white } };
                s_unreachable ??= new GUIStyle { normal = { textColor = Color.red } };

                UnityEditor.Handles.Label(pos + Vector3.up * 0.3f,
                    unreachable ? "inf" : d.ToString("0.0"),
                    unreachable ? s_unreachable : s_reachable);
            }
        }
#endif

        GhostNode drawnPartner = FindPartner(); // works before BuildRooms, and in edit mode

        if (neighbourNodes == null) return;
        foreach (GhostNode n in neighbourNodes)
        {
            if (n == null) continue;

            bool isTwoWay = n.neighbourNodes != null && Array.IndexOf(n.neighbourNodes, this) >= 0;

            // draw only one way once for twoway links, should work
            if (isTwoWay && GetInstanceID() > n.GetInstanceID()) continue;

            if (!isTwoWay)
                Gizmos.color = Color.red; // broken, shouldn't be oneway
            else if (n == drawnPartner)
                Gizmos.color = Color.white; // door edge
            else
                Gizmos.color = nodeColor; // normal edge

            Gizmos.DrawLine(pos, n.transform.position);
        }
    }
}