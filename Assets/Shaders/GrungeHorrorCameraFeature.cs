using System.Collections.Generic;
using Enemy;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Unified URP Render Graph feature that combines:
/// 1) An optional half-resolution enemy censor mask pass (skipped at 0 ms when no awake
///    <see cref="EnemyCensorTarget"/> is inside the camera frustum).
/// 2) A single fullscreen CRT / NTSC VHS / edge-dither / enemy-proximity-dread / temporal
///    death-datamosh composite pass.
/// Supports quality-tier controls (<see cref="maskResolutionScale"/>, <see cref="enableCensorEdgeBleed"/>,
/// and <see cref="liteMode"/> for Performant tier) as well as the user's streamer-friendly Film Grain toggle.
/// </summary>
public sealed class GrungeHorrorCameraFeature : ScriptableRendererFeature
{
    private static bool filmGrainEnabled = true;
    private static float deathMoshStartTime = -999f;
    private static float deathMoshDuration = 3.15f;
    private static int deathMoshGeneration;

    public static bool FilmGrainEnabled => filmGrainEnabled;

    public static void SetFilmGrainEnabled(bool enabled)
    {
        filmGrainEnabled = enabled;
    }

    public static void TriggerDeathDatamosh(float duration = 3.15f)
    {
        deathMoshStartTime = Time.unscaledTime;
        deathMoshDuration = Mathf.Max(0.4f, duration);
        deathMoshGeneration++;
    }

    public static void ResetDeathDatamosh()
    {
        deathMoshStartTime = -999f;
        deathMoshGeneration++;
    }

    public static float CurrentDeathDatamosh
    {
        get
        {
            if (deathMoshStartTime < 0f) return 0f;
            float elapsed = Time.unscaledTime - deathMoshStartTime;
            if (elapsed < 0f || elapsed >= deathMoshDuration) return 0f;

            // Punchy I-frame drop attack -> sustained P-frame macroblock melt -> smooth spectator handoff release
            float attack = Mathf.Clamp01(elapsed / 0.10f);
            float releaseStart = deathMoshDuration * 0.72f;
            float release = elapsed > releaseStart
                ? 1f - Mathf.SmoothStep(0f, 1f, (elapsed - releaseStart) / Mathf.Max(deathMoshDuration - releaseStart, 0.05f))
                : 1f;
            return Mathf.Clamp01(attack * release);
        }
    }

    [Header("Materials")]
    [SerializeField] private Material passMaterial;
    [SerializeField] private Material censorMaskMaterial;
    [SerializeField, Range(0, 31)] private int censorRenderingLayerIndex = EnemyCensorRegistry.DefaultRenderingLayerIndex;
    [SerializeField] private RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
    [SerializeField] private bool renderInSceneView = true;

    [Header("Performance / Quality Tier")]
    [Tooltip("Resolution scale for the enemy censor mask RT (0.5 = quarter pixel count, ideal for mosaic blocks).")]
    [SerializeField, Range(0.25f, 1f)] private float maskResolutionScale = 0.5f;
    [Tooltip("Enables close-range stepped square edge bleed around heavy-censored parts (HighFidelity).")]
    [SerializeField] private bool enableCensorEdgeBleed = true;
    [Tooltip("Performant tier mode: skips pass completely when calm & no enemy visible; minimal samples when active.")]
    [SerializeField] private bool liteMode = false;

    [Header("Enemy Proximity Dread")]
    [SerializeField, Min(2f)] private float dreadStartDistance = 18f;
    [SerializeField, Min(0.5f)] private float dreadMaxDistance = 3.2f;
    [SerializeField, Range(0f, 1f)] private float chaseDreadBoost = 0.35f;
    [SerializeField, Min(0.5f)] private float dreadAttackSpeed = 5.5f;
    [SerializeField, Min(0.25f)] private float dreadDecaySpeed = 1.6f;

    [Header("Editor Preview")]
    [Tooltip("Preview enemy proximity dread in Edit Mode / Scene View (0 = use real enemy distance).")]
    [SerializeField, Range(0f, 1f)] private float editorPreviewDread = 0f;
    [Tooltip("Preview temporal death datamoshing in Edit Mode / Scene View (0 = off).")]
    [SerializeField, Range(0f, 1f)] private float editorPreviewDatamosh = 0f;

    private EnemyCensorMaskPass censorMaskPass;
    private UnifiedGrungeHorrorPass horrorPass;
    private float smoothedDread;
    private float lastEvalTime = -1f;

    public override void Create()
    {
        censorMaskPass = new EnemyCensorMaskPass
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing
        };
        horrorPass = new UnifiedGrungeHorrorPass
        {
            renderPassEvent = renderPassEvent
        };
        EnemyCensorRegistry.Configure(censorRenderingLayerIndex);
        smoothedDread = 0f;
        lastEvalTime = -1f;
    }

    protected override void Dispose(bool disposing)
    {
        horrorPass?.Dispose();
        base.Dispose(disposing);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (horrorPass == null || censorMaskPass == null || passMaterial == null)
            return;

        EnemyCensorRegistry.Configure(censorRenderingLayerIndex);

        CameraData cameraData = renderingData.cameraData;
        bool isSupportedCamera = cameraData.cameraType == CameraType.Game ||
                                 (renderInSceneView && cameraData.cameraType == CameraType.SceneView);
        if (!isSupportedCamera || cameraData.camera == null)
            return;

        // Skip offscreen render-texture cameras (e.g. radar / portal cameras).
        if (cameraData.cameraType == CameraType.Game && cameraData.camera.targetTexture != null)
            return;

        float dread = ComputeDreadForCamera(cameraData);
        float deathMosh = ComputeDeathDatamosh(cameraData, out float deathMoshElapsed, out int moshGen);
        bool hasVisibleCensor = censorMaskMaterial != null &&
                                EnemyCensorRegistry.HasVisibleTarget(cameraData.camera);

        // On Performant (Lite) tier, skip the entire pass at 0 ms when calm, alive, and no censored enemy is in view.
        if (liteMode && !hasVisibleCensor && dread <= 0.02f && deathMosh <= 0.001f)
            return;

        float heartbeat = ComputeHeartbeatPulse(dread);
        uint censorLayerMask = 1u << censorRenderingLayerIndex;

        // Render the 3D censor mask BEFORE post-processing & upscaling so depth testing matches
        // the pre-upscale scene depth buffer 1:1 under DLSS / FSR / STP.
        if (hasVisibleCensor)
        {
            censorMaskPass.renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            censorMaskPass.Setup(censorMaskMaterial, censorLayerMask, maskResolutionScale);
            renderer.EnqueuePass(censorMaskPass);
        }

        horrorPass.renderPassEvent = renderPassEvent;
        horrorPass.Setup(
            passMaterial,
            hasVisibleCensor,
            enableCensorEdgeBleed && !liteMode,
            liteMode,
            dread,
            heartbeat,
            filmGrainEnabled ? 1f : 0f,
            deathMosh,
            deathMoshElapsed,
            moshGen);

        renderer.EnqueuePass(horrorPass);
    }

    private float ComputeDeathDatamosh(CameraData cameraData, out float elapsed, out int generation)
    {
        if (!Application.isPlaying)
        {
            if (editorPreviewDatamosh > 0.001f)
            {
                elapsed = Mathf.Repeat(Time.realtimeSinceStartup, 3.0f);
                generation = -1;
                return editorPreviewDatamosh;
            }
            elapsed = 0f;
            generation = 0;
            return 0f;
        }

        if (cameraData.cameraType != CameraType.Game)
        {
            elapsed = 0f;
            generation = 0;
            return 0f;
        }

        float live = CurrentDeathDatamosh;
        elapsed = live > 0.001f ? Mathf.Max(0f, Time.unscaledTime - deathMoshStartTime) : 0f;
        generation = deathMoshGeneration;
        return live;
    }

    private float ComputeDreadForCamera(CameraData cameraData)
    {
        Transform camTransform = cameraData.camera.transform;
        float liveDread = EnemyProximityRegistry.EvaluateDread(
            camTransform.position,
            camTransform.forward,
            dreadStartDistance,
            dreadMaxDistance,
            chaseDreadBoost,
            ignoreCameraFacing: cameraData.cameraType == CameraType.SceneView);

        if (!Application.isPlaying)
            return Mathf.Clamp01(Mathf.Max(liveDread, editorPreviewDread));

        if (cameraData.cameraType != CameraType.Game)
            return liveDread;

        float now = Time.unscaledTime;
        float dt = (lastEvalTime >= 0f) ? Mathf.Clamp(now - lastEvalTime, 0f, 0.25f) : 0.016f;
        lastEvalTime = now;

        float speed = liveDread > smoothedDread ? dreadAttackSpeed : dreadDecaySpeed;
        smoothedDread = Mathf.MoveTowards(smoothedDread, liveDread, dt * speed);
        return smoothedDread;
    }

    private static float ComputeHeartbeatPulse(float dread)
    {
        if (dread <= 0.01f)
            return 0f;

        float rate = Mathf.Lerp(1.25f, 2.4f, dread);
        float phase = (Time.realtimeSinceStartup * rate) % 1f;
        float beat1 = Mathf.Exp(-Mathf.Pow((phase - 0.14f) / 0.075f, 2f));
        float beat2 = Mathf.Exp(-Mathf.Pow((phase - 0.32f) / 0.095f, 2f)) * 0.65f;
        return Mathf.Clamp01(beat1 + beat2);
    }

    private sealed class EnemyCensorFrameData : ContextItem
    {
        public TextureHandle maskTexture;
        public bool isValid;

        public override void Reset()
        {
            maskTexture = default;
            isValid = false;
        }
    }

    private sealed class EnemyCensorMaskPass : ScriptableRenderPass
    {
        private static readonly List<ShaderTagId> ShaderTagIds = new()
        {
            new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),
            new ShaderTagId("SRPDefaultUnlit"),
            new ShaderTagId("LightweightForward")
        };

        private static readonly int EnemySceneDepthTexId = Shader.PropertyToID("_EnemySceneDepthTex");
        private static readonly int EnemyDepthScaleBiasId = Shader.PropertyToID("_EnemyDepthScaleBias");

        private Material maskMaterial;
        private uint censorLayerMask;
        private float maskScale;

        private sealed class MaskPassData
        {
            public RendererListHandle rendererListHandle;
            public TextureHandle cameraDepthTexture;
        }

        public EnemyCensorMaskPass()
        {
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Setup(Material maskMat, uint layerMask, float resScale)
        {
            maskMaterial = maskMat;
            censorLayerMask = layerMask;
            maskScale = Mathf.Clamp(resScale, 0.25f, 1f);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (maskMaterial == null || censorLayerMask == 0u)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            if (!resourceData.activeColorTexture.IsValid() || !resourceData.cameraDepthTexture.IsValid())
                return;

            UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();

            TextureDesc maskDesc = resourceData.activeColorTexture.GetDescriptor(renderGraph);
            maskDesc.width = Mathf.Max(1, Mathf.RoundToInt(cameraData.scaledWidth * maskScale));
            maskDesc.height = Mathf.Max(1, Mathf.RoundToInt(cameraData.scaledHeight * maskScale));
            maskDesc.useDynamicScale = false;
            maskDesc.useDynamicScaleExplicit = false;
            maskDesc.format = GraphicsFormat.R8G8B8A8_UNorm;
            maskDesc.depthBufferBits = 0;
            maskDesc.msaaSamples = MSAASamples.None;
            maskDesc.clearBuffer = true;
            maskDesc.clearColor = Color.clear;
            maskDesc.name = "EnemyCensorMaskHalfRes";
            TextureHandle maskTexture = renderGraph.CreateTexture(maskDesc);

            FilteringSettings filteringSettings = new(RenderQueueRange.all, ~0, censorLayerMask);
            DrawingSettings drawingSettings = RenderingUtils.CreateDrawingSettings(
                ShaderTagIds, renderingData, cameraData, lightData, SortingCriteria.CommonOpaque);
            drawingSettings.overrideMaterial = maskMaterial;
            drawingSettings.overrideMaterialPassIndex = 0;

            RendererListParams rendererListParams = new(renderingData.cullResults, drawingSettings, filteringSettings);
            RendererListHandle rendererListHandle = renderGraph.CreateRendererList(rendererListParams);

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<MaskPassData>("Enemy Censor Mask", out MaskPassData passData))
            {
                passData.rendererListHandle = rendererListHandle;
                passData.cameraDepthTexture = resourceData.cameraDepthTexture;

                builder.UseRendererList(passData.rendererListHandle);
                builder.UseTexture(passData.cameraDepthTexture, AccessFlags.Read);
                builder.SetRenderAttachment(maskTexture, 0, AccessFlags.Write);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (MaskPassData data, RasterGraphContext context) =>
                {
                    Vector4 depthScaleBias = ResolveDepthScaleBias(data.cameraDepthTexture);
                    context.cmd.SetGlobalTexture(EnemySceneDepthTexId, data.cameraDepthTexture);
                    context.cmd.SetGlobalVector(EnemyDepthScaleBiasId, depthScaleBias);
                    context.cmd.DrawRendererList(data.rendererListHandle);
                });
            }

            EnemyCensorFrameData censorData = frameData.GetOrCreate<EnemyCensorFrameData>();
            censorData.maskTexture = maskTexture;
            censorData.isValid = true;
        }
    }

    private sealed class UnifiedGrungeHorrorPass : ScriptableRenderPass
    {
        private static readonly int BlitTextureId = Shader.PropertyToID("_BlitTexture");
        private static readonly int BlitScaleBiasId = Shader.PropertyToID("_BlitScaleBias");
        private static readonly int MaskTextureId = Shader.PropertyToID("_EnemyCensorMaskTex");
        private static readonly int EnemySceneDepthTexId = Shader.PropertyToID("_EnemySceneDepthTex");
        private static readonly int EnemyDepthScaleBiasId = Shader.PropertyToID("_EnemyDepthScaleBias");
        private static readonly int DatamoshHistoryTexId = Shader.PropertyToID("_DatamoshHistoryTex");
        private static readonly int ProximityDreadId = Shader.PropertyToID("_ProximityDread");
        private static readonly int ProximityHeartbeatId = Shader.PropertyToID("_ProximityHeartbeat");
        private static readonly int EnemyCensorActiveId = Shader.PropertyToID("_EnemyCensorActive");
        private static readonly int EnableCensorEdgeBleedId = Shader.PropertyToID("_EnableCensorEdgeBleed");
        private static readonly int LiteModeId = Shader.PropertyToID("_LiteMode");
        private static readonly int UserGrainEnabledId = Shader.PropertyToID("_UserGrainEnabled");
        private static readonly int DeathDatamoshId = Shader.PropertyToID("_DeathDatamosh");
        private static readonly int DeathDatamoshTimeId = Shader.PropertyToID("_DeathDatamoshTime");
        private static readonly int DeathDatamoshActiveId = Shader.PropertyToID("_DeathDatamoshActive");
        private static readonly Vector4 IdentityScaleBias = new(1f, 1f, 0f, 0f);
        private static readonly MaterialPropertyBlock PropertyBlock = new();

        private Material compositeMaterial;
        private bool renderCensorMask;
        private bool enableEdgeBleed;
        private bool liteMode;
        private float proximityDread;
        private float proximityHeartbeat;
        private float userGrainEnabled = 1f;
        private float deathDatamosh;
        private float deathDatamoshElapsed;
        private int currentMoshGeneration;

        // Persistent feedback buffer allocated lazily only while death datamoshing is active.
        private RTHandle deathMoshHistory;
        private bool historySeeded;
        private int seededGeneration = int.MinValue;

        private sealed class CompositePassData
        {
            public Material material;
            public TextureHandle sourceColor;
            public TextureHandle maskTexture;
            public TextureHandle cameraDepthTexture;
            public TextureHandle moshHistoryTexture;
            public float proximityDread;
            public float proximityHeartbeat;
            public float enemyCensorActive;
            public float enableEdgeBleed;
            public float liteMode;
            public float userGrainEnabled;
            public float deathDatamosh;
            public float deathDatamoshTime;
            public float deathDatamoshActive;
        }

        public UnifiedGrungeHorrorPass()
        {
            requiresIntermediateTexture = true;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Dispose()
        {
            deathMoshHistory?.Release();
            deathMoshHistory = null;
            historySeeded = false;
            seededGeneration = int.MinValue;
        }

        public void Setup(
            Material compMat,
            bool hasVisibleCensor,
            bool edgeBleed,
            bool isLite,
            float dread,
            float heartbeat,
            float grainEnabled,
            float datamosh,
            float datamoshElapsed,
            int moshGen)
        {
            compositeMaterial = compMat;
            renderCensorMask = hasVisibleCensor;
            enableEdgeBleed = edgeBleed;
            liteMode = isLite;
            proximityDread = dread;
            proximityHeartbeat = heartbeat;
            userGrainEnabled = grainEnabled;
            deathDatamosh = datamosh;
            deathDatamoshElapsed = datamoshElapsed;
            currentMoshGeneration = moshGen;

            if (datamosh <= 0.001f)
            {
                historySeeded = false;
            }
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (compositeMaterial == null)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            if (!resourceData.activeColorTexture.IsValid())
                return;

            TextureHandle sourceColor = resourceData.activeColorTexture;
            bool depthValid = resourceData.cameraDepthTexture.IsValid();

            TextureHandle maskTexture = default;
            bool censorActive = false;
            if (renderCensorMask && frameData.Contains<EnemyCensorFrameData>())
            {
                EnemyCensorFrameData censorData = frameData.Get<EnemyCensorFrameData>();
                if (censorData.isValid && censorData.maskTexture.IsValid())
                {
                    maskTexture = censorData.maskTexture;
                    censorActive = true;
                }
            }

            TextureDesc destDesc = sourceColor.GetDescriptor(renderGraph);
            destDesc.depthBufferBits = 0;
            destDesc.msaaSamples = MSAASamples.None;
            destDesc.clearBuffer = false;
            destDesc.name = "GrungeHorrorCameraColor";
            TextureHandle destColor = renderGraph.CreateTexture(destDesc);

            // Temporal feedback buffer for death datamoshing (0 ms / 0 VRAM when alive)
            bool moshActive = deathDatamosh > 0.001f;
            TextureHandle moshHistoryHandle = default;
            if (moshActive)
            {
                RenderTextureDescriptor histDesc = new(Mathf.Max(1, destDesc.width), Mathf.Max(1, destDesc.height), destDesc.colorFormat, 0)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                bool reallocated = RenderingUtils.ReAllocateHandleIfNeeded(
                    ref deathMoshHistory,
                    histDesc,
                    FilterMode.Bilinear,
                    TextureWrapMode.Clamp,
                    name: "DeathDatamoshHistory");

                moshHistoryHandle = renderGraph.ImportTexture(deathMoshHistory);

                if (reallocated || !historySeeded || seededGeneration != currentMoshGeneration)
                {
                    renderGraph.AddBlitPass(sourceColor, moshHistoryHandle, Vector2.one, Vector2.zero, passName: "Death Datamosh Seed");
                    historySeeded = true;
                    seededGeneration = currentMoshGeneration;
                }
            }

            bool needsDepthInComposite = censorActive && enableEdgeBleed && depthValid;

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<CompositePassData>("Grunge Horror Camera", out CompositePassData passData))
            {
                passData.material = compositeMaterial;
                passData.sourceColor = sourceColor;
                passData.maskTexture = censorActive ? maskTexture : default;
                passData.cameraDepthTexture = needsDepthInComposite ? resourceData.cameraDepthTexture : default;
                passData.moshHistoryTexture = moshActive ? moshHistoryHandle : default;
                passData.proximityDread = proximityDread;
                passData.proximityHeartbeat = proximityHeartbeat;
                passData.enemyCensorActive = censorActive ? 1f : 0f;
                passData.enableEdgeBleed = needsDepthInComposite ? 1f : 0f;
                passData.liteMode = liteMode ? 1f : 0f;
                passData.userGrainEnabled = userGrainEnabled;
                passData.deathDatamosh = deathDatamosh;
                passData.deathDatamoshTime = deathDatamoshElapsed;
                passData.deathDatamoshActive = moshActive ? 1f : 0f;

                builder.UseTexture(passData.sourceColor, AccessFlags.Read);
                if (censorActive)
                    builder.UseTexture(passData.maskTexture, AccessFlags.Read);
                if (needsDepthInComposite)
                    builder.UseTexture(passData.cameraDepthTexture, AccessFlags.Read);
                if (moshActive)
                    builder.UseTexture(passData.moshHistoryTexture, AccessFlags.Read);
                builder.SetRenderAttachment(destColor, 0, AccessFlags.Write);

                builder.SetRenderFunc(static (CompositePassData data, RasterGraphContext context) =>
                {
                    PropertyBlock.Clear();
                    PropertyBlock.SetTexture(BlitTextureId, data.sourceColor);
                    PropertyBlock.SetVector(BlitScaleBiasId, IdentityScaleBias);
                    PropertyBlock.SetTexture(MaskTextureId, data.enemyCensorActive > 0.5f ? data.maskTexture : Texture2D.blackTexture);
                    PropertyBlock.SetTexture(DatamoshHistoryTexId, data.deathDatamoshActive > 0.5f ? data.moshHistoryTexture : Texture2D.blackTexture);
                    if (data.enableEdgeBleed > 0.5f)
                    {
                        PropertyBlock.SetTexture(EnemySceneDepthTexId, data.cameraDepthTexture);
                        PropertyBlock.SetVector(EnemyDepthScaleBiasId, ResolveDepthScaleBias(data.cameraDepthTexture));
                    }
                    PropertyBlock.SetFloat(ProximityDreadId, data.proximityDread);
                    PropertyBlock.SetFloat(ProximityHeartbeatId, data.proximityHeartbeat);
                    PropertyBlock.SetFloat(EnemyCensorActiveId, data.enemyCensorActive);
                    PropertyBlock.SetFloat(EnableCensorEdgeBleedId, data.enableEdgeBleed);
                    PropertyBlock.SetFloat(LiteModeId, data.liteMode);
                    PropertyBlock.SetFloat(UserGrainEnabledId, data.userGrainEnabled);
                    PropertyBlock.SetFloat(DeathDatamoshId, data.deathDatamosh);
                    PropertyBlock.SetFloat(DeathDatamoshTimeId, data.deathDatamoshTime);
                    PropertyBlock.SetFloat(DeathDatamoshActiveId, data.deathDatamoshActive);

                    context.cmd.DrawProcedural(
                        Matrix4x4.identity,
                        data.material,
                        0,
                        MeshTopology.Triangles,
                        3,
                        1,
                        PropertyBlock);
                });
            }

            if (moshActive)
            {
                renderGraph.AddBlitPass(destColor, moshHistoryHandle, Vector2.one, Vector2.zero, passName: "Death Datamosh Feedback");
            }

            if (resourceData.isActiveTargetBackBuffer)
            {
                renderGraph.AddBlitPass(destColor, sourceColor, Vector2.one, Vector2.zero, passName: "Grunge Horror Copy");
            }
            else
            {
                resourceData.cameraColor = destColor;
            }
        }
    }

    private static Vector4 ResolveDepthScaleBias(TextureHandle depthTexture)
    {
        RTHandle rth = depthTexture;
        if (rth != null && rth.useScaling)
        {
            Vector4 s = rth.rtHandleProperties.rtHandleScale;
            return new Vector4(s.x, s.y, 0f, 0f);
        }

        return new Vector4(1f, 1f, 0f, 0f);
    }
}
