using System;
using UnityEngine;
using System.Collections.Generic;
using Unity.XR.CoreUtils;

// two portals link together to make one door. one door has two-way to two rooms
// non-convex rooms are split by pathfinding helpher nodes also considered in graph of ghost movement
// pathfinding:
//      add distance of nodes (including those linked through portals)
//      know distance between nodes + distance from player to nearest portal for optimal path
// ghost navigates according to path's portals

// update most efficient path when player is visible etc?


// TODO
// player room tracking
// - track room passing, shows player in which roomID when player goes thru portal node. also for ghost
// - ghost abandons graph node paths when can move straight to player at any point
//      - must be in same room
//      - spherecast to project ghost thru path
//      - to rejoin graph: 
//          - when ghost cant see player
//          - ie goes back to normal movement rather than 
//  - if no node can see player just use regular distance? should avoid node placement that causes this


[DefaultExecutionOrder(-100)] // make run first
public class RoomGrapher : MonoBehaviour
{
    public static RoomGrapher RoomGrapherInstance { get; private set; }
    public static GhostNode[][] RoomGraph = new GhostNode[0][];
    public static GhostNode[] AllNodes;
    public static float PortalCost; // higher cost would make ghsots use longer paths and fewer portals depending on layou
    
    [Header("Player")]
    [SerializeField] private XROrigin player;
    Vector3 playerOffset = new Vector3(0f, 0.3f, 0f);
    public static int PlayerRoomID = -1; // set in start

    [SerializeField] private LayerMask wallMask;
    private float ghostRadius = 0.3f; // TODO clean up hardcoded radius
    [SerializeField] private float rebuildInterval = 0.5f;
    [SerializeField, Tooltip("which group to show node labels of")]
    private int groupToDebug;
    
    public static Vector3 PlayerTarget { get; private set; }  // offset target from player to cast to
    public static readonly Dictionary<int, DistanceField> fields = new Dictionary<int, DistanceField>();

    private int lastBuiltRoom = -1;
    private float nextRebuild;
    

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
        // Find which room player is in based on which node is closest
        float shortestDistance = float.MaxValue;
        GhostNode nearestNode = null;
        Vector3 playerPos = player.Camera.transform.position;

        foreach (GhostNode node in AllNodes)
        {
            float dist = Vector3.Distance(node.transform.position, playerPos); 
            if (dist <= shortestDistance
                && !Physics.Linecast(node.transform.position, playerPos, wallMask.value))
            {
                shortestDistance = dist;
                nearestNode = node;
            }           
        }
       
        if (nearestNode == null) 
            Debug.LogWarning($"No nearest node found for {player.name}", nearestNode);
        else
            PlayerRoomID = nearestNode.roomID;
        
        PlayerTarget = player.Camera.transform.position - 
    }

    private void BuildRooms()
    {
        RoomGraph = new GhostNode[0][]; // reset rooms for new build
        
        // wipe roomIDs to not skip nodes with roomID
        GhostNode[] nodes = FindObjectsByType<GhostNode>(FindObjectsSortMode.None);
        foreach (GhostNode node in nodes) node.roomID = -1;

        foreach (GhostNode node in nodes)
        {
            // if not in roomgraph, begin recursion and increment room size. 
            if (node.roomID != -1)
                continue;

            AddRoom(); // for next group
            int roomID = RoomGraph.Length - 1;
            RecAddToRoom(node, roomID);
        }

        // set full nodes list, index nodes, and create costs. costs do assume non convex shape between nodes- uses straight lines
        AllNodes = nodes;
        for (int i = 0; i < AllNodes.Length; i++)
        {
            GhostNode node = AllNodes[i];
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

                if (node.IsPortalNode && nn == node.partner)
                {
                    node.edgeCosts[j] = PortalCost;
                    continue;
                }
                // must perform twice in total, because don't know node's index in nn.edgecosts
                float distCost = Vector3.Distance(nn.transform.position, node.transform.position);
                node.edgeCosts[j] = distCost;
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
            if (!node.IsPortalNode) continue;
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

            if (!partner.IsPortalNode)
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

                if (nn.index < 0 || nn.index >= AllNodes.Length || AllNodes[nn.index] != nn)
                {
                    Debug.LogWarning($"{node.name} neighbhors {nn.name}, which isn't in the graph, maybe inactive node?", node);
                    numIssues++;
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
            if (node.IsPortalNode && neighbourNode == node.partner) continue; // door edge
            RecAddToRoom(neighbourNode, _roomID);
        }
    }

    public static void AddRoom()
    {
        GhostNode[][] newRooms = new GhostNode[RoomGraph.Length + 1][];
        Array.Copy(RoomGraph, newRooms, RoomGraph.Length);
        newRooms[RoomGraph.Length] = Array.Empty<GhostNode>();
        RoomGraph = newRooms;
    }

    public static void AddNodeToRoom(GhostNode node, int roomID)
    {
        if (RoomGraph.Length <= roomID) // not enough rooms, add room
        {
            AddRoom();
            AddNodeToRoom(node, roomID);
            return;    
        }
            
        GhostNode[] room = RoomGraph[roomID];
        GhostNode[] newRoom =  new GhostNode[room.Length + 1];
        Array.Copy(room, newRoom, room.Length);
        newRoom[room.Length] = node;
        RoomGraph[roomID] = newRoom;
    }
}