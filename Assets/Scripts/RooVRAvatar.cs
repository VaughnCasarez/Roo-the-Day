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

    [Header("Legs (procedural walk: feet plant on the floor and step as you move or turn)")]
    [SerializeField] private bool animateLegs = true;
    [Tooltip("How far (meters) a planted foot can get from its resting spot before it steps.")]
    [SerializeField] private float stepDistance = 0.28f;
    [SerializeField] private float stepHeight = 0.08f;
    [SerializeField] private float stepDuration = 0.22f;
    [Tooltip("Steps land this many seconds ahead of the current movement.")]
    [SerializeField] private float stepLeadTime = 0.2f;
    [SerializeField] private float maxStepReach = 0.45f;

    [Header("Posture (squat and bend over)")]
    [SerializeField] private bool followPosture = true;
    [Tooltip("Head height drop (meters) ignored before the body reacts, to avoid jitter.")]
    [SerializeField] private float postureDeadZone = 0.04f;
    [Tooltip("Largest hip drop as a fraction of leg length (squat depth).")]
    [Range(0.1f, 0.9f)] [SerializeField] private float maxSquatFraction = 0.6f;
    [Tooltip("Head pitch (degrees looking down) where a height drop starts counting as bending over instead of squatting.")]
    [SerializeField] private float bendPitchStart = 20f;
    [SerializeField] private float bendPitchFull = 55f;
    [SerializeField] private float maxLeanAngle = 85f;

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

    private class Leg
    {
        public Transform upper, mid, foot;
        public Quaternion upperBind, midBind, footBind, footRootRotation;
        public Vector3 homeLocal;
        public Vector3 planted, stepStart, stepEnd, footPos;
        public float stepT, side;
        public bool stepping, initialized;
    }

    private Transform m_hips, m_spine, m_chest;
    private Vector3 m_hipsBindLocalPos;
    private Quaternion m_hipsBindLocalRot, m_spineBindLocalRot, m_chestBindLocalRot;
    private float m_hipsToHeadLength, m_legLength;

    private Leg m_leftLeg, m_rightLeg;
    private Vector3 m_previousRootPos, m_smoothedVelocity;
    private float m_stillTime;
    private int m_legFrame = -1;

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

        // Lets bone changes made during a camera callback (the mirror showing the head) reach the skinning.
        foreach (SkinnedMeshRenderer skinned in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            skinned.forceMatrixRecalculationPerRender = true;
        }
        m_eyeL = FindBone("Eye.L");
        m_eyeR = FindBone("Eye.R");
        m_left = CreateArm("Arm.L", "Elbow.L", "Wrist.L", -1f);
        m_right = CreateArm("Arm.R", "Elbow.R", "Wrist.R", 1f);
        m_leftLeg = CreateLeg("Leg.L", "Knee.L", "Foot.L", -1f);
        m_rightLeg = CreateLeg("Leg.R", "Knee.R", "Foot.R", 1f);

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

        m_hips = FindBone("Hips");
        m_spine = FindBone("Spine");
        m_chest = FindBone("Chest");
        if (m_hips != null)
        {
            m_hipsBindLocalPos = m_hips.localPosition;
            m_hipsBindLocalRot = m_hips.localRotation;
            m_hipsToHeadLength = Vector3.Distance(m_hips.position, m_head.position);
        }

        if (m_spine != null)
        {
            m_spineBindLocalRot = m_spine.localRotation;
        }

        if (m_chest != null)
        {
            m_chestBindLocalRot = m_chest.localRotation;
        }

        if (m_leftLeg != null)
        {
            m_legLength = Vector3.Distance(m_leftLeg.upper.position, m_leftLeg.mid.position)
                + Vector3.Distance(m_leftLeg.mid.position, m_leftLeg.foot.position);
        }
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
            m_previousRootPos = m_root.position;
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

        // Move the body so the eyes sit exactly at the camera horizontally; the feet stay on the rig's floor.
        float floorY = m_origin != null ? m_origin.Origin.transform.position.y : headTarget.position.y;
        m_root.position = new Vector3(m_root.position.x, floorY, m_root.position.z);

        ApplyPosture();

        // The head is set after the posture so the torso lean doesn't rotate it.
        Quaternion headFrame = headTarget.rotation * Quaternion.Euler(0f, modelYawOffset, 0f);
        m_head.rotation = headFrame * m_headToRoot;
        m_head.localScale = hideHeadForLocalPlayer ? Vector3.zero : Vector3.one;

        Vector3 eyeWorld = m_head.position + m_head.rotation * (m_eyeLocalToHead * (m_root.lossyScale.y / m_bindLossyScale));
        Vector3 delta = headTarget.position - eyeWorld;
        m_root.position += new Vector3(delta.x, 0f, delta.z);

        SolveArm(m_left, leftHandTarget, leftHandPositionOffset, leftHandRotationOffset);
        SolveArm(m_right, rightHandTarget, rightHandPositionOffset, rightHandRotationOffset);

        if (animateLegs && m_leftLeg != null && m_rightLeg != null)
        {
            UpdateLegs();
        }

        if (curlFingers)
        {
            UpdateFingers(m_left);
            UpdateFingers(m_right);
        }
    }

    /// <summary>Lets a mirror show the head for a moment; call RestoreHeadVisibility afterwards.</summary>
    public void SetHeadVisible(bool visible)
    {
        if (m_head != null)
        {
            m_head.localScale = visible ? Vector3.one : Vector3.zero;
        }
    }

    public void RestoreHeadVisibility()
    {
        SetHeadVisible(!hideHeadForLocalPlayer);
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

    // Lowers the hips (squat) and leans the torso (bend over) so the head reaches the camera height.
    // The horizontal eye alignment afterwards moves the whole body so the hips end up behind the head when leaning.
    private void ApplyPosture()
    {
        if (!followPosture || m_hips == null || m_hipsToHeadLength <= 0f)
        {
            return;
        }

        // Wait for the height calibration, otherwise the standing eye height is still the model's default.
        if (matchPlayerHeight && m_heightCalibrateTime > 0f)
        {
            return;
        }

        float scale = m_root.lossyScale.y / m_bindLossyScale;
        float standEye = m_bindEyeHeight * scale;
        float cameraHeight = headTarget.position.y - m_root.position.y;
        float drop = Mathf.Max(0f, standEye - cameraHeight - postureDeadZone);
        if (drop <= 0f)
        {
            return;
        }

        float pitch = Mathf.Asin(Mathf.Clamp(-headTarget.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float bendWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(bendPitchStart, bendPitchFull, pitch));

        float squatDrop = Mathf.Min(drop * (1f - bendWeight), m_legLength * maxSquatFraction * scale);
        float leanDrop = drop - squatDrop;

        m_hips.position -= m_root.up * squatDrop;

        float hipsToHead = m_hipsToHeadLength * scale;
        float cosLean = Mathf.Clamp(1f - leanDrop / hipsToHead, Mathf.Cos(maxLeanAngle * Mathf.Deg2Rad), 1f);
        float lean = Mathf.Acos(cosLean) * Mathf.Rad2Deg;
        if (lean < 0.01f)
        {
            return;
        }

        Vector3 axis = m_root.right;
        m_hips.rotation = Quaternion.AngleAxis(lean * 0.35f, axis) * m_hips.rotation;
        if (m_spine != null)
        {
            m_spine.rotation = Quaternion.AngleAxis(lean * 0.35f, axis) * m_spine.rotation;
        }

        if (m_chest != null)
        {
            m_chest.rotation = Quaternion.AngleAxis(lean * 0.3f, axis) * m_chest.rotation;
        }
    }

    private void ResetToBindPose()
    {
        if (m_hips != null)
        {
            m_hips.localPosition = m_hipsBindLocalPos;
            m_hips.localRotation = m_hipsBindLocalRot;
        }

        if (m_spine != null)
        {
            m_spine.localRotation = m_spineBindLocalRot;
        }

        if (m_chest != null)
        {
            m_chest.localRotation = m_chestBindLocalRot;
        }

        m_head.localRotation = m_headBindLocalRot;
        m_left.upper.localRotation = m_left.upperBind;
        m_left.mid.localRotation = m_left.midBind;
        m_right.upper.localRotation = m_right.upperBind;
        m_right.mid.localRotation = m_right.midBind;

        if (m_leftLeg != null && m_rightLeg != null)
        {
            ResetLeg(m_leftLeg);
            ResetLeg(m_rightLeg);
        }
    }

    private static void ResetLeg(Leg leg)
    {
        leg.upper.localRotation = leg.upperBind;
        leg.mid.localRotation = leg.midBind;
        leg.foot.localRotation = leg.footBind;
    }

    private void SolveArm(Arm arm, Transform target, Vector3 posOffset, Vector3 rotOffset)
    {
        Vector3 targetPos = target.TransformPoint(posOffset);
        Quaternion targetRot = target.rotation * Quaternion.Euler(rotOffset);

        // Elbow hint: down, slightly back and outward, relative to the body.
        Vector3 hint = -m_root.up * 0.6f - m_root.forward * 0.3f + m_root.right * arm.side * 0.4f;
        SolveLimb(arm.upper, arm.mid, arm.hand, targetPos, hint);
        arm.hand.rotation = targetRot;
    }

    // Analytic two-bone IK: puts the end bone at the target (clamped to reach) with the middle joint toward the hint.
    private void SolveLimb(Transform upper, Transform mid, Transform end, Vector3 targetPos, Vector3 hint)
    {
        Vector3 root = upper.position;
        float a = Vector3.Distance(root, mid.position);
        float b = Vector3.Distance(mid.position, end.position);

        Vector3 toTarget = targetPos - root;
        float d = Mathf.Clamp(toTarget.magnitude, 0.0001f, (a + b) * 0.999f);
        Vector3 u = toTarget.sqrMagnitude > 0.000001f ? toTarget.normalized : m_root.forward;

        Vector3 pole = Vector3.ProjectOnPlane(hint, u);
        if (pole.sqrMagnitude < 0.0001f)
        {
            pole = Vector3.ProjectOnPlane(-m_root.up, u);
        }
        pole.Normalize();

        float x = (a * a - b * b + d * d) / (2f * d);
        float h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
        Vector3 joint = root + u * x + pole * h;
        Vector3 endPos = root + u * d;

        upper.rotation = Quaternion.FromToRotation(mid.position - root, joint - root) * upper.rotation;
        mid.rotation = Quaternion.FromToRotation(end.position - mid.position, endPos - mid.position) * mid.rotation;
    }

    private void UpdateLegs()
    {
        // This runs from both LateUpdate and onBeforeRender; only advance the walk state once per frame.
        bool advance = Time.frameCount != m_legFrame;
        m_legFrame = Time.frameCount;

        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        float scale = m_root.lossyScale.y / m_bindLossyScale;
        bool teleported = false;
        bool moving = false;

        if (advance)
        {
            Vector3 velocity = (m_root.position - m_previousRootPos) / dt;
            velocity.y = 0f;
            m_previousRootPos = m_root.position;

            teleported = velocity.magnitude > 8f;
            if (teleported)
            {
                velocity = Vector3.zero;
            }

            m_smoothedVelocity = Vector3.Lerp(m_smoothedVelocity, velocity, 1f - Mathf.Exp(-10f * dt));
            moving = m_smoothedVelocity.magnitude > 0.1f;
            m_stillTime = moving ? 0f : m_stillTime + dt;
        }

        for (int i = 0; i < 2; i++)
        {
            Leg leg = i == 0 ? m_leftLeg : m_rightLeg;
            Leg other = i == 0 ? m_rightLeg : m_leftLeg;

            Vector3 home = m_root.TransformPoint(leg.homeLocal);

            if (advance)
            {
                AdvanceLeg(leg, other, home, dt, scale, teleported, moving);
            }

            leg.planted.y = home.y;
            Vector3 footPos = leg.footPos;
            footPos.y = leg.stepping ? footPos.y : home.y;

            Vector3 hint = m_root.forward + m_root.right * leg.side * 0.1f;
            SolveLimb(leg.upper, leg.mid, leg.foot, footPos, hint);
            leg.foot.rotation = m_root.rotation * leg.footRootRotation;
        }
    }

    private void AdvanceLeg(Leg leg, Leg other, Vector3 home, float dt, float scale, bool teleported, bool moving)
    {
        if (!leg.initialized || teleported)
        {
            leg.planted = home;
            leg.stepping = false;
            leg.initialized = true;
        }

        leg.planted.y = home.y;
        Vector3 flatOffset = Vector3.ProjectOnPlane(leg.planted - home, Vector3.up);

        if (!leg.stepping && !other.stepping)
        {
            bool tooFar = flatOffset.magnitude > stepDistance * scale;
            bool settle = !moving && m_stillTime > 0.15f && flatOffset.magnitude > 0.03f * scale;

            if (tooFar || settle)
            {
                Vector3 lead = Vector3.ClampMagnitude(m_smoothedVelocity * stepLeadTime, maxStepReach * scale);
                leg.stepStart = leg.planted;
                leg.stepEnd = home + (settle ? Vector3.zero : lead);
                leg.stepEnd.y = home.y;
                leg.stepT = 0f;
                leg.stepping = true;
            }
        }

        leg.footPos = leg.planted;
        if (leg.stepping)
        {
            leg.stepT += dt / Mathf.Max(0.05f, stepDuration);
            float t = Mathf.Clamp01(leg.stepT);
            leg.footPos = Vector3.Lerp(leg.stepStart, leg.stepEnd, Mathf.SmoothStep(0f, 1f, t));
            leg.footPos.y += Mathf.Sin(t * Mathf.PI) * stepHeight * scale;

            if (leg.stepT >= 1f)
            {
                leg.stepping = false;
                leg.planted = leg.stepEnd;
                leg.footPos = leg.planted;
            }
        }
    }

    private Leg CreateLeg(string upper, string mid, string foot, float side)
    {
        Transform u = FindBone(upper);
        Transform m = FindBone(mid);
        Transform f = FindBone(foot);

        if (u == null || m == null || f == null)
        {
            return null;
        }

        return new Leg
        {
            upper = u,
            mid = m,
            foot = f,
            upperBind = u.localRotation,
            midBind = m.localRotation,
            footBind = f.localRotation,
            homeLocal = m_root.InverseTransformPoint(f.position),
            footRootRotation = Quaternion.Inverse(m_root.rotation) * f.rotation,
            side = side
        };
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
