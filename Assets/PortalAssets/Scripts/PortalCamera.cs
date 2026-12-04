using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using RenderPipeline = UnityEngine.Rendering.RenderPipelineManager;

public class PortalCamera : MonoBehaviour
{
    [SerializeField] private Portal[] portals = new Portal[2];
    [SerializeField] private Camera portalCamera;
    [SerializeField] private int iterations = 2;
    [SerializeField, Range(0.25f, 1f)]
    [Tooltip("Portal texture dimensions relative to the main eye texture.")]
    private float textureResolutionScale = 1f;
    [Range(0f, 60f)]
    [Tooltip("Extra visibility angle in degrees around each eye's view. Larger values reduce popping but render more portals.")]
    public float extraVisibilityFov = 15f;

    private static readonly int LeftTexId = Shader.PropertyToID("_LeftEyeTex");
    private static readonly int RightTexId = Shader.PropertyToID("_RightEyeTex");
    private static readonly int ForcedEyeId = Shader.PropertyToID("_ForcedEye");

    // [portal index, eye index]
    private RenderTexture[,] eyeTextures;
    private Camera mainCamera;
    private int texWidth, texHeight;
    private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
    private readonly Plane[] leftFrustum = new Plane[6];
    private readonly Plane[] rightFrustum = new Plane[6];
    private readonly UniversalRenderPipeline.SingleCameraRequest renderRequest = new UniversalRenderPipeline.SingleCameraRequest();
    private bool[] visiblePortals;

    private void Awake()
    {
        mainCamera = GetComponent<Camera>();

        portalCamera.enabled = false;
        portalCamera.GetUniversalAdditionalCameraData().allowXRRendering = false;

        eyeTextures = new RenderTexture[portals.Length, 2];
        visiblePortals = new bool[portals.Length];
    }

    private void OnEnable() => RenderPipeline.beginCameraRendering += UpdateCamera;
    private void OnDisable() => RenderPipeline.beginCameraRendering -= UpdateCamera;

    private void UpdateCamera(ScriptableRenderContext src, Camera cam)
    {
        if (cam != mainCamera) return; // ignore portalCamera, scene view, etc.

        bool stereo = XRSettings.enabled && mainCamera.stereoEnabled;
        Matrix4x4 leftView = stereo ? mainCamera.GetStereoViewMatrix(Camera.StereoscopicEye.Left)
                                    : mainCamera.worldToCameraMatrix;
        Matrix4x4 leftProjection = stereo ? mainCamera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left)
                                          : mainCamera.projectionMatrix;
        Matrix4x4 rightView = stereo ? mainCamera.GetStereoViewMatrix(Camera.StereoscopicEye.Right) : leftView;
        Matrix4x4 rightProjection = stereo ? mainCamera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right)
                                           : leftProjection;

        CalculateVisibilityFrustum(leftProjection, leftView, leftFrustum);
        if (stereo) CalculateVisibilityFrustum(rightProjection, rightView, rightFrustum);

        bool anyVisible = false;
        for (int p = 0; p < portals.Length; ++p)
        {
            Renderer portalRenderer = portals[p].Renderer;
            visiblePortals[p] = portalRenderer.enabled && portalRenderer.gameObject.activeInHierarchy &&
                (mainCamera.cullingMask & (1 << portalRenderer.gameObject.layer)) != 0 &&
                (IntersectsVisibilityFrustum(leftFrustum, portalRenderer.bounds) ||
                 (stereo && IntersectsVisibilityFrustum(rightFrustum, portalRenderer.bounds)));
            anyVisible |= visiblePortals[p];
        }

        if (!anyVisible || !EnsureTextures()) return;

        if (!UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(portalCamera, renderRequest))
        {
            Debug.LogError("The active render pipeline does not support portal camera render requests.", this);
            enabled = false;
            return;
        }

        Matrix4x4 leftCamToWorld = leftView.inverse;
        Vector3 leftPos = leftCamToWorld.GetColumn(3);
        Quaternion leftRot = Quaternion.LookRotation(-leftCamToWorld.GetColumn(2), leftCamToWorld.GetColumn(1));
        Matrix4x4 rightCamToWorld = stereo ? rightView.inverse : leftCamToWorld;
        Vector3 rightPos = rightCamToWorld.GetColumn(3);
        Quaternion rightRot = Quaternion.LookRotation(-rightCamToWorld.GetColumn(2), rightCamToWorld.GetColumn(1));

        for (int p = 0; p < portals.Length; p+=2)
        {
            Portal inPortal = portals[p];
            Portal outPortal = portals[p+1];

            if (visiblePortals[p])
            {
                RenderEye(inPortal, outPortal, p, 0, leftPos, leftRot, leftProjection);
                if (stereo) RenderEye(inPortal, outPortal, p, 1, rightPos, rightRot, rightProjection);
            }

            if (visiblePortals[p + 1])
            {
                RenderEye(outPortal, inPortal, p + 1, 0, leftPos, leftRot, leftProjection);
                if (stereo) RenderEye(outPortal, inPortal, p + 1, 1, rightPos, rightRot, rightProjection);
            }
        }
    }

    private void CalculateVisibilityFrustum(Matrix4x4 projection, Matrix4x4 view, Plane[] planes)
    {
        float margin = Mathf.Clamp(extraVisibilityFov, 0f, 60f) * Mathf.Deg2Rad;
        if (margin > 0f && !mainCamera.orthographic)
        {
            float horizontalTangent = (1f + Mathf.Abs(projection.m02)) / Mathf.Abs(projection.m00);
            float verticalTangent = (1f + Mathf.Abs(projection.m12)) / Mathf.Abs(projection.m11);
            float horizontalScale = VisibilityScale(horizontalTangent, margin);
            float verticalScale = VisibilityScale(verticalTangent, margin);
            for (int column = 0; column < 4; ++column)
            {
                projection[0, column] *= horizontalScale;
                projection[1, column] *= verticalScale;
            }
        }
        GeometryUtility.CalculateFrustumPlanes(projection * view, planes);
    }

    private static float VisibilityScale(float tangent, float margin)
    {
        float expandedAngle = Mathf.Min(Mathf.Atan(tangent) + margin, 89f * Mathf.Deg2Rad);
        return Mathf.Min(1f, tangent / Mathf.Tan(expandedAngle));
    }

    private static bool IntersectsVisibilityFrustum(Plane[] planes, Bounds bounds)
    {
        // Ignore the near plane so a portal remains warm while the viewer crosses it.
        for (int i = 0; i < planes.Length; ++i)
        {
            if (i == 4) continue;
            Vector3 normal = planes[i].normal;
            float radius = Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z)));
            if (planes[i].GetDistanceToPoint(bounds.center) + radius < 0f) return false;
        }
        return true;
    }

    private void RenderEye(Portal inPortal, Portal outPortal, int portalIdx,
                           int eyeIdx, Vector3 eyePos, Quaternion eyeRot, Matrix4x4 proj)
    {
        portalCamera.targetTexture = eyeTextures[portalIdx, eyeIdx];
        renderRequest.destination = portalCamera.targetTexture;

        // Tell this portal's material to show the matching eye texture while the
        // (mono) portal camera is rendering nested portals.
        inPortal.Renderer.sharedMaterial.SetFloat(ForcedEyeId, eyeIdx);
        outPortal.Renderer.sharedMaterial.SetFloat(ForcedEyeId, eyeIdx);

        for (int i = iterations - 1; i >= 0; --i)
            RenderIteration(inPortal, outPortal, i, eyePos, eyeRot, proj);

        inPortal.Renderer.sharedMaterial.SetFloat(ForcedEyeId, -1f);
        outPortal.Renderer.sharedMaterial.SetFloat(ForcedEyeId, -1f);
    }

    private void RenderIteration(Portal inPortal, Portal outPortal, int iterationID,
                                 Vector3 startPos, Quaternion startRot, Matrix4x4 eyeProj)
    {
        Transform inT = inPortal.transform;
        Transform outT = outPortal.transform;
        Transform camT = portalCamera.transform;

        camT.SetPositionAndRotation(startPos, startRot);

        for (int i = 0; i <= iterationID; ++i)
        {
            Vector3 relPos = inT.InverseTransformPoint(camT.position);
            relPos = Quaternion.Euler(0f, 180f, 0f) * relPos;
            camT.position = outT.TransformPoint(relPos);

            Quaternion relRot = Quaternion.Inverse(inT.rotation) * camT.rotation;
            relRot = Quaternion.Euler(0f, 180f, 0f) * relRot;
            camT.rotation = outT.rotation * relRot;
        }

        portalCamera.projectionMatrix = eyeProj;

        // Same plane as the original flatscreen code: fixed, no side flipping, no fallback.
        Plane p = new Plane(-outT.forward, outT.position);
        Vector4 clipWorld = new Vector4(p.normal.x, p.normal.y, p.normal.z, p.distance);
        Vector4 clipCam = Matrix4x4.Transpose(Matrix4x4.Inverse(portalCamera.worldToCameraMatrix)) * clipWorld;

        portalCamera.projectionMatrix = portalCamera.CalculateObliqueMatrix(clipCam);

        UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(portalCamera, renderRequest);
    }

    private void OnDestroy()
    {
        if (portalCamera) portalCamera.targetTexture = null;
        if (eyeTextures == null) return;

        foreach (var rt in eyeTextures)
        {
            if (!rt) continue;
            rt.Release();
            Destroy(rt);
        }
    }

    private bool TryGetEyeSize(out int w, out int h)
    {
        w = h = 0;

        // Preferred: ask the XR display subsystem directly.
        displays.Clear();
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays)
        {
            if (!d.running || d.GetRenderPassCount() == 0) continue;

            d.GetRenderPass(0, out XRDisplaySubsystem.XRRenderPass pass);
            var desc = pass.renderTargetDesc;
            if (desc.width > 0 && desc.height > 0)
            {
                w = desc.width;
                h = desc.height;
                return true;
            }
        }

        // Fallback: legacy API, only trust it if it's positive.
        if (XRSettings.enabled && XRSettings.eyeTextureWidth > 0)
        {
            w = XRSettings.eyeTextureWidth;
            h = XRSettings.eyeTextureHeight;
            return true;
        }

        // Flatscreen fallback.
        if (!XRSettings.enabled)
        {
            w = mainCamera.pixelWidth;
            h = mainCamera.pixelHeight;
            return w > 0 && h > 0;
        }

        return false; // XR not ready yet
    }

    private bool EnsureTextures()
    {
        if (!TryGetEyeSize(out int w, out int h)) return false;
        w = Mathf.Max(1, Mathf.RoundToInt(w * textureResolutionScale));
        h = Mathf.Max(1, Mathf.RoundToInt(h * textureResolutionScale));
        if (eyeTextures[0, 0] != null && w == texWidth && h == texHeight) return true;

        texWidth = w;
        texHeight = h;

        for (int p = 0; p < portals.Length; p++)
        {
            for (int e = 0; e < 2; e++)
            {
                if (eyeTextures[p, e] != null)
                {
                    eyeTextures[p, e].Release();
                    Destroy(eyeTextures[p, e]);
                }

                eyeTextures[p, e] = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                eyeTextures[p, e].Create();
            }

            var mat = portals[p].Renderer.material;
            mat.SetTexture(LeftTexId, eyeTextures[p, 0]);
            mat.SetTexture(RightTexId, eyeTextures[p, 1]);
            mat.SetFloat(ForcedEyeId, -1f);
        }
        return true;
    }
}