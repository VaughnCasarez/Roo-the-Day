using System;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;

// two portals link together to make one door. one door has two-way to two rooms
// non-convex rooms are split by pathfinding helpher nodes also considered in graph of ghost movement
// pathfinding:
//      add distance of nodes (including those linked through portals)
//      know distance between nodes + distance from player to nearest portal for optimal path
// ghost navigates according to path's portals

// update most efficient path when player is visible etc?


// 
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
    [SerializeField] private float PortalCost = 0.5f; // higher cost would make ghsots use longer paths and fewer portals depending on layou
    //must be positive, otherwise considers going back thru portal
    
    [Header("Player")]
    [SerializeField] private XROrigin player;
    [SerializeField, Tooltip("subtracts from camera position")] Vector3 playerOffset = new Vector3(0f, 0.3f, 0f);
    public static int PlayerRoomID = -1; // set in start

    [SerializeField] private LayerMask wallMask;
    [SerializeField] private float ghostRadius = 0.3f;
    public static LayerMask WallMask => RoomGrapherInstance ? RoomGrapherInstance.wallMask : default;
    public static float GhostRadius => RoomGrapherInstance ? RoomGrapherInstance.ghostRadius : 0.3f;
    [SerializeField] private float rebuildInterval = 0.5f;
    [SerializeField, Tooltip("which group to show node labels of")]
    private int groupToDebug;
    
    public static Vector3 PlayerTarget { get; private set; }  // offset target from player to cast to
    public static readonly Dictionary<int, DistanceField> DistFields = new Dictionary<int, DistanceField>();

    private int lastBuiltRoom = -1;
    private float nextRebuild;

    public void UpdatePlayerTarget() => PlayerTarget = player.Camera.transform.position - playerOffset;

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
        UpdatePlayerTarget();

        PlayerRoomID =  FindRoomOf(PlayerTarget);
        RebuildFields();
    }

    private void Update()
    {
        UpdatePlayerTarget();
        if (PlayerRoomID != lastBuiltRoom || Time.time > nextRebuild)
            RebuildFields();
    }
    
    public static DistanceField GetField(int group) => DistFields.TryGetValue(group,  out DistanceField field) ? field 
        : DistFields.TryGetValue(0, out DistanceField field2) ? field2 : null;
    
    public static int DebugGroup => RoomGrapherInstance ? RoomGrapherInstance.groupToDebug : 0;

    
    //check player doesn't have wallmask assigned to itself
    private void ValidatePlayer()
    {
        if (player == null)
        {
            Debug.LogError($"Player not specified for {this.name}");
            return;
        }
        Collider[] cols = player.GetComponentsInChildren<Collider>(true);
        foreach (Collider col in cols)
        {
            int layer = col.gameObject.layer;
            if ((wallMask.value & (1 << layer)) != 0)
            {
                Debug.LogError($"Player collider {col.name} has wallmask layer assigned to it", col);
            }
        }
    }

    // Find which room point is in based on which node is closest and linecastable w/ no wall interefering
    public int FindRoomOf(Vector3 pos)
    {
        float shortestDistance = float.MaxValue;
        int nearestNodeInd = -1;

        foreach (GhostNode node in AllNodes)
        {
            float dist = Vector3.Distance(node.transform.position, pos); 
            if (dist <= shortestDistance
                && !Physics.Linecast(node.transform.position, pos, wallMask.value, QueryTriggerInteraction.Ignore)) // ignore trigger
            {
                shortestDistance = dist;
                nearestNodeInd = node.index;
            }           
        }

        if (nearestNodeInd < 0)
        {
            Debug.LogWarning($"No nearest node found for position {pos}", this);
            return -1; 
        }
        return AllNodes[nearestNodeInd].roomID;
    }
    

    private void BuildRooms()
    {
        RoomGraph = new GhostNode[0][]; // reset rooms for new build
        
        // wipe roomIDs to not skip nodes with roomID
        GhostNode[] nodes = FindObjectsByType<GhostNode>(FindObjectsSortMode.None);
        foreach (GhostNode node in nodes)
        {
            node.roomID = -1;
            node.Partner = node.FindPartner();
        }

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

                if (nn == node.Partner)
                {
                    node.edgeCosts[j] = PortalCost;
                    continue;
                }
                // must perform twice in total, because don't know node's index in nn.edgecosts
                float distCost = Vector3.Distance(nn.transform.position, node.transform.position);
                node.edgeCosts[j] = distCost;
            }
        }
        
        BuildGroupFields();
    }

    // Get whether node is visible to each group. i.e. separate them into groups
    private void BuildGroupFields()
    {
        DistFields.Clear();
        HashSet<int> allowanceGroups = new HashSet<int>();
        allowanceGroups.Add(0); // to run the loop below at least once
        
        // get all the group numbers that exist
        foreach (GhostNode node in AllNodes)
        {
            if (node.visibilityToGhosts == null) continue;
            foreach (int i in node.visibilityToGhosts)
                allowanceGroups.Add(i); 
        }
           

        // For each group, visible nodes
        foreach(int g in allowanceGroups)
        {
            bool[] allowanceForGroup = new bool[AllNodes.Length];
            
            for (int n = 0; n < AllNodes.Length; n++)
            {
                GhostNode node = AllNodes[n];
                // Check if node is visible in that group
                if (node.visibilityToGhosts == null
                    || node.visibilityToGhosts.Length == 0
                    || node.visibilityToGhosts.Contains(0)
                    || node.visibilityToGhosts.Contains(g) )
                    allowanceForGroup[n] = true;
            }
            
            DistanceField newField = new DistanceField(g,  allowanceForGroup);
            DistFields.Add(g, newField);
        }
    }

    // rebuild the distance fields and time tracking when to rebuild
    private void RebuildFields()
    {
        lastBuiltRoom = PlayerRoomID;
        nextRebuild = Time.time + rebuildInterval;
        if (PlayerRoomID < 0) 
            return;
        foreach (DistanceField field in DistFields.Values)
        {
            field.Build(PlayerTarget, PlayerRoomID, ghostRadius, wallMask);
        }
    }
    
    [ContextMenu("Build and Validate Rooms & Nodes")] // gives editor button
    private void ValidateRooms()
    {
        ValidatePlayer();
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
            GhostNode partner = node.Partner;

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

            if (partner.Partner != node)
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
            if (neighbourNode == node.Partner) continue; // door edge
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
    
    // show player target, room
    private void OnDrawGizmos()
    {
        if (!Application.isPlaying || player == null) return;

        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(PlayerTarget, ghostRadius);

        #if UNITY_EDITOR
                UnityEditor.Handles.Label(PlayerTarget + Vector3.up * (ghostRadius + 0.1f), $"room {PlayerRoomID}");
        #endif
    }
}