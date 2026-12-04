using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using Unity.XR.CoreUtils;

/// <summary>
/// Turns the plane it is attached to into a one-way mirror. Renders a planar reflection per eye (so it is
/// correct in stereo VR), only while the mirror is in view and in front of the player, and shows the avatar's
/// head in the reflection even though the head is hidden for the local player.
/// </summary>
[RequireComponent(typeof(Renderer))]
public class RooMirror : MonoBehaviour
{
    public enum FacingAxis { Up, Down, Forward, Back, Right, Left }

    [Header("Setup")]
    [SerializeField, Tooltip("Assigned automatically when the component is added.")]
    private Shader mirrorShader;
    [SerializeField, Tooltip("Defaults to the main camera / XR Origin camera.")]
    private Camera viewerCamera;
    [SerializeField, Tooltip("Defaults to the RooVRAvatar in the scene.")]
    private RooVRAvatar avatar;
    [SerializeField, Tooltip("Which local axis of this object points out of the mirror. A Unity Plane faces Up, a Quad faces Back.")]
    private FacingAxis mirrorFacing = FacingAxis.Up;

    [Header("Quality / performance")]
    [SerializeField] private LayerMask reflectedLayers = ~0;
    [SerializeField, Range(0.25f, 1f), Tooltip("Reflection texture size relative to the headset's eye texture.")]
    private float textureResolutionScale = 0.5f;
    [SerializeField, Tooltip("The mirror stops rendering beyond this distance (meters).")]
    private float maxRenderDistance = 8f;
    [SerializeField, Tooltip("Frees the reflection textures after the mirror has been out of view this long.")]
    private float releaseAfterHiddenSeconds = 3f;
    [SerializeField] private float clipPlaneOffset = 0.01f;
    [SerializeField] private Color tint = Color.white;

    private static readonly int LeftTexId = Shader.PropertyToID("_LeftEyeTex");
    private static readonly int RightTexId = Shader.PropertyToID("_RightEyeTex");
    private static readonly int TintId = Shader.PropertyToID("_Tint");

    private Renderer m_renderer;
    private Material m_material;
    private Camera m_mirrorCamera;
    private readonly RenderTexture[] m_eyeTextures = new RenderTexture[2];
    private int m_texWidth, m_texHeight;
    private float m_lastRenderTime = -100f;
    private readonly List<XRDisplaySubsystem> m_displays = new List<XRDisplaySubsystem>();
    private readonly Plane[] m_leftFrustum = new Plane[6];
    private readonly Plane[] m_rightFrustum = new Plane[6];
    private readonly UniversalRenderPipeline.SingleCameraRequest m_request = new UniversalRenderPipeline.SingleCameraRequest();

    private void Awake()
    {
        m_renderer = GetComponent<Renderer>();

        if (mirrorShader == null)
        {
            Debug.LogError("RooMirror: assign the 'Portals/MirrorSurface' shader.", this);
            enabled = false;
            return;
        }

        m_material = new Material(mirrorShader) { name = "RooMirror (Instance)" };
        m_material.SetColor(TintId, tint);
        m_renderer.sharedMaterial = m_material;
        m_renderer.shadowCastingMode = ShadowCastingMode.Off;
        m_renderer.receiveShadows = false;

        GameObject cameraObject = new GameObject(name + " Mirror Camera") { hideFlags = HideFlags.HideAndDontSave };
        m_mirrorCamera = cameraObject.AddComponent<Camera>();
        m_mirrorCamera.enabled = false;
        m_mirrorCamera.allowMSAA = false;
        m_mirrorCamera.allowHDR = false;

        UniversalAdditionalCameraData data = m_mirrorCamera.GetUniversalAdditionalCameraData();
        data.allowXRRendering = false;
        data.renderShadows = false;
        data.renderPostProcessing = false;
        data.requiresColorOption = CameraOverrideOption.Off;
        data.requiresDepthOption = CameraOverrideOption.Off;
        data.antialiasing = AntialiasingMode.None;
    }

    private void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;

    private void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;

    private void Update()
    {
        if (m_eyeTextures[0] != null && Time.time - m_lastRenderTime > releaseAfterHiddenSeconds)
        {
            ReleaseTextures();
        }
    }

    private Vector3 Normal
    {
        get
        {
            switch (mirrorFacing)
            {
                case FacingAxis.Down: return -transform.up;
                case FacingAxis.Forward: return transform.forward;
                case FacingAxis.Back: return -transform.forward;
                case FacingAxis.Right: return transform.right;
                case FacingAxis.Left: return -transform.right;
                default: return transform.up;
            }
        }
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (!ResolveReferences() || cam != viewerCamera || !m_renderer.enabled)
        {
            return;
        }

        Vector3 normal = Normal;
        Vector3 viewerPos = cam.transform.position;

        // One-way: nothing to render when the viewer is behind the mirror or far away.
        if (Vector3.Dot(viewerPos - transform.position, normal) <= 0f ||
            m_renderer.bounds.SqrDistance(viewerPos) > maxRenderDistance * maxRenderDistance)
        {
            return;
        }

        bool stereo = XRSettings.enabled && cam.stereoEnabled;
        Matrix4x4 leftView = stereo ? cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left) : cam.worldToCameraMatrix;
        Matrix4x4 leftProj = stereo ? cam.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) : cam.projectionMatrix;
        Matrix4x4 rightView = stereo ? cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right) : leftView;
        Matrix4x4 rightProj = stereo ? cam.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right) : leftProj;

        GeometryUtility.CalculateFrustumPlanes(leftProj * leftView, m_leftFrustum);
        bool visible = GeometryUtility.TestPlanesAABB(m_leftFrustum, m_renderer.bounds);
        if (!visible && stereo)
        {
            GeometryUtility.CalculateFrustumPlanes(rightProj * rightView, m_rightFrustum);
            visible = GeometryUtility.TestPlanesAABB(m_rightFrustum, m_renderer.bounds);
        }

        if (!visible || !EnsureTextures(cam))
        {
            return;
        }

        if (!RenderPipeline.SupportsRenderRequest(m_mirrorCamera, m_request))
        {
            Debug.LogError("RooMirror: the active render pipeline does not support render requests.", this);
            enabled = false;
            return;
        }

        m_lastRenderTime = Time.time;
        m_mirrorCamera.cullingMask = reflectedLayers;
        m_mirrorCamera.nearClipPlane = cam.nearClipPlane;
        m_mirrorCamera.farClipPlane = cam.farClipPlane;

        if (avatar != null)
        {
            avatar.SetHeadVisible(true);
        }

        RenderEye(0, leftView, leftProj, normal);
        if (stereo)
        {
            RenderEye(1, rightView, rightProj, normal);
        }

        if (avatar != null)
        {
            avatar.RestoreHeadVisibility();
        }
    }

    private void RenderEye(int eye, Matrix4x4 view, Matrix4x4 projection, Vector3 normal)
    {
        Vector3 planePos = transform.position;
        float d = -Vector3.Dot(normal, planePos) - clipPlaneOffset;
        Matrix4x4 reflection = CalculateReflectionMatrix(new Vector4(normal.x, normal.y, normal.z, d));

        Matrix4x4 camToWorld = view.inverse;
        Vector3 eyePos = camToWorld.GetColumn(3);
        Vector3 eyeForward = -camToWorld.GetColumn(2);
        Vector3 eyeUp = camToWorld.GetColumn(1);

        Transform camT = m_mirrorCamera.transform;
        camT.SetPositionAndRotation(
            reflection.MultiplyPoint(eyePos),
            Quaternion.LookRotation(reflection.MultiplyVector(eyeForward), reflection.MultiplyVector(eyeUp)));

        m_mirrorCamera.worldToCameraMatrix = view * reflection;
        m_mirrorCamera.projectionMatrix = projection;

        // Keep only what is in front of the mirror so nothing behind the wall shows up.
        Vector4 clipPlane = CameraSpacePlane(m_mirrorCamera.worldToCameraMatrix, planePos, normal);
        m_mirrorCamera.projectionMatrix = m_mirrorCamera.CalculateObliqueMatrix(clipPlane);

        m_mirrorCamera.targetTexture = m_eyeTextures[eye];
        m_request.destination = m_eyeTextures[eye];

        // The reflection matrix flips handedness, so triangle winding has to be flipped too.
        GL.invertCulling = true;
        RenderPipeline.SubmitRenderRequest(m_mirrorCamera, m_request);
        GL.invertCulling = false;
    }

    private Vector4 CameraSpacePlane(Matrix4x4 worldToCamera, Vector3 pos, Vector3 normal)
    {
        Vector3 offsetPos = pos + normal * clipPlaneOffset;
        Vector3 cpos = worldToCamera.MultiplyPoint(offsetPos);
        Vector3 cnormal = worldToCamera.MultiplyVector(normal).normalized;
        return new Vector4(cnormal.x, cnormal.y, cnormal.z, -Vector3.Dot(cpos, cnormal));
    }

    private static Matrix4x4 CalculateReflectionMatrix(Vector4 plane)
    {
        Matrix4x4 m = Matrix4x4.identity;
        m.m00 = 1f - 2f * plane.x * plane.x;
        m.m01 = -2f * plane.x * plane.y;
        m.m02 = -2f * plane.x * plane.z;
        m.m03 = -2f * plane.w * plane.x;
        m.m10 = -2f * plane.y * plane.x;
        m.m11 = 1f - 2f * plane.y * plane.y;
        m.m12 = -2f * plane.y * plane.z;
        m.m13 = -2f * plane.w * plane.y;
        m.m20 = -2f * plane.z * plane.x;
        m.m21 = -2f * plane.z * plane.y;
        m.m22 = 1f - 2f * plane.z * plane.z;
        m.m23 = -2f * plane.w * plane.z;
        return m;
    }

    private bool ResolveReferences()
    {
        if (viewerCamera == null)
        {
            viewerCamera = Camera.main;
            if (viewerCamera == null)
            {
                XROrigin origin = FindFirstObjectByType<XROrigin>();
                viewerCamera = origin != null ? origin.Camera : null;
            }
        }

        if (avatar == null)
        {
            avatar = FindFirstObjectByType<RooVRAvatar>();
        }

        return viewerCamera != null;
    }

    private bool TryGetEyeSize(Camera cam, out int w, out int h)
    {
        w = h = 0;

        m_displays.Clear();
        SubsystemManager.GetSubsystems(m_displays);
        foreach (XRDisplaySubsystem display in m_displays)
        {
            if (!display.running || display.GetRenderPassCount() == 0)
            {
                continue;
            }

            display.GetRenderPass(0, out XRDisplaySubsystem.XRRenderPass pass);
            RenderTextureDescriptor desc = pass.renderTargetDesc;
            if (desc.width > 0 && desc.height > 0)
            {
                w = desc.width;
                h = desc.height;
                return true;
            }
        }

        if (XRSettings.enabled)
        {
            w = XRSettings.eyeTextureWidth;
            h = XRSettings.eyeTextureHeight;
            return w > 0 && h > 0;
        }

        w = cam.pixelWidth;
        h = cam.pixelHeight;
        return w > 0 && h > 0;
    }

    private bool EnsureTextures(Camera cam)
    {
        if (!TryGetEyeSize(cam, out int w, out int h))
        {
            return false;
        }

        w = Mathf.Max(1, Mathf.RoundToInt(w * textureResolutionScale));
        h = Mathf.Max(1, Mathf.RoundToInt(h * textureResolutionScale));

        if (m_eyeTextures[0] != null && w == m_texWidth && h == m_texHeight)
        {
            return true;
        }

        ReleaseTextures();
        m_texWidth = w;
        m_texHeight = h;

        for (int e = 0; e < 2; e++)
        {
            m_eyeTextures[e] = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32) { name = "RooMirror Eye " + e };
            m_eyeTextures[e].Create();
        }

        m_material.SetTexture(LeftTexId, m_eyeTextures[0]);
        m_material.SetTexture(RightTexId, m_eyeTextures[1]);
        return true;
    }

    private void ReleaseTextures()
    {
        for (int e = 0; e < 2; e++)
        {
            if (m_eyeTextures[e] == null)
            {
                continue;
            }

            if (m_mirrorCamera != null && m_mirrorCamera.targetTexture == m_eyeTextures[e])
            {
                m_mirrorCamera.targetTexture = null;
            }

            m_eyeTextures[e].Release();
            Destroy(m_eyeTextures[e]);
            m_eyeTextures[e] = null;
        }

        if (m_material != null)
        {
            m_material.SetTexture(LeftTexId, null);
            m_material.SetTexture(RightTexId, null);
        }
    }

    private void OnDestroy()
    {
        ReleaseTextures();

        if (m_mirrorCamera != null)
        {
            Destroy(m_mirrorCamera.gameObject);
        }

        if (m_material != null)
        {
            Destroy(m_material);
        }
    }
}
