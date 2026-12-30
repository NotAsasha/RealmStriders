using System;
using System.Collections;
using System.IO;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Rendering
{
    public static class GameplayShaderWarmup
    {
        private const string VariantsResourceName = "GameplayShaderVariants";
        public const string GraphicsStatesResourceName = "GameplayGraphicsStates";
        public const string TraceCommandLineArg = "-trace-pso";
        private const int DefaultStatesPerBatch = 32;

        // Retain both collections so their shaders survive scene unloads and UnloadUnusedAssets.
        private static ShaderVariantCollection variants;
        private static GraphicsStateCollection graphicsStates;
        private static GraphicsStateCollection runtimeGraphicsStates;
        private static GraphicsStateCollection activeTrace;
        private static bool warmupCompleted;
        private static bool quitHookRegistered;

        public static bool IsWarmupComplete => warmupCompleted;
        public static bool IsTracing => activeTrace != null && activeTrace.isTracing;
        private static GraphicsStateCollection ActiveWarmupCollection => runtimeGraphicsStates ?? graphicsStates;
        public static int TotalGraphicsStates => ActiveWarmupCollection != null ? ActiveWarmupCollection.totalGraphicsStateCount : 0;
        public static int CompletedGraphicsStates => ActiveWarmupCollection != null ? ActiveWarmupCollection.completedWarmupCount : 0;
        public static float WarmupProgress => TotalGraphicsStates > 0
            ? Mathf.Clamp01((float)CompletedGraphicsStates / TotalGraphicsStates)
            : (warmupCompleted ? 1f : 0f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            if (quitHookRegistered)
            {
                Application.quitting -= OnApplicationQuitting;
                quitHookRegistered = false;
            }

            if (activeTrace != null && activeTrace.isTracing)
            {
                activeTrace.EndTrace();
            }

            activeTrace = null;
            variants = null;
            graphicsStates = null;
            runtimeGraphicsStates = null;
            warmupCompleted = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitializeAtBoot()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                warmupCompleted = true;
                return;
            }

            variants = Resources.Load<ShaderVariantCollection>(VariantsResourceName);
            if (variants == null)
            {
                Debug.LogError("[GameplayShaderWarmup] Missing GameplayShaderVariants. Run Tools/Rendering/Rebuild Gameplay Shader Variants.");
            }

            graphicsStates = Resources.Load<GraphicsStateCollection>(GraphicsStatesResourceName);

            if (HasCommandLineFlag(TraceCommandLineArg))
            {
                StartTraceSession();
                if (!quitHookRegistered)
                {
                    Application.quitting += OnApplicationQuitting;
                    quitHookRegistered = true;
                }
            }
        }

        /// <summary>
        /// Progressively prewarms DX12/Vulkan PSOs from <see cref="GraphicsStateCollection"/> using
        /// Unity 6's async job pipeline, keeping the main thread responsive during SteamBoot.
        /// Falls back to legacy <see cref="ShaderVariantCollection.WarmUp"/> on non-Direct3D12 APIs
        /// when no matching GraphicsStateCollection is available.
        /// </summary>
        public static IEnumerator WarmUpProgressivelyRoutine(int statesPerBatch = DefaultStatesPerBatch)
        {
            if (warmupCompleted || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                warmupCompleted = true;
                yield break;
            }

            float startTime = Time.realtimeSinceStartup;
            bool warmedWithGsc = false;

            if (graphicsStates != null && graphicsStates.totalGraphicsStateCount > 0)
            {
                if (graphicsStates.graphicsDeviceType == SystemInfo.graphicsDeviceType)
                {
                    GraphicsStateCollection collectionToWarm = ResolveWarmupCollection(graphicsStates);
                    if (!collectionToWarm.isWarmedUp)
                    {
                        int batchSize = Mathf.Max(1, statesPerBatch);
                        while (!collectionToWarm.isWarmedUp)
                        {
                            int beforeCount = collectionToWarm.completedWarmupCount;
                            JobHandle job = collectionToWarm.WarmUpProgressively(batchSize, default);
                            while (!job.IsCompleted)
                            {
                                yield return null;
                            }

                            job.Complete();

                            if (collectionToWarm.completedWarmupCount <= beforeCount && !collectionToWarm.isWarmedUp)
                            {
                                Debug.LogWarning($"[GameplayShaderWarmup] Progressive PSO warmup stopped advancing at {collectionToWarm.completedWarmupCount}/{collectionToWarm.totalGraphicsStateCount}.");
                                break;
                            }

                            yield return null;
                        }
                    }

                    warmedWithGsc = true;
                    float elapsedMs = (Time.realtimeSinceStartup - startTime) * 1000f;
                    Debug.Log($"[GameplayShaderWarmup] Warmed up {collectionToWarm.completedWarmupCount}/{collectionToWarm.totalGraphicsStateCount} PSOs ({collectionToWarm.variantCount} variants) on {SystemInfo.graphicsDeviceType} in {elapsedMs:F0} ms.");
                }
                else
                {
                    Debug.Log($"[GameplayShaderWarmup] Skipping GraphicsStateCollection built for {graphicsStates.graphicsDeviceType} on active API {SystemInfo.graphicsDeviceType}.");
                }
            }

            // Unity 6000.7 D3D12 engine bug (UUM-162764): legacy ShaderVariantCollection.WarmUp()
            // hits "d3d12: missing constants buffer entry." -> Access Violation in
            // ConstantBuffersD3D12::ResizeConstantBuffers. Never call legacy WarmUp() on Direct3D12.
            if (!warmedWithGsc &&
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 &&
                variants != null &&
                !variants.isWarmedUp)
            {
                variants.WarmUp();
            }

            warmupCompleted = true;
        }

        public static bool StartTraceSession()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return false;

            if (activeTrace != null && activeTrace.isTracing)
                return true;

            activeTrace = new GraphicsStateCollection
            {
                graphicsDeviceType = SystemInfo.graphicsDeviceType,
                runtimePlatform = Application.platform,
                qualityLevelName = QualitySettings.names.Length > 0
                    ? QualitySettings.names[Mathf.Clamp(QualitySettings.GetQualityLevel(), 0, QualitySettings.names.Length - 1)]
                    : string.Empty
            };

            bool started = activeTrace.BeginTrace();
            if (started)
            {
                Debug.Log($"[GameplayShaderWarmup] Started PSO trace on {SystemInfo.graphicsDeviceType} ({Application.platform}).");
            }
            else
            {
                Debug.LogWarning("[GameplayShaderWarmup] Failed to start GraphicsStateCollection trace.");
                activeTrace = null;
            }

            return started;
        }

        public static GraphicsStateCollection StopTraceSession()
        {
            if (activeTrace == null)
                return null;

            if (activeTrace.isTracing)
                activeTrace.EndTrace();

            GraphicsStateCollection result = activeTrace;
            activeTrace = null;
            return result;
        }

        private static void OnApplicationQuitting()
        {
            GraphicsStateCollection traced = StopTraceSession();
            if (traced == null || traced.totalGraphicsStateCount == 0)
                return;

            string savePath = Path.Combine(Application.persistentDataPath, $"{GraphicsStatesResourceName}_Traced.graphicsstate");
            if (traced.SaveToFile(savePath))
            {
                Debug.Log($"[GameplayShaderWarmup] Saved {traced.totalGraphicsStateCount} traced PSOs ({traced.variantCount} variants) to '{savePath}'.");
            }

            if (Debug.isDebugBuild && !Application.isEditor)
            {
                traced.SendToEditor(GraphicsStatesResourceName);
            }
        }

        private static GraphicsStateCollection ResolveWarmupCollection(GraphicsStateCollection source)
        {
#if UNITY_EDITOR
            if (source.runtimePlatform != Application.platform)
            {
                if (runtimeGraphicsStates == null)
                {
                    runtimeGraphicsStates = new GraphicsStateCollection
                    {
                        graphicsDeviceType = source.graphicsDeviceType,
                        runtimePlatform = Application.platform,
                        qualityLevelName = source.qualityLevelName
                    };
                    runtimeGraphicsStates.Append(source);
                }
                return runtimeGraphicsStates;
            }
#endif
            return source;
        }

        private static bool HasCommandLineFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
