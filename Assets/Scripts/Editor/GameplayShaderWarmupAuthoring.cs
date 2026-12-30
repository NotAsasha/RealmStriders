using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Rendering.Editor
{
    public sealed class GameplayShaderWarmupAuthoring : IPreprocessBuildWithReport
    {
        private const string CollectionPath = "Assets/Resources/GameplayShaderVariants.shadervariants";
        private const string GraphicsStatesPath = "Assets/Resources/GameplayGraphicsStates.graphicsstate";

        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            Rebuild();
        }

        [MenuItem("Tools/Rendering/Rebuild Gameplay Shader Variants")]
        public static void Rebuild()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Rebuild shader variants outside Play Mode.");

            var generated = new ShaderVariantCollection { name = "GameplayShaderVariants" };
            try
            {
                Add(generated, "Assets/Player/Equipment/Subwoofer/SubWooferZone.shader", PassType.ScriptableRenderPipeline);
                Add(generated, "Assets/Player/Equipment/Subwoofer/SubWooferZone 1.shader", PassType.ScriptableRenderPipeline);
                Add(generated, "Assets/Enemy/Shocker/ShockerEnergyField.shader", PassType.ScriptableRenderPipeline);

                AddOrbitalVariants(generated, "Assets/Base/Radar/Shaders/FieryOrbitalBeam.shader");
                AddOrbitalVariants(generated, "Assets/Base/Radar/Shaders/MoltenShockwave.shader");
                AddOrbitalVariants(generated, "Assets/Base/Radar/Shaders/MoltenCraterDecal.shader");
                AddOrbitalVariants(generated, "Assets/Base/Radar/Shaders/OrbitalBeamParticles.shader");

                // Untagged passes use Normal even when the shader runs in URP.
                Add(generated, "Assets/Resources/CaptureImplosion.shader", PassType.Normal);
                Add(generated, "Assets/Resources/CaptureParticles.shader", PassType.Normal);
                Add(generated, "Assets/Resources/CaptureParticles.shader", PassType.Normal, "INSTANCING_ON");
                Add(generated, "Assets/Resources/BeamEffect.shader", PassType.Normal);
                Add(generated, "Assets/Resources/WaterStream.shader", PassType.Normal);
                Add(generated, "Assets/Resources/ContainmentField.shader", PassType.Normal);
                Add(generated, "Assets/Resources/EntityCaptureOverlay.shader", PassType.Normal);
                Add(generated, "Assets/Base/Portals/CRTPortalScreen.shader", PassType.ScriptableRenderPipeline);
                Add(generated, "Assets/Base/Portals/PortalDistortionShader.shader", PassType.Normal);
                Add(generated, "Assets/Base/Portals/ScreenCutoutShader.shader", PassType.Normal);
                Add(generated, "Assets/Base/SellPoint/CRTShutdownScreen.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/ScreenShatter.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/PainterlyFullscreen.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/EnemyCensorMask.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/GrungeHorrorCamera.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/ItemOutlineMask.shader", PassType.Normal);
                Add(generated, "Assets/Shaders/ItemOutlineMask.shader", PassType.Normal, "INSTANCING_ON");
                Add(generated, "Assets/Shaders/ItemOutlineComposite.shader", PassType.Normal);
                Add(generated, "Assets/Base/Misc/billiard/BilliardLamp/VolumetricLightBeam.shader", PassType.Normal);
                Add(generated, "Assets/Base/Misc/billiard/BilliardLamp/VolumetricDustMotes.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Studio/Materials/StudioHazardTape.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Studio/Materials/StudioRetroTVScreen.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Studio/Materials/StudioTallyHalo.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Field/Materials/FieldUfoGroundRing.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Field/Materials/FieldDuskSky.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Field/Materials/FieldInstancedGrass.shader", PassType.ScriptableRenderPipeline, "INSTANCING_ON");
                Add(generated, "Assets/Scenes/Field/Materials/FieldInstancedGrass.shader", PassType.ScriptableRenderPipeline, "INSTANCING_ON", "_ADDITIONAL_LIGHTS", "_CLUSTER_LIGHT_LOOP");
                Add(generated, "Assets/Scenes/Field/Materials/FieldInstancedGrass.shader", PassType.ScriptableRenderPipeline, "INSTANCING_ON", "_MAIN_LIGHT_SHADOWS_CASCADE", "_ADDITIONAL_LIGHTS", "_CLUSTER_LIGHT_LOOP");
                Add(generated, "Assets/Scenes/End/EndAfterglow.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/End/EyeCorona.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/End/EyeCorona.shader", PassType.Normal, "INSTANCING_ON");

                AddOrbitalVariants(generated, "Assets/Scenes/Christmas/Shaders/ChristmasIce.shader");
                Add(generated, "Assets/Scenes/Christmas/Shaders/ChristmasAurora.shader", PassType.Normal);
                Add(generated, "Assets/Scenes/Christmas/Shaders/ChristmasAurora.shader", PassType.Normal, "INSTANCING_ON");
                Add(generated, "Assets/Scenes/Christmas/Shaders/ChristmasSky.shader", PassType.Normal);
                foreach (string fogKeyword in new[] { null, "FOG_LINEAR", "FOG_EXP", "FOG_EXP2" })
                {
                    if (fogKeyword == null)
                        Add(generated, "Assets/Scenes/Christmas/Shaders/ChristmasSnowParticle.shader", PassType.Normal);
                    else
                        Add(generated, "Assets/Scenes/Christmas/Shaders/ChristmasSnowParticle.shader", PassType.Normal, fogKeyword);
                }

                // Both volumetric fog render features are actively used for visuals.
                const string sciFiFogPath = "Assets/Shaders/VolumetricFox.shader";
                Add(generated, sciFiFogPath, PassType.Normal);
                Add(generated, sciFiFogPath, PassType.Normal, "_MAIN_LIGHT_SHADOWS");
                Add(generated, sciFiFogPath, PassType.Normal, "_MAIN_LIGHT_SHADOWS_CASCADE");
                Add(generated, sciFiFogPath, PassType.Normal, "_MAIN_LIGHT_SHADOWS_SCREEN");

                const string cqfDownsamplePath = "Packages/com.cqf.urpvolumetricfog/Shaders/DownsampleDepth.shader";
                Add(generated, cqfDownsamplePath, PassType.Normal);
                const string cqfVolFogPath = "Packages/com.cqf.urpvolumetricfog/Shaders/VolumetricFog.shader";
                Add(generated, cqfVolFogPath, PassType.Normal, "_FORWARD_PLUS", "_ADDITIONAL_LIGHTS");
                Add(generated, cqfVolFogPath, PassType.Normal, "_FORWARD_PLUS", "_MAIN_LIGHT_SHADOWS", "_ADDITIONAL_LIGHTS");
                Add(generated, cqfVolFogPath, PassType.Normal, "_FORWARD_PLUS", "_MAIN_LIGHT_SHADOWS_CASCADE", "_ADDITIONAL_LIGHTS");
                Add(generated, cqfVolFogPath, PassType.Normal, "_FORWARD_PLUS", "_MAIN_LIGHT_SHADOWS_CASCADE", "_ADDITIONAL_LIGHTS", "_ADDITIONAL_LIGHT_SHADOWS");

                var existing = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(CollectionPath);
                if (existing == null)
                {
                    AssetDatabase.CreateAsset(generated, CollectionPath);
                }
                else
                {
                    EditorUtility.CopySerialized(generated, existing);
                    EditorUtility.SetDirty(existing);
                }

                AssetDatabase.SaveAssetIfDirty(existing != null ? existing : generated);
                Debug.Log($"[GameplayShaderWarmup] Saved {generated.variantCount} variants for {generated.shaderCount} shaders.");
            }
            finally
            {
                if (!AssetDatabase.Contains(generated))
                    UnityEngine.Object.DestroyImmediate(generated);
            }
        }

        [MenuItem("Tools/Rendering/PSO Trace/Start Trace (Play Mode)")]
        public static void StartPsoTrace()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("[GameplayShaderWarmup] Enter Play Mode before starting a PSO trace.");
                return;
            }

            GameplayShaderWarmup.StartTraceSession();
        }

        [MenuItem("Tools/Rendering/PSO Trace/Stop and Merge into Resources")]
        public static void StopAndMergePsoTrace()
        {
            GraphicsStateCollection traced = GameplayShaderWarmup.StopTraceSession();
            if (traced == null)
            {
                Debug.LogWarning("[GameplayShaderWarmup] No active PSO trace session.");
                return;
            }

            MergeAndSaveGraphicsStateCollection(traced, GraphicsStatesPath);
        }

        public static void MergeAndSaveGraphicsStateCollection(GraphicsStateCollection traced, string assetPath)
        {
            if (traced == null || traced.totalGraphicsStateCount == 0)
            {
                Debug.LogWarning("[GameplayShaderWarmup] Traced GraphicsStateCollection is empty; nothing saved.");
                return;
            }

            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            var merged = new GraphicsStateCollection();
            if (File.Exists(fullPath))
            {
                if (merged.LoadFromFile(fullPath) && merged.graphicsDeviceType != traced.graphicsDeviceType)
                {
                    Debug.LogWarning($"[GameplayShaderWarmup] Replacing existing {merged.graphicsDeviceType} collection with {traced.graphicsDeviceType}.");
                    merged = new GraphicsStateCollection();
                }
            }

            merged.graphicsDeviceType = traced.graphicsDeviceType;
            merged.runtimePlatform = RuntimePlatform.WindowsPlayer;
            merged.qualityLevelName = traced.qualityLevelName;
            merged.Append(traced);

            if (!merged.SaveToFile(fullPath))
            {
                Debug.LogError($"[GameplayShaderWarmup] Failed to save GraphicsStateCollection to '{assetPath}'.");
                return;
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            Debug.Log($"[GameplayShaderWarmup] Saved merged GraphicsStateCollection to '{assetPath}' ({merged.totalGraphicsStateCount} states, {merged.variantCount} variants, API={merged.graphicsDeviceType}).");
        }

        private static void AddOrbitalVariants(ShaderVariantCollection collection, string path)
        {
            // Cover the declared fog and instancing modes across missions and quality settings.
            foreach (string fogKeyword in new[] { null, "FOG_LINEAR", "FOG_EXP", "FOG_EXP2" })
            {
                string[] keywords = fogKeyword == null ? Array.Empty<string>() : new[] { fogKeyword };
                Add(collection, path, PassType.ScriptableRenderPipeline, keywords);
                string[] instancedKeywords = fogKeyword == null
                    ? new[] { "INSTANCING_ON" }
                    : new[] { fogKeyword, "INSTANCING_ON" };
                Add(collection, path, PassType.ScriptableRenderPipeline, instancedKeywords);
            }
        }

        private static void Add(ShaderVariantCollection collection, string path, PassType passType, params string[] keywords)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
                throw new BuildFailedException($"Cannot warm up missing or broken shader: {path}");

            try
            {
                collection.Add(new ShaderVariantCollection.ShaderVariant(shader, passType, keywords));
            }
            catch (ArgumentException exception)
            {
                throw new BuildFailedException($"Invalid warmup variant for {path}, {passType}, [{string.Join(", ", keywords)}]: {exception.Message}");
            }
        }
    }
}
