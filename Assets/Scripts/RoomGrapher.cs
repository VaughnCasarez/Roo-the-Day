using System;
using UnityEngine;

// two portals link together to make one door. one door has two-way to two rooms
// non-convex rooms are split by pathfinding helpher nodes also considered in graph of ghost movement
// pathfinding:
//      add distance of nodes (including those linked through portals)
//      know distance between nodes + distance from player to nearest portal for optimal path
// ghost navigates according to path's portals

// update most efficient path when player is visible etc?


public class RoomGrapher : MonoBehaviour
{
    public static RoomGrapher RoomGrapherInstance { get; private set; }
    public static GhostNode[][] roomGraph = new GhostNode[0][];
    public static GhostNode[] allNodes;

    private void Awake()
    {
        if (RoomGrapherInstance == null)
            RoomGrapherInstance = this;
        else
        {
            Destroy(gameObject);
            return;
        }

        BuildRooms();
    }

    private void Start()
    {
        // Sort nodes todo
    }

    private void BuildRooms()
    {
        roomGraph = new GhostNode[0][]; // reset rooms for new build
        
        // wipe roomIDs to not skip nodes with roomID
        GhostNode[] nodes = FindObjectsByType<GhostNode>(FindObjectsSortMode.None);
        foreach (GhostNode node in nodes) node.roomID = -1;

        foreach (GhostNode node in nodes)
        {
            // if not in roomgraph, begin recursion and increment room size. 
            if (node.roomID != -1)
                continue;

            AddRoom(); // for next group
            int roomID = roomGraph.Length - 1;
            RecAddToRoom(node, roomID);
        }

        // set full nodes list, index nodes, and create costs. costs do assume non convex shape between nodes- uses straight lines
        allNodes = nodes;
        for (int i = 0; i < allNodes.Length; i++)
        {
            GhostNode node = allNodes[i];
            node.index = i;

            if (node.neighbourNodes == null) { node.edgeCosts = Array.Empty<float>(); continue; }
            node.edgeCosts = new float[node.neighbourNodes.Length];
            for (int j = 0; j < node.neighbourNodes.Length; j++)
            {
                GhostNode nn = node.neighbourNodes[j];
                if (nn == null)
                { 
                    node.edgeCosts[j] = Mathf.Infinity; 
                    continue; 
                }
                // must perform twice in total, because don't know node's index in nn.edgecosts
                float cost = Vector3.Distance(nn.transform.position, node.transform.position);
                node.edgeCosts[j] = cost;
            }
        }

    }

    [ContextMenu("Build and Validate Rooms/Nodes")] // gives editor button
    private void ValidateRooms()
    {
        BuildRooms();
        
        ValidateLinks();
        ValidatePartners();

        Debug.Log("Finished validating rooms.");
    }


    private void ValidatePartners()
    {
        //check portal nodes
        // - partner is set, partner.partner == this, partern in neighbour nodes, partern.roomID != roomID    
        int numIssues = 0;

        foreach (GhostNode node in FindObjectsByType<GhostNode>(FindObjectsSortMode.None))
        {
            if (!node.isPortalNode) continue;
            GhostNode partner = node.partner;

            if (partner == null)
            {
                Debug.LogWarning($"{node.name} has empty null partner", node);
                numIssues++;
                continue;
            }

            if (partner == node)
            {
                Debug.LogWarning($"{node.name} lists self as partner", node);
                numIssues++;
                continue;
            }

            if (partner.partner != node)
            {
                Debug.LogWarning($"{partner.name} does not have partner {node.name} as partner", node);
                numIssues++;
            }

            if (!partner.isPortalNode)
            {
                Debug.LogWarning($"partner {partner.name} is not a portal node", node);
                numIssues++;
            }

            if (node.neighbourNodes == null || Array.IndexOf(node.neighbourNodes, partner) == -1)
            {
                Debug.LogWarning($"{node.name} does not have partern in neighbours", node);
                numIssues++;
            }
            
            if (partner.roomID == node.roomID)
            {
                Debug.LogWarning($"{node.name} and {partner.name} are both in roomID {node.roomID}", node);
                numIssues++;
            }
        }    
        Debug.Log($"ValidatePartners done with numissues: {numIssues}.");
    }
    
    private void ValidateLinks()
    {
        int numIssues = 0;
        foreach (GhostNode node in FindObjectsByType<GhostNode>(FindObjectsSortMode.None))
        {
            if (node.neighbourNodes == null) continue;
            foreach (GhostNode nn in node.neighbourNodes)
            {
                if (nn == null)
                {
                    Debug.LogWarning($"{node.name} has empty null neighbour slot", node); 
                    numIssues++; continue;
                }
                
                if (nn == node)
                {
                    Debug.LogWarning($"{node.name} lists self as neighbour", node); 
                    numIssues++; continue;
                }
                
                if (nn.neighbourNodes == null || Array.IndexOf(nn.neighbourNodes, node) < 0)
                {
                    Debug.LogWarning($"Oneway link w/ {node.name} to {nn.name}", node);
                    numIssues++;
                }

                if (nn.index < 0 || nn.index >= allNodes.Length || allNodes[nn.index] != nn)
                {
                    Debug.LogWarning($"{node.name} neighbhours {nn.name}, which isn't in the graph, maybe inactive node?", node);
                }
            }
        }
        Debug.Log($"ValidateLinks done with numissues: {numIssues}. ");
    }
    
    

    public static void RecAddToRoom(GhostNode node, int _roomID)
    {
        // recursively add each nearby to group, without crossing a portal into its partner
        // only call for initialisation of graph

        // If already in graph, skip
        if (node.roomID != -1)
            return;

        AddNodeToRoom(node, _roomID);
        node.roomID = _roomID;

        if (node.neighbourNodes == null) return;
        foreach (GhostNode neighbourNode in node.neighbourNodes)
        {
            if (neighbourNode == null || neighbourNode.roomID != -1) continue;
            if (node.isPortalNode && neighbourNode == node.partner) continue; // door edge
            RecAddToRoom(neighbourNode, _roomID);
        }
    }

    public static void AddRoom()
    {
        GhostNode[][] newRooms = new GhostNode[roomGraph.Length + 1][];
        Array.Copy(roomGraph, newRooms, roomGraph.Length);
        newRooms[roomGraph.Length] = Array.Empty<GhostNode>();
        roomGraph = newRooms;
    }

    public static void AddNodeToRoom(GhostNode node, int roomID)
    {
        if (roomGraph.Length <= roomID) // not enough rooms, add room
        {
            AddRoom();
            AddNodeToRoom(node, roomID);
            return;    
        }
            
        GhostNode[] room = roomGraph[roomID];
        GhostNode[] newRoom =  new GhostNode[room.Length + 1];
        Array.Copy(room, newRoom, room.Length);
        newRoom[room.Length] = node;
        roomGraph[roomID] = newRoom;
    }
}