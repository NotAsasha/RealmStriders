using System.Collections.Generic;
using Player.Equipment;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public sealed class ItemOutlineFeature : ScriptableRendererFeature
{
    private static readonly int OutlineMaxDistanceId = Shader.PropertyToID("_OutlineMaxDistance");

    [SerializeField] private Material maskMaterial;
    [SerializeField] private Material compositeMaterial;
    [SerializeField, Range(0, 31)] private int renderingLayerIndex = 8;
    [SerializeField] private RenderPassEvent renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;

    private ItemOutlinePass outlinePass;

    public override void Create()
    {
        outlinePass = new ItemOutlinePass
        {
            renderPassEvent = renderPassEvent
        };
        SyncRegistrySettings();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (outlinePass == null || maskMaterial == null || compositeMaterial == null)
            return;

        SyncRegistrySettings();

        if (ItemOutlineRegistry.ActiveOutlinedCount == 0)
            return;

        CameraData cameraData = renderingData.cameraData;
        if (cameraData.cameraType != CameraType.Game || cameraData.camera == null || cameraData.camera.targetTexture != null)
            return;

        outlinePass.renderPassEvent = renderPassEvent;
        outlinePass.Setup(maskMaterial, compositeMaterial, 1u << renderingLayerIndex);
        renderer.EnqueuePass(outlinePass);
    }

    private void SyncRegistrySettings()
    {
        float maxDistance = maskMaterial != null && maskMaterial.HasProperty(OutlineMaxDistanceId)
            ? maskMaterial.GetFloat(OutlineMaxDistanceId)
            : 5f;
        ItemOutlineRegistry.Configure(renderingLayerIndex, maxDistance);
    }

    private sealed class ItemOutlinePass : ScriptableRenderPass
    {
        private static readonly List<ShaderTagId> ShaderTagIds = new()
        {
            new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),
            new ShaderTagId("SRPDefaultUnlit"),
            new ShaderTagId("LightweightForward")
        };

        private Material maskMaterial;
        private Material compositeMaterial;
        private uint renderingLayerMask;

        private sealed class MaskPassData
        {
            public RendererListHandle rendererListHandle;
            public TextureHandle cameraDepthTexture;
        }

        private sealed class CompositePassData
        {
            public Material compositeMaterial;
            public TextureHandle maskTexture;
        }

        public ItemOutlinePass()
        {
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Setup(Material maskMat, Material compositeMat, uint layerMask)
        {
            maskMaterial = maskMat;
            compositeMaterial = compositeMat;
            renderingLayerMask = layerMask;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (maskMaterial == null || compositeMaterial == null || renderingLayerMask == 0u)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            if (!resourceData.activeColorTexture.IsValid() || !resourceData.cameraDepthTexture.IsValid())
                return;

            UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();

            TextureDesc maskDesc = resourceData.activeColorTexture.GetDescriptor(renderGraph);
            maskDesc.format = GraphicsFormat.R8G8_UNorm;
            maskDesc.depthBufferBits = 0;
            maskDesc.msaaSamples = MSAASamples.None;
            maskDesc.clearBuffer = true;
            maskDesc.clearColor = Color.clear;
            maskDesc.name = "ItemOutlineMask";

            TextureHandle maskTexture = renderGraph.CreateTexture(maskDesc);

            FilteringSettings filteringSettings = new(RenderQueueRange.all, ~0, renderingLayerMask);
            DrawingSettings drawingSettings = RenderingUtils.CreateDrawingSettings(
                ShaderTagIds, renderingData, cameraData, lightData, SortingCriteria.CommonOpaque);
            drawingSettings.overrideMaterial = maskMaterial;
            drawingSettings.overrideMaterialPassIndex = 0;

            RendererListParams rendererListParams = new(renderingData.cullResults, drawingSettings, filteringSettings);
            RendererListHandle rendererListHandle = renderGraph.CreateRendererList(rendererListParams);

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<MaskPassData>("Item Outline Mask", out MaskPassData passData))
            {
                passData.rendererListHandle = rendererListHandle;
                passData.cameraDepthTexture = resourceData.cameraDepthTexture;

                builder.UseRendererList(passData.rendererListHandle);
                builder.UseTexture(passData.cameraDepthTexture, AccessFlags.Read);
                builder.SetRenderAttachment(maskTexture, 0, AccessFlags.Write);

                builder.SetRenderFunc(static (MaskPassData data, RasterGraphContext context) =>
                {
                    context.cmd.DrawRendererList(data.rendererListHandle);
                });
            }

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<CompositePassData>("Item Outline Composite", out CompositePassData passData))
            {
                passData.compositeMaterial = compositeMaterial;
                passData.maskTexture = maskTexture;

                builder.UseTexture(passData.maskTexture, AccessFlags.Read);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.ReadWrite);

                builder.SetRenderFunc(static (CompositePassData data, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(context.cmd, data.maskTexture, new Vector4(1f, 1f, 0f, 0f), data.compositeMaterial, 0);
                });
            }
        }
    }
}
