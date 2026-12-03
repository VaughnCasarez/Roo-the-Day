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
    [SerializeField] private bool logEyeSeparation = false;

    private static readonly int LeftTexId = Shader.PropertyToID("_LeftEyeTex");
    private static readonly int RightTexId = Shader.PropertyToID("_RightEyeTex");
    private static readonly int ForcedEyeId = Shader.PropertyToID("_ForcedEye");

    private struct EyeData
    {
        public Vector3 pos;
        public Quaternion rot;
        public Matrix4x4 proj;
    }

    private RenderTexture[,] eyeTextures;   // [portal, eye]
    private Material[] portalMats;
    private Camera mainCamera;
    private int texWidth, texHeight;

    private readonly EyeData[] eyes = new EyeData[2];
    private readonly Plane[] frustum = new Plane[6];
    private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();

    private void Awake()
    {
        mainCamera = GetComponent<Camera>();

        portalCamera.enabled = false;
        portalCamera.stereoTargetEye = StereoTargetEyeMask.None;

        eyeTextures = new RenderTexture[portals.Length, 2];
        portalMats = new Material[portals.Length];
    }

    private void OnEnable() => RenderPipeline.beginCameraRendering += UpdateCamera;
    private void OnDisable() => RenderPipeline.beginCameraRendering -= UpdateCamera;

    private void UpdateCamera(ScriptableRenderContext src, Camera cam)
    {
        if (cam != mainCamera) return;
        if (!EnsureTextures()) return;

        bool stereo = XRSettings.enabled && mainCamera.stereoEnabled;
        int eyeCount = stereo ? 2 : 1;

        // Fetch each eye once per frame.
        for (int e = 0; e < eyeCount; e++)
            eyes[e] = GetEye(e, !stereo);

        if (stereo && logEyeSeparation)
            Debug.Log($"Eye separation: {Vector3.Distance(eyes[0].pos, eyes[1].pos):F4} m");

        for (int p = 0; p + 1 < portals.Length; p += 2)
        {
            for (int s = 0; s < 2; s++)
            {
                int inIdx = p + s;
                int outIdx = p + 1 - s;

                for (int e = 0; e < eyeCount; e++)
                {
                    if (CanSee(eyes[e].pos, eyes[e].rot, eyes[e].proj, portals[inIdx]))
                        RenderEye(inIdx, outIdx, e, src);
                }
            }
        }
    }

    // ---------- Eye data ----------

    private EyeData GetEye(int eyeIdx, bool mono)
    {
        Matrix4x4 view, proj;

        if (mono)
        {
            view = mainCamera.worldToCameraMatrix;
            proj = mainCamera.projectionMatrix;
        }
        else if (!TryGetXRMatrices(eyeIdx, out view, out proj))
        {
            var eye = eyeIdx == 0 ? Camera.StereoscopicEye.Left : Camera.StereoscopicEye.Right;
            view = mainCamera.GetStereoViewMatrix(eye);
            proj = mainCamera.GetStereoProjectionMatrix(eye);
        }

        Matrix4x4 c2w = view.inverse;
        return new EyeData
        {
            pos = c2w.GetColumn(3),
            rot = Quaternion.LookRotation(-c2w.GetColumn(2), c2w.GetColumn(1)),
            proj = proj
        };
    }

    private bool TryGetXRMatrices(int eyeIdx, out Matrix4x4 view, out Matrix4x4 proj)
    {
        view = proj = Matrix4x4.identity;

        displays.Clear();
        SubsystemManager.GetSubsystems(displays);

        foreach (var d in displays)
        {
            if (!d.running || d.GetRenderPassCount() == 0) continue;

            d.GetRenderPass(0, out var pass);
            var usedPass = pass;
            int paramIdx = eyeIdx;

            // Multi-pass: one pass per eye, one parameter each.
            if (pass.GetRenderParameterCount() < 2)
            {
                if (d.GetRenderPassCount() <= eyeIdx) continue;
                d.GetRenderPass(eyeIdx, out usedPass);
                paramIdx = 0;
            }

            if (paramIdx >= usedPass.GetRenderParameterCount()) continue;

            usedPass.GetRenderParameter(mainCamera, paramIdx, out var rp);
            view = rp.view;
            proj = rp.projection;
            return true;
        }
        return false;
    }

    // ---------- Visibility ----------

    private bool CanSee(Vector3 pos, Quaternion rot, Matrix4x4 proj, Portal portal)
    {
        // Portal.cs treats local z > 0 as "behind" the portal, so the viewable side is z < 0.
        if (portal.transform.InverseTransformPoint(pos).z > 0f) return false;

        Matrix4x4 view = Matrix4x4.Scale(new Vector3(1, 1, -1)) *
                         Matrix4x4.TRS(pos, rot, Vector3.one).inverse;
        GeometryUtility.CalculateFrustumPlanes(proj * view, frustum);
        return GeometryUtility.TestPlanesAABB(frustum, portal.Renderer.bounds);
    }

    // ---------- Rendering ----------

    private void RenderEye(int inIdx, int outIdx, int eyeIdx, ScriptableRenderContext src)
    {
        EyeData eye = eyes[eyeIdx];

        portalCamera.targetTexture = eyeTextures[inIdx, eyeIdx];

        // Nested portals seen by the (mono) portal camera must show this eye's texture.
        portalMats[inIdx].SetFloat(ForcedEyeId, eyeIdx);
        portalMats[outIdx].SetFloat(ForcedEyeId, eyeIdx);

        for (int i = iterations - 1; i >= 0; --i)
            RenderIteration(portals[inIdx], portals[outIdx], i, eye.pos, eye.rot, eye.proj, src);

        portalMats[inIdx].SetFloat(ForcedEyeId, -1f);
        portalMats[outIdx].SetFloat(ForcedEyeId, -1f);
    }

    private void RenderIteration(Portal inPortal, Portal outPortal, int iterationID,
                                 Vector3 startPos, Quaternion startRot, Matrix4x4 eyeProj,
                                 ScriptableRenderContext src)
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

        Plane p = new Plane(-outT.forward, outT.position);
        Vector4 clipWorld = new Vector4(p.normal.x, p.normal.y, p.normal.z, p.distance);
        Vector4 clipCam = Matrix4x4.Transpose(Matrix4x4.Inverse(portalCamera.worldToCameraMatrix)) * clipWorld;

        portalCamera.projectionMatrix = portalCamera.CalculateObliqueMatrix(clipCam);

        UniversalRenderPipeline.RenderSingleCamera(src, portalCamera);
    }

    // ---------- Textures ----------

    private void OnDestroy()
    {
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

        if (XRSettings.enabled && XRSettings.eyeTextureWidth > 0)
        {
            w = XRSettings.eyeTextureWidth;
            h = XRSettings.eyeTextureHeight;
            return true;
        }

        if (!XRSettings.enabled)
        {
            w = mainCamera.pixelWidth;
            h = mainCamera.pixelHeight;
            return w > 0 && h > 0;
        }

        return false;
    }

    private bool EnsureTextures()
    {
        if (!TryGetEyeSize(out int w, out int h)) return false;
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

            portalMats[p] = portals[p].Renderer.material; // instance created once, reused everywhere
            portalMats[p].SetTexture(LeftTexId, eyeTextures[p, 0]);
            portalMats[p].SetTexture(RightTexId, eyeTextures[p, 1]);
            portalMats[p].SetFloat(ForcedEyeId, -1f);
        }
        return true;
    }
}