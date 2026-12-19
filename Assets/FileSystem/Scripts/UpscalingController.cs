using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AMD;
using UnityEngine.NVIDIA;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FileSystem.Scripts
{
    public enum UpscalingMode
    {
        Off = 0,
        Auto = 1,
        DLSS = 2,
        FSR = 3,
        STP = 4
    }

    public enum UpscalingQuality
    {
        NativeAA = 0,
        Quality = 1,
        Balanced = 2,
        Performance = 3,
        UltraPerformance = 4
    }

    public static class UpscalingController
    {
        public const string Dlss4Id = "nvidia.dlss4";
        public const string Fsr4Id = "amd.fsr4";
        public const string Fsr3Id = "amd.fsr3";
        public const string StpId = "unity.stp";
        public const string AutoId = "unity.auto";

        private static bool hasAppliedState;
        private static bool subscribedToPipeline;
        private static UpscalingMode activeMode = UpscalingMode.Auto;
        private static UpscalingQuality activeQuality = UpscalingQuality.Quality;

        public static bool IsDlssSupported()
        {
            if (!IsRegisteredInPipeline(Dlss4Id))
                return false;

            UnityEngine.NVIDIA.GraphicsDevice device = UnityEngine.NVIDIA.GraphicsDevice.device;
            return device != null && device.IsFeatureAvailable(UnityEngine.NVIDIA.GraphicsDeviceFeature.DLSS);
        }

        public static bool IsFsr4Supported()
        {
            if (!IsRegisteredInPipeline(Fsr4Id))
                return false;

            UnityEngine.AMD.GraphicsDevice device = UnityEngine.AMD.GraphicsDevice.device;
            return device != null && device.IsFeatureAvailable(UnityEngine.AMD.GraphicsDeviceFeature.FSRUpscale4);
        }

        public static bool IsFsr3Supported()
        {
            if (!IsRegisteredInPipeline(Fsr3Id))
                return false;

            UnityEngine.AMD.GraphicsDevice device = UnityEngine.AMD.GraphicsDevice.device;
            return device != null && device.IsFeatureAvailable(UnityEngine.AMD.GraphicsDeviceFeature.FSRUpscale3);
        }

        public static bool IsFsrSupported()
        {
            return IsFsr4Supported() || IsFsr3Supported();
        }

        public static bool IsStpSupported()
        {
            return IsRegisteredInPipeline(StpId);
        }

        public static string GetFsrDisplayLabel()
        {
            return IsFsr4Supported() ? "AMD FSR 4" : "AMD FSR 3";
        }

        public static string ResolveUpscalerId(UpscalingMode mode)
        {
            switch (mode)
            {
                case UpscalingMode.Off:
                    return AutoId;
                case UpscalingMode.DLSS:
                    return IsDlssSupported() ? Dlss4Id : ResolveBestSupportedId();
                case UpscalingMode.FSR:
                    if (IsFsr4Supported()) return Fsr4Id;
                    if (IsFsr3Supported()) return Fsr3Id;
                    return ResolveBestSupportedId();
                case UpscalingMode.STP:
                    return IsStpSupported() ? StpId : AutoId;
                case UpscalingMode.Auto:
                default:
                    return ResolveBestSupportedId();
            }
        }

        public static void Apply(UpscalingMode mode, UpscalingQuality quality)
        {
            activeMode = mode;
            activeQuality = quality;
            hasAppliedState = true;
            EnsurePipelineSubscription();
            ApplyInternal(mode, quality);
        }

        private static void EnsurePipelineSubscription()
        {
            if (subscribedToPipeline)
                return;

            subscribedToPipeline = true;
            RenderPipelineManager.activeRenderPipelineCreated += OnActiveRenderPipelineCreated;
        }

        private static void OnActiveRenderPipelineCreated()
        {
            if (hasAppliedState)
                ApplyInternal(activeMode, activeQuality);
        }

        private static void ApplyInternal(UpscalingMode mode, UpscalingQuality quality)
        {
            UniversalRenderPipelineAsset urpAsset = GetActiveUrpAsset();
            UniversalRenderPipeline urp = RenderPipelineManager.currentPipeline as UniversalRenderPipeline;

            string targetId = ResolveUpscalerId(mode);

            if (urpAsset != null)
            {
                ConfigureAssetOptions(urpAsset, targetId, mode, quality);
            }

            if (urp != null && IsRegisteredInPipeline(targetId))
            {
                urp.SetUpscaler(targetId);
            }
        }

        private static void ConfigureAssetOptions(
            UniversalRenderPipelineAsset asset,
            string targetId,
            UpscalingMode mode,
            UpscalingQuality quality)
        {
            if (mode == UpscalingMode.Off || targetId == AutoId)
            {
                asset.renderScale = 1.0f;
                return;
            }

            if (targetId == StpId)
            {
                asset.renderScale = GetStpRenderScale(quality);
                return;
            }

            // Quality-mode upscalers (DLSS 4, FSR 4, FSR 3) dictate their own optimal internal resolution.
            asset.renderScale = 1.0f;

            UpscalerOptions options = asset.GetUpscalerOptions(targetId);
            if (options == null)
                return;

            options.resolutionMode = UpscalerResolutionMode.QualityMode;

            if (options is DLSSOptions dlss)
            {
                dlss.dlssQualityMode = MapDlssQuality(quality);
            }
            else if (options is FSR4Options fsr4)
            {
                fsr4.fsr4QualityMode = MapFsr4Quality(quality);
            }
            else if (options is FSR3Options fsr3)
            {
                fsr3.fsr3QualityMode = MapFsr3Quality(quality);
            }
        }

        private static UniversalRenderPipelineAsset GetActiveUrpAsset()
        {
            if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset qualityUrp)
                return qualityUrp;

            return GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
        }

        private static string ResolveBestSupportedId()
        {
            if (IsDlssSupported()) return Dlss4Id;
            if (IsFsr4Supported()) return Fsr4Id;
            if (IsFsr3Supported()) return Fsr3Id;
            if (IsStpSupported()) return StpId;
            return AutoId;
        }

        private static bool IsRegisteredInPipeline(string upscalerId)
        {
            if (RenderPipelineManager.currentPipeline is not UniversalRenderPipeline urp)
                return false;

            IReadOnlyList<string> ids = urp.availableUpscalerIds;
            if (ids == null)
                return false;

            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], upscalerId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static DLSSQuality MapDlssQuality(UpscalingQuality quality)
        {
            return quality switch
            {
                UpscalingQuality.NativeAA => DLSSQuality.DLAA,
                UpscalingQuality.Quality => DLSSQuality.MaximumQuality,
                UpscalingQuality.Balanced => DLSSQuality.Balanced,
                UpscalingQuality.Performance => DLSSQuality.MaximumPerformance,
                UpscalingQuality.UltraPerformance => DLSSQuality.UltraPerformance,
                _ => DLSSQuality.MaximumQuality
            };
        }

        private static FSR4Quality MapFsr4Quality(UpscalingQuality quality)
        {
            return quality switch
            {
                UpscalingQuality.NativeAA => FSR4Quality.NativeAA,
                UpscalingQuality.Quality => FSR4Quality.Quality,
                UpscalingQuality.Balanced => FSR4Quality.Balanced,
                UpscalingQuality.Performance => FSR4Quality.Performance,
                UpscalingQuality.UltraPerformance => FSR4Quality.UltraPerformance,
                _ => FSR4Quality.Quality
            };
        }

        private static FSR3Quality MapFsr3Quality(UpscalingQuality quality)
        {
            return quality switch
            {
                UpscalingQuality.NativeAA => FSR3Quality.NativeAA,
                UpscalingQuality.Quality => FSR3Quality.Quality,
                UpscalingQuality.Balanced => FSR3Quality.Balanced,
                UpscalingQuality.Performance => FSR3Quality.Performance,
                UpscalingQuality.UltraPerformance => FSR3Quality.UltraPerformance,
                _ => FSR3Quality.Quality
            };
        }

        private static float GetStpRenderScale(UpscalingQuality quality)
        {
            return quality switch
            {
                UpscalingQuality.NativeAA => 1.0f,
                UpscalingQuality.Quality => 0.67f,
                UpscalingQuality.Balanced => 0.58f,
                UpscalingQuality.Performance => 0.50f,
                UpscalingQuality.UltraPerformance => 0.33f,
                _ => 0.67f
            };
        }
    }
}
