using UnityEngine;

/// <summary>
/// Node for ghost to navigate through room via
/// MUST be child of room object
/// 
/// Add slight random offset for variance?
/// </summary>


public class GhostNode : MonoBehaviour
{
    public GhostNode[] neighbourNodes;
    public int roomID { get; internal set; } = -1;
    [field: SerializeField]
    [Tooltip("If it represents location of a portal")]
    public bool isPortalNode { get; private set; }
    
    [Tooltip("Coinciding portal nodes are partners")]
    public GhostNode partner;

    [Tooltip("ignore, checks if valid")]
    public bool isValidated;
}