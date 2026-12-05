using UnityEngine;

/// <summary>
/// Ghost's script
/// either follows nodes, chases, or doesn't move
/// udpates target constantly
/// </summary>

public class Ghost : MonoBehaviour
{
    [Tooltip("Which node group it can access. 0 gives all nodes")]
    [SerializeField] private int group;

    [Header("Movement")] 
    [SerializeField] private float maxSpeed = 2f;
    [SerializeField] private float maxAccel = 4f;
    [SerializeField] private float arriveRadius = 0.3f;
    
    [Header("Chase stuff")]
    [SerializeField, Tooltip("How often to check for clear line to player")]
    private float sightCheckInterval = 0.1f;
    [SerializeField, Tooltip("how long to wait before going bakc to graph if can't see player")]
    private float loseSightDelay = 0.25f;

    private bool chasing;
    private float nextSightCheck;
    private float lastSeen;

    [SerializeField, Tooltip("How often to retry when stopped")]
    private float retryInterval = 0.25f;

    private DistanceField field;
    private int room = -1;
    private GhostNode current; // node last arrived at
    private GhostNode target; // if null, is stopped. node ghost is going to
    private Vector3 velocity;
    private float nextRetry;
    
    private void Start()
    {
        field = RoomGrapher.GetField(group);
        room = RoomGrapher.RoomGrapherInstance.FindRoomOf(transform.position);
        target = JoinGraph();
    }
   
    private void Update()
    {
        float dt = Time.deltaTime;
        UpdateChaseState();

        Vector3 desired = chasing ? ChaseDesired() : GraphDesired();

        velocity = Vector3.MoveTowards(velocity, desired, maxAccel * dt);
        transform.position += velocity * dt;

        // turn ghost
        if (velocity.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.Slerp(transform.rotation,
                Quaternion.LookRotation(velocity), 1f - Mathf.Exp(-6f * dt));
    }
    
    
    // switches fromto chasing off graph and following graph.
    private void UpdateChaseState()
    {
        // if not in player room, stop chasing off graph
        if (room < 0 || room != RoomGrapher.PlayerRoomID)
        {
            if (chasing) StopChasing();
            return;
        }

        if (Time.time < nextSightCheck) 
            return;
        nextSightCheck = Time.time + sightCheckInterval;

        if (CanReach(RoomGrapher.PlayerTarget))
        {
            chasing = true;
            lastSeen = Time.time;
        }
        else if (chasing && Time.time - lastSeen > loseSightDelay)
        {
            StopChasing();
        }
    }

    private void StopChasing()
    {
        chasing = false;
        current = null; // better than last node
        target = JoinGraph();
    }

    // chase to player, off of graph
    private Vector3 ChaseDesired()
    {
        Vector3 to = RoomGrapher.PlayerTarget - transform.position;
        float dist = to.magnitude;
        if (dist < 0.001f) 
            return Vector3.zero; // stops
        return (to / dist * Mathf.Min(maxSpeed, dist * 2f)); // slows down closer
    }

    // move thru on graph. returns movement to do and updates vars
    private Vector3 GraphDesired()
    {
        // retry for target if stopped
        if (target == null && Time.time >= nextRetry)
        {
            nextRetry = Time.time + retryInterval;
            target = current != null ? NextFrom(current) : JoinGraph(); // rejoins graph if off graph
        }
        if (target == null) 
            return Vector3.zero; // no target

        
        Vector3 to = target.transform.position - transform.position;
        if (to.sqrMagnitude < arriveRadius * arriveRadius)
        {
            // arrived at node
            current = target;
            target = NextFrom(current);
            return Vector3.zero;
        }
        // movement
        return to.normalized * maxSpeed;
    }
    
    
    
    // checks if ghost can go straight to a point
    private bool CanReach(Vector3 to)
    {
        Vector3 from = transform.position;
        Vector3 dir = to - from;
        float dist = dir.magnitude;
        if (dist < 0.001f) //should already be at
            return true;
        return !Physics.SphereCast(from, RoomGrapher.GhostRadius, dir / dist, out _, dist,
            RoomGrapher.WallMask, QueryTriggerInteraction.Ignore);
    }
    
    // get node with minimal flyto distance and distance to player
    // null if nothing reachable or everything is inf
    private GhostNode JoinGraph()
    {
        if (room < 0 || field == null) return null;

        GhostNode best = null;
        float bestCost = Mathf.Infinity;
        foreach (GhostNode node in RoomGrapher.RoomGraph[room])
        {
            float cost = Vector3.Distance(transform.position, node.transform.position) + field.dist[node.index];
            if (cost >= bestCost) 
                continue;
            if (!CanReach(node.transform.position)) 
                continue;
            bestCost = cost;
            best = node;
        }
        return best;
    }
    
    
    private GhostNode ChooseNext(GhostNode u)
    {
        GhostNode[] nbrs = u.neighbourNodes;
        if (nbrs == null) 
            return null;

        GhostNode best = null;
        float bestCost = Mathf.Infinity;
        for (int j = 0; j < nbrs.Length; j++)
        {
            GhostNode v = nbrs[j];
            if (v == null) 
                continue;
            if (v == u.Partner && !(field.IsAllowed(u) && field.IsAllowed(v)))
                continue;
           
            float cost = u.edgeCosts[j] + field.dist[v.index]; // dist to neighbour + dist from it to player
            if (cost < bestCost)
            {
                bestCost = cost; best = v;
            }
        }

        // no route or u is end of route, ie all other neighbours are worse than it
        if (float.IsPositiveInfinity(bestCost) || bestCost > field.dist[u.index] + 0.01f)
            return null;
        return best;
    }
    
    
    // teleport thru portal at this node
    private bool TeleportThrough(GhostNode portalNode)
    {
        Teleporter tp = portalNode.GetComponent<Teleporter>();
        if (tp == null || tp.LinkedPortal == null) 
            return false; // validation prevents? this

        Quaternion turn = tp.LinkedPortal.transform.rotation * Quaternion.Inverse(tp.transform.rotation);
        transform.position = portalNode.transform.position; // for no offset
        tp.Teleport(transform, true);
        velocity = turn * velocity;
        return true;
    }

    // is at "from". chooses next node and teleports if goes thru door
    private GhostNode NextFrom(GhostNode from)
    {
        GhostNode next = ChooseNext(from);
        if (next == null || next != from.Partner)
            return next;

        if (!TeleportThrough(from))
            return null;

        current = next; // now standing at partner portal
        room = next.roomID;
        next = ChooseNext(current);

        return next == current.Partner ? null : next;
    }
    
    
    // debug visuals TODO fix when chasing or doesn't matter 
    private void OnDrawGizmos()
    {
        if (!Application.isPlaying) 
            return;
        
        if (target != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position, target.transform.position);
        }
        
        if (current != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(current.transform.position, arriveRadius);
        }
    }
}
