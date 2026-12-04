using UnityEngine;

    /// <summary>
    /// Per ghost group (different accesses to nodes), shortest distance from each node to player via djikstra
    /// </summary>
    
public class DistanceField
{
    public readonly int group;
    public readonly float[] dist;     // dist[node.index] = shortest path from node to player
    private readonly bool[] visited;
    private readonly bool[] allowed;  // allowed[node.index] = field's group may use the portal

    public DistanceField(int group, bool[] allowed)
    {
        this.group = group;
        this.allowed = allowed;
        dist = new float[allowed.Length];
        visited = new bool[allowed.Length];
        for (int i = 0; i < dist.Length; i++) 
            dist[i] = Mathf.Infinity;
    }

    public bool IsAllowed(GhostNode node)
    {
        return allowed[node.index];
    }

    public void Build(Vector3 playerTarget, int playerRoom, float ghostRadius, LayerMask wallMask)
    {
        GhostNode[] nodes = RoomGrapher.AllNodes;

        // reset distances
        for (int i = 0; i < nodes.Length; i++)
        {
            dist[i] = Mathf.Infinity;
            visited[i] = false;
        }
        
        if (playerRoom < 0 || playerRoom >= RoomGrapher.RoomGraph.Length) 
            return;

        // Seed the distances for nodes that can see player.
        GhostNode[] room = RoomGrapher.RoomGraph[playerRoom];
        bool anySeed = false;
        foreach (GhostNode node in room)
        {
            Vector3 from = node.transform.position;
            Vector3 toPlayer = playerTarget - from;
            float _dist= toPlayer.magnitude;

            if (_dist > 0.001f 
                && Physics.SphereCast(from, ghostRadius, toPlayer / _dist, out _,
                    _dist,wallMask, QueryTriggerInteraction.Ignore))
                continue; // not clear path

            dist[node.index] = _dist;
            anySeed = true;
        }

        // If no nodes can see player, set naive distance as heuristic
        if (!anySeed)
        {
            Debug.LogWarning($"No node in room {playerRoom} can reach the player directly. Seeding by plain distance. Consider adding a node there.");
            foreach (GhostNode node in room)
                dist[node.index] = Vector3.Distance(node.transform.position, playerTarget);
        }

        // Dijkstra
        while (true)
        {
            int bestInd = -1;
            float best = Mathf.Infinity;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (!visited[i] && dist[i] < best)
                {
                    best = dist[i]; 
                    bestInd = i; 
                }
            }
            if (bestInd < 0) break; // can't reach whats left

            visited[bestInd] = true;
            GhostNode bestNode = nodes[bestInd];
            GhostNode[] nbrs = bestNode.neighbourNodes;
            if (nbrs == null) 
                continue;

            for (int j = 0; j < nbrs.Length; j++)
            {
                GhostNode nn = nbrs[j];
                if (nn == null) 
                    continue;
                int nnInd = nn.index;
                if (visited[nnInd]) 
                    continue;

                // check for if allowed to use the portal node here
                if (nn == bestNode.Partner && !(allowed[bestInd] && allowed[nnInd])) 
                    continue;

                float alt = dist[bestInd] + bestNode.edgeCosts[j];
                // update distance if shorter
                if (alt < dist[nnInd]) 
                    dist[nnInd] = alt;
            }
        }
    }
}