using UnityEngine;
using UnityEngine.InputSystem;
using Unity.XR.CoreUtils;

/// <summary>
/// Drives the Roo avatar from the VR rig: the head bone follows the headset, the arms are solved with a
/// two-bone IK so the wrists follow the controllers, and the body turns to follow where the head looks.
/// Works with the generic-rig FBX as is (bones are found by name, no Animator or Animation Rigging needed).
/// </summary>
[DefaultExecutionOrder(1000)]
public class RooVRAvatar : MonoBehaviour
{
    [Header("Tracking targets (auto-found on the XR Origin when empty)")]
    [SerializeField] private Transform headTarget;
    [SerializeField] private Transform leftHandTarget;
    [SerializeField] private Transform rightHandTarget;

    [Header("Hands")]
    [Tooltip("Wrist position relative to the controller, in controller space.")]
    [SerializeField] private Vector3 leftHandPositionOffset = new Vector3(0f, 0f, -0.1f);
    [SerializeField] private Vector3 rightHandPositionOffset = new Vector3(0f, 0f, -0.1f);
    [Tooltip("Hand bone rotation relative to the controller. Use 'Calibrate Hand Offsets' if the hands look twisted.")]
    [SerializeField] private Vector3 leftHandRotationOffset = new Vector3(90f, 0f, 0f);
    [SerializeField] private Vector3 rightHandRotationOffset = new Vector3(90f, 0f, 0f);

    [Header("Finger curl (grip curls middle/ring/pinky/thumb, trigger curls the index)")]
    [SerializeField] private bool curlFingers = true;
    [Tooltip("Local axis each finger bone rotates around to curl. If fingers bend sideways or backwards, try another axis or flip its sign.")]
    [SerializeField] private Vector3 fingerCurlAxis = new Vector3(1f, 0f, 0f);
    [SerializeField] private Vector3 thumbCurlAxis = new Vector3(0f, 0f, 1f);
    [Tooltip("Max curl in degrees for the first, second and third finger joints.")]
    [SerializeField] private Vector3 fingerCurlAngles = new Vector3(60f, 80f, 60f);
    [SerializeField] private Vector3 thumbCurlAngles = new Vector3(25f, 35f, 35f);
    [SerializeField] private float curlSpeed = 15f;

    [Header("Body")]
    [Tooltip("Hides the head bone (and everything under it) so the camera isn't inside the head.")]
    [SerializeField] private bool hideHeadForLocalPlayer = true;
    [Tooltip("Scales the avatar once so its eye height matches the player's standing eye height.")]
    [SerializeField] private bool matchPlayerHeight = true;
    [Tooltip("Rotate this if the model doesn't face the way you look (degrees around Y).")]
    [SerializeField] private float modelYawOffset = 0f;
    [Tooltip("The body starts turning once the head is turned more than this from it.")]
    [SerializeField] private float bodyYawLimit = 45f;
    [SerializeField] private float bodyTurnSpeed = 240f;

    private Transform m_root;
    private XROrigin m_origin;

    private Transform m_head, m_eyeL, m_eyeR;
    private Arm m_left, m_right;

    private Quaternion m_headBindLocalRot;
    private Quaternion m_headToRoot;
    private Vector3 m_eyeLocalToHead;
    private Vector3 m_baseScale;
    private float m_bindEyeHeight;
    private float m_bindLossyScale;
    private float m_bodyYaw;
    private bool m_initialized;
    private float m_heightCalibrateTime = -1f;

    private class Finger
    {
        public Transform[] joints = new Transform[3];
        public Quaternion[] bind = new Quaternion[3];
        public bool isThumb;
        public bool usesTrigger;
    }

    private class Arm
    {
        public Transform upper, mid, hand;
        public Quaternion upperBind, midBind;
        public float side; // -1 left, +1 right (in avatar space)
        public Finger[] fingers;
        public InputAction grip, trigger;
        public float gripValue, triggerValue;
    }

    private void Awake()
    {
        m_root = transform;
        m_baseScale = m_root.localScale;
        m_bindLossyScale = Mathf.Max(0.0001f, m_root.lossyScale.y);

        // An Animator would overwrite the bones we drive.
        Animator animator = GetComponent<Animator>();
        if (animator != null)
        {
            animator.enabled = false;
        }

        m_head = FindBone("Head");
        m_eyeL = FindBone("Eye.L");
        m_eyeR = FindBone("Eye.R");
        m_left = CreateArm("Arm.L", "Elbow.L", "Wrist.L", -1f);
        m_right = CreateArm("Arm.R", "Elbow.R", "Wrist.R", 1f);

        if (m_head == null || m_left == null || m_right == null)
        {
            Debug.LogError("RooVRAvatar: couldn't find the Head / Arm / Elbow / Wrist bones under " + name, this);
            enabled = false;
            return;
        }

        m_headBindLocalRot = m_head.localRotation;
        m_headToRoot = Quaternion.Inverse(m_root.rotation) * m_head.rotation;

        Vector3 eyeWorld = (m_eyeL != null && m_eyeR != null)
            ? (m_eyeL.position + m_eyeR.position) * 0.5f
            : m_head.position;
        m_eyeLocalToHead = Quaternion.Inverse(m_head.rotation) * (eyeWorld - m_head.position);
        m_bindEyeHeight = Mathf.Max(0.1f, eyeWorld.y - m_root.position.y);
    }

    private void OnEnable()
    {
        Application.onBeforeRender += OnBeforeRender;
        EnableInput(m_left, "LeftHand");
        EnableInput(m_right, "RightHand");
    }

    private void OnDisable()
    {
        Application.onBeforeRender -= OnBeforeRender;
        DisableInput(m_left);
        DisableInput(m_right);
    }

    private static void EnableInput(Arm arm, string hand)
    {
        if (arm == null || arm.grip != null)
        {
            return;
        }

        arm.grip = new InputAction("Grip", InputActionType.Value, "<XRController>{" + hand + "}/grip");
        arm.trigger = new InputAction("Trigger", InputActionType.Value, "<XRController>{" + hand + "}/trigger");
        arm.grip.Enable();
        arm.trigger.Enable();
    }

    private static void DisableInput(Arm arm)
    {
        if (arm == null || arm.grip == null)
        {
            return;
        }

        arm.grip.Dispose();
        arm.trigger.Dispose();
        arm.grip = null;
        arm.trigger = null;
    }

    private void UpdateFingers(Arm arm)
    {
        if (arm.fingers == null)
        {
            return;
        }

        float gripTarget = arm.grip != null ? arm.grip.ReadValue<float>() : 0f;
        float triggerTarget = arm.trigger != null ? arm.trigger.ReadValue<float>() : 0f;
        float t = 1f - Mathf.Exp(-curlSpeed * Time.deltaTime);
        arm.gripValue = Mathf.Lerp(arm.gripValue, gripTarget, t);
        arm.triggerValue = Mathf.Lerp(arm.triggerValue, triggerTarget, t);

        foreach (Finger finger in arm.fingers)
        {
            float curl = finger.usesTrigger ? arm.triggerValue : arm.gripValue;
            Vector3 axis = finger.isThumb ? thumbCurlAxis : fingerCurlAxis;
            Vector3 angles = finger.isThumb ? thumbCurlAngles : fingerCurlAngles;

            for (int i = 0; i < 3; i++)
            {
                if (finger.joints[i] != null)
                {
                    finger.joints[i].localRotation = finger.bind[i] * Quaternion.AngleAxis(angles[i] * curl, axis);
                }
            }
        }
    }

    private Finger[] CreateFingers(string suffix)
    {
        string[] names = { "ThumbFinger", "IndexFinger", "MiddleFinger", "RingFinger", "PinkyFinger" };
        Finger[] fingers = new Finger[names.Length];

        for (int f = 0; f < names.Length; f++)
        {
            Finger finger = new Finger { isThumb = f == 0, usesTrigger = f == 1 };

            for (int j = 0; j < 3; j++)
            {
                Transform bone = FindBone(names[f] + (j + 1) + suffix);
                finger.joints[j] = bone;
                finger.bind[j] = bone != null ? bone.localRotation : Quaternion.identity;
            }

            fingers[f] = finger;
        }

        return fingers;
    }

    private void OnBeforeRender()
    {
        UpdateAvatar();
    }

    private void LateUpdate()
    {
        UpdateAvatar();
    }

    private void UpdateAvatar()
    {
        if (!ResolveTargets())
        {
            return;
        }

        if (!m_initialized)
        {
            m_bodyYaw = HeadYaw();
            m_heightCalibrateTime = Time.time + 1f;
            m_initialized = true;
        }

        if (matchPlayerHeight && m_heightCalibrateTime > 0f && Time.time >= m_heightCalibrateTime)
        {
            CalibrateHeight();
            m_heightCalibrateTime = -1f;
        }

        ResetToBindPose();
        UpdateBodyYaw();

        m_root.rotation = Quaternion.Euler(0f, m_bodyYaw + modelYawOffset, 0f);

        Quaternion headFrame = headTarget.rotation * Quaternion.Euler(0f, modelYawOffset, 0f);
        m_head.rotation = headFrame * m_headToRoot;
        m_head.localScale = hideHeadForLocalPlayer ? Vector3.zero : Vector3.one;

        // Move the body so the eyes sit exactly at the camera horizontally; the feet stay on the rig's floor.
        float floorY = m_origin != null ? m_origin.Origin.transform.position.y : headTarget.position.y;
        m_root.position = new Vector3(m_root.position.x, floorY, m_root.position.z);

        Vector3 eyeWorld = m_head.position + m_head.rotation * (m_eyeLocalToHead * (m_root.lossyScale.y / m_bindLossyScale));
        Vector3 delta = headTarget.position - eyeWorld;
        m_root.position += new Vector3(delta.x, 0f, delta.z);

        SolveArm(m_left, leftHandTarget, leftHandPositionOffset, leftHandRotationOffset);
        SolveArm(m_right, rightHandTarget, rightHandPositionOffset, rightHandRotationOffset);

        if (curlFingers)
        {
            UpdateFingers(m_left);
            UpdateFingers(m_right);
        }
    }

    private bool ResolveTargets()
    {
        if (headTarget != null && leftHandTarget != null && rightHandTarget != null)
        {
            return true;
        }

        if (m_origin == null)
        {
            m_origin = GetComponentInParent<XROrigin>();
            if (m_origin == null)
            {
                m_origin = FindFirstObjectByType<XROrigin>();
            }
        }

        if (m_origin == null)
        {
            return false;
        }

        if (headTarget == null && m_origin.Camera != null)
        {
            headTarget = m_origin.Camera.transform;
        }

        if (leftHandTarget == null)
        {
            leftHandTarget = FindController(m_origin.transform, "Left");
        }

        if (rightHandTarget == null)
        {
            rightHandTarget = FindController(m_origin.transform, "Right");
        }

        return headTarget != null && leftHandTarget != null && rightHandTarget != null;
    }

    private static Transform FindController(Transform origin, string side)
    {
        string exact = side + " Controller";
        Transform fallback = null;

        foreach (Transform t in origin.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == exact)
            {
                return t;
            }

            if (fallback == null && t.name.Contains(exact) && !t.name.Contains("Stabilized") && !t.name.Contains("Teleport"))
            {
                fallback = t;
            }
        }

        return fallback;
    }

    private float HeadYaw()
    {
        Vector3 forward = Vector3.ProjectOnPlane(headTarget.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.01f)
        {
            // Looking straight up or down: use the top of the head instead.
            forward = Vector3.ProjectOnPlane(headTarget.up, Vector3.up);
        }

        return forward.sqrMagnitude < 0.0001f ? m_bodyYaw : Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }

    private void UpdateBodyYaw()
    {
        float headYaw = HeadYaw();
        float diff = Mathf.DeltaAngle(m_bodyYaw, headYaw);

        if (Mathf.Abs(diff) > bodyYawLimit)
        {
            // Keep the head inside the limit, then settle the body toward the head.
            m_bodyYaw = headYaw - Mathf.Sign(diff) * bodyYawLimit;
        }
        else
        {
            m_bodyYaw = Mathf.MoveTowardsAngle(m_bodyYaw, headYaw, bodyTurnSpeed * 0.25f * Time.deltaTime);
        }
    }

    private void ResetToBindPose()
    {
        m_head.localRotation = m_headBindLocalRot;
        m_left.upper.localRotation = m_left.upperBind;
        m_left.mid.localRotation = m_left.midBind;
        m_right.upper.localRotation = m_right.upperBind;
        m_right.mid.localRotation = m_right.midBind;
    }

    private void SolveArm(Arm arm, Transform target, Vector3 posOffset, Vector3 rotOffset)
    {
        Vector3 targetPos = target.TransformPoint(posOffset);
        Quaternion targetRot = target.rotation * Quaternion.Euler(rotOffset);

        Vector3 shoulder = arm.upper.position;
        float a = Vector3.Distance(shoulder, arm.mid.position);
        float b = Vector3.Distance(arm.mid.position, arm.hand.position);

        Vector3 toTarget = targetPos - shoulder;
        float d = Mathf.Clamp(toTarget.magnitude, 0.0001f, (a + b) * 0.999f);
        Vector3 u = toTarget.sqrMagnitude > 0.000001f ? toTarget.normalized : m_root.forward;

        // Elbow hint: down, slightly back and outward, relative to the body.
        Vector3 hint = -m_root.up * 0.6f - m_root.forward * 0.3f + m_root.right * arm.side * 0.4f;
        Vector3 pole = Vector3.ProjectOnPlane(hint, u);
        if (pole.sqrMagnitude < 0.0001f)
        {
            pole = Vector3.ProjectOnPlane(-m_root.up, u);
        }
        pole.Normalize();

        float x = (a * a - b * b + d * d) / (2f * d);
        float h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
        Vector3 elbow = shoulder + u * x + pole * h;
        Vector3 wrist = shoulder + u * d;

        arm.upper.rotation = Quaternion.FromToRotation(arm.mid.position - shoulder, elbow - shoulder) * arm.upper.rotation;
        arm.mid.rotation = Quaternion.FromToRotation(arm.hand.position - arm.mid.position, wrist - arm.mid.position) * arm.mid.rotation;
        arm.hand.rotation = targetRot;
    }

    private void CalibrateHeight()
    {
        if (headTarget == null || m_origin == null)
        {
            return;
        }

        float playerEyeHeight = headTarget.position.y - m_origin.Origin.transform.position.y;
        if (playerEyeHeight < 0.5f)
        {
            return;
        }

        m_root.localScale = m_baseScale * (playerEyeHeight / m_bindEyeHeight);
    }

    [ContextMenu("Recalibrate Height")]
    private void RecalibrateHeight()
    {
        CalibrateHeight();
    }

    /// <summary>
    /// Play mode with the headset on: hold both controllers out to the sides in the same pose as the model's
    /// bind pose (arms straight out) and run this. It stores the hand rotation offsets in the Inspector fields;
    /// copy the component values before leaving Play mode to keep them.
    /// </summary>
    [ContextMenu("Calibrate Hand Offsets")]
    private void CalibrateHandOffsets()
    {
        if (!Application.isPlaying || !ResolveTargets())
        {
            Debug.LogWarning("RooVRAvatar: run 'Calibrate Hand Offsets' in Play mode with the rig tracking.", this);
            return;
        }

        ResetToBindPose();
        m_root.rotation = Quaternion.Euler(0f, HeadYaw() + modelYawOffset, 0f);

        leftHandRotationOffset = (Quaternion.Inverse(leftHandTarget.rotation) * m_left.hand.rotation).eulerAngles;
        rightHandRotationOffset = (Quaternion.Inverse(rightHandTarget.rotation) * m_right.hand.rotation).eulerAngles;

        Debug.Log("RooVRAvatar hand rotation offsets -> left " + leftHandRotationOffset + ", right " + rightHandRotationOffset, this);
    }

    private Arm CreateArm(string upper, string mid, string hand, float side)
    {
        Transform u = FindBone(upper);
        Transform m = FindBone(mid);
        Transform h = FindBone(hand);

        if (u == null || m == null || h == null)
        {
            return null;
        }

        return new Arm
        {
            upper = u,
            mid = m,
            hand = h,
            upperBind = u.localRotation,
            midBind = m.localRotation,
            side = side,
            fingers = CreateFingers(side < 0f ? ".L" : ".R")
        };
    }

    private Transform FindBone(string boneName)
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == boneName)
            {
                return t;
            }
        }

        return null;
    }
}
