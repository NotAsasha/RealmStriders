using System;
using Enemy;
using Unity.Netcode;
using UnityEngine;

namespace Player
{
    /// <summary>
    /// Client-side presentation for a CRT-shutdown capture collapse. It intentionally owns no
    /// network state: Entity starts it with a server timestamp so host and clients animate in sync.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CaptureTransformationController : MonoBehaviour
    {
        private const string ImplosionShaderResource = "CaptureImplosion";
        private static readonly int CaptureProgressId = Shader.PropertyToID("_CaptureProgress");
        private static readonly int CaptureCenterId = Shader.PropertyToID("_CaptureCenterWS");
        private static readonly int CaptureRadiusId = Shader.PropertyToID("_CaptureRadius");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [Header("Optional overrides")]
        [SerializeField] private Renderer[] modelRenderers;
        [SerializeField] private Material implosionMaterialTemplate;

        [Header("Layered Capture Audio (CaptureSounds)")]
        [Tooltip("Glitch/error clips played at capture start (randomly picked).")]
        [SerializeField] private AudioClip[] errorGlitchClips;
        [Tooltip("CRT TV power-off clip synced with horizontal line collapse.")]
        [SerializeField] private AudioClip tvOffClip;
        [Tooltip("Container/box close clip timed so its slam peak hits right as EnemyCage spawns.")]
        [SerializeField] private AudioClip boxCloseClip;

        [Header("Legacy Fallback Audio")]
        [SerializeField] private AudioClip vacuumLoop;
        [SerializeField] private AudioClip implosionPop;

        [Header("Procedural VFX")]
        [SerializeField, Min(0.1f)] private float effectRadius = 1.4f;
        [SerializeField, Range(0f, 2f)] private float vacuumVolume = 0.85f;
        [SerializeField] private Color energyColor = new(1.0f, 0.56f, 0.16f, 1f);

        private RendererBinding[] rendererBindings;
        private Animator[] animators;
        private float[] animatorSpeeds;
        private MaterialPropertyBlock propertyBlock;
        private Shader implosionShader;
        private EnemyCensorTarget censorTarget;
        private double localStartTime;
        private float sequenceDuration;
        private float computedVisualRadius;
        private Vector3 collapseCenter;
        private bool isPlaying;
        private bool animatorsFrozen;
        private bool materialsReplaced;

        public bool IsReplacingMaterials => materialsReplaced;
        public event Action MaterialsRestored;

        private sealed class RendererBinding
        {
            public Renderer Renderer;
            public Material[] OriginalMaterials;
            public Material[] ImplosionMaterials;
        }

        private void Awake()
        {
            CacheRenderers();
            animators = GetComponentsInChildren<Animator>(true);
            animatorSpeeds = new float[animators.Length];
            propertyBlock = new MaterialPropertyBlock();
            censorTarget = GetComponent<EnemyCensorTarget>();

            // Only accept a custom material template if it actually supports the CRT collapse shader property.
            if (implosionMaterialTemplate == null || !implosionMaterialTemplate.HasProperty(CaptureProgressId))
            {
                implosionShader = Resources.Load<Shader>(ImplosionShaderResource);
            }
        }

        /// <summary>Called from Entity's Everybody RPC.</summary>
        public void Play(Vector3 center, double serverStartTime, float duration)
        {
            if (isPlaying || duration <= 0f) return;

            collapseCenter = center;
            sequenceDuration = duration;
            double elapsed = Mathf.Max(0f, (float)(GetSynchronizedTime() - serverStartTime));
            localStartTime = Time.unscaledTimeAsDouble - elapsed;
            isPlaying = true;

            computedVisualRadius = EstimateVisualRadius();
            if (censorTarget != null)
                censorTarget.TriggerGlitchBurst(1f);

            FreezeAnimators();
            ReplaceMaterials();

            float vfxRadius = Mathf.Max(effectRadius, computedVisualRadius);
            var audioConfig = new CaptureSequenceAudioConfig
            {
                ErrorGlitchClips = errorGlitchClips,
                TvOffClip = tvOffClip,
                BoxCloseClip = boxCloseClip,
                FallbackLoop = vacuumLoop,
                FallbackPop = implosionPop,
                MasterVolume = vacuumVolume
            };

            CaptureSequenceEffects.Play(gameObject.scene, center, localStartTime, duration, vfxRadius,
                energyColor, audioConfig);

            // A late packet should still show the correct state on its first visible frame.
            UpdateVisuals(Mathf.Clamp01((float)(elapsed / sequenceDuration)));
        }

        private void Update()
        {
            if (!isPlaying) return;

            float progress = Mathf.Clamp01((float)((Time.unscaledTimeAsDouble - localStartTime) / sequenceDuration));
            UpdateVisuals(progress);

            if (progress < 1f) return;

            isPlaying = false;
            RestoreCaptureVisuals();
        }

        private void CacheRenderers()
        {
            int radarLayer = LayerMask.NameToLayer("RadarOnly");

            int usableRendererCount = CountUsableRenderers(modelRenderers, radarLayer);
            if (usableRendererCount == 0)
            {
                // Auto-collect if unassigned or if serialized array only holds null/broken references.
                modelRenderers = GetComponentsInChildren<Renderer>(true);
                usableRendererCount = CountUsableRenderers(modelRenderers, radarLayer);
            }

            rendererBindings = new RendererBinding[usableRendererCount];
            int bindingIndex = 0;
            for (int i = 0; i < modelRenderers.Length; i++)
            {
                Renderer renderer = modelRenderers[i];
                if (!IsUsableRenderer(renderer, radarLayer)) continue;

                rendererBindings[bindingIndex++] = new RendererBinding
                {
                    Renderer = renderer
                };
            }
        }

        private static int CountUsableRenderers(Renderer[] renderers, int radarLayer)
        {
            if (renderers == null) return 0;
            int count = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (IsUsableRenderer(renderers[i], radarLayer))
                    count++;
            }
            return count;
        }

        private static bool IsUsableRenderer(Renderer renderer, int radarLayer)
        {
            if (renderer == null) return false;
            if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer) return false;
            if (radarLayer >= 0 && renderer.gameObject.layer == radarLayer) return false;
            string lower = renderer.gameObject.name.ToLowerInvariant();
            return !lower.Contains("radar") && !lower.Contains("captureoverlayclone");
        }

        private float EstimateVisualRadius()
        {
            Bounds combined = default;
            bool hasBounds = false;
            for (int i = 0; i < rendererBindings.Length; i++)
            {
                Renderer rend = rendererBindings[i].Renderer;
                if (rend == null || !rend.enabled || !rend.gameObject.activeInHierarchy) continue;

                if (!hasBounds)
                {
                    combined = rend.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(rend.bounds);
                }
            }

            return hasBounds ? Mathf.Clamp(combined.extents.magnitude * 0.85f, 0.7f, 3.6f) : effectRadius;
        }

        private void FreezeAnimators()
        {
            if (animatorsFrozen || animators == null) return;

            for (int i = 0; i < animators.Length; i++)
            {
                Animator animator = animators[i];
                if (animator == null) continue;

                animatorSpeeds[i] = animator.speed;
                animator.speed = 0f;
            }

            animatorsFrozen = true;
        }

        private void ReplaceMaterials()
        {
            if (materialsReplaced || rendererBindings == null) return;

            bool useTemplate = implosionMaterialTemplate != null && implosionMaterialTemplate.HasProperty(CaptureProgressId);
            if (!useTemplate && implosionShader == null)
            {
                implosionShader = Resources.Load<Shader>(ImplosionShaderResource);
            }

            if (!useTemplate && implosionShader == null)
            {
                Debug.LogWarning($"[{name}] Capture shader was not found. Add CaptureImplosion.shader to a Resources folder.", this);
                return;
            }

            bool replacedAny = false;
            for (int i = 0; i < rendererBindings.Length; i++)
            {
                RendererBinding binding = rendererBindings[i];
                if (binding.Renderer == null || !binding.Renderer.transform.IsChildOf(transform)) continue;

                // Snapshot current sharedMaterials at capture time so runtime swaps
                // (such as server-assigned PlayerAppearance suit variants) are restored intact.
                Material[] currentMaterials = binding.Renderer.sharedMaterials;
                if (currentMaterials == null || currentMaterials.Length == 0) continue;

                binding.OriginalMaterials = currentMaterials;
                int materialCount = currentMaterials.Length;
                binding.ImplosionMaterials = new Material[materialCount];
                for (int materialIndex = 0; materialIndex < materialCount; materialIndex++)
                {
                    Material source = currentMaterials[materialIndex];
                    Material implosionMaterial = useTemplate
                        ? new Material(implosionMaterialTemplate)
                        : new Material(implosionShader);

                    CopySurfaceProperties(source, implosionMaterial);
                    implosionMaterial.SetColor(EmissionColorId, energyColor);
                    binding.ImplosionMaterials[materialIndex] = implosionMaterial;
                }

                binding.Renderer.sharedMaterials = binding.ImplosionMaterials;
                replacedAny = true;
            }

            materialsReplaced = replacedAny;
        }

        private static void CopySurfaceProperties(Material source, Material destination)
        {
            if (source == null) return;

            if (source.HasProperty(BaseMapId))
                destination.SetTexture(BaseMapId, source.GetTexture(BaseMapId));
            else if (source.HasProperty(MainTexId))
                destination.SetTexture(BaseMapId, source.GetTexture(MainTexId));

            if (source.HasProperty(BaseColorId))
                destination.SetColor(BaseColorId, source.GetColor(BaseColorId));
            else if (source.HasProperty(ColorId))
                destination.SetColor(BaseColorId, source.GetColor(ColorId));
        }

        private void UpdateVisuals(float progress)
        {
            for (int i = 0; i < rendererBindings.Length; i++)
            {
                RendererBinding binding = rendererBindings[i];
                if (binding.Renderer == null || binding.ImplosionMaterials == null || !binding.Renderer.transform.IsChildOf(transform)) continue;

                for (int materialIndex = 0; materialIndex < binding.ImplosionMaterials.Length; materialIndex++)
                {
                    propertyBlock.Clear();
                    propertyBlock.SetFloat(CaptureProgressId, progress);
                    propertyBlock.SetVector(CaptureCenterId, collapseCenter);
                    propertyBlock.SetFloat(CaptureRadiusId, computedVisualRadius);
                    binding.Renderer.SetPropertyBlock(propertyBlock, materialIndex);
                }
            }
        }

        private static double GetSynchronizedTime()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            return networkManager != null && networkManager.IsListening
                ? networkManager.ServerTime.Time
                : Time.unscaledTimeAsDouble;
        }

        private void OnDisable()
        {
            isPlaying = false;
            RestoreCaptureVisuals(notifyListeners: true);
        }

        private void OnDestroy()
        {
            isPlaying = false;
            RestoreCaptureVisuals(notifyListeners: false);
        }

        private void RestoreCaptureVisuals(bool notifyListeners = true)
        {
            RestoreAnimators();
            bool restoredMaterials = RestoreMaterials();

            if (!restoredMaterials) return;

            if (rendererBindings != null)
            {
                for (int i = 0; i < rendererBindings.Length; i++)
                {
                    Renderer renderer = rendererBindings[i].Renderer;
                    if (renderer == null) continue;

                    renderer.SetPropertyBlock(null);
                }
            }

            if (notifyListeners)
            {
                MaterialsRestored?.Invoke();
            }
        }

        private void RestoreAnimators()
        {
            if (!animatorsFrozen || animators == null) return;
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null) animators[i].speed = animatorSpeeds[i];
            }

            animatorsFrozen = false;
        }

        private bool RestoreMaterials()
        {
            if (!materialsReplaced || rendererBindings == null) return false;

            for (int i = 0; i < rendererBindings.Length; i++)
            {
                RendererBinding binding = rendererBindings[i];
                if (binding.Renderer != null && binding.OriginalMaterials != null)
                {
                    binding.Renderer.sharedMaterials = binding.OriginalMaterials;
                }

                if (binding.ImplosionMaterials != null)
                {
                    for (int materialIndex = 0; materialIndex < binding.ImplosionMaterials.Length; materialIndex++)
                    {
                        if (binding.Renderer != null)
                        {
                            binding.Renderer.SetPropertyBlock(null, materialIndex);
                        }

                        if (binding.ImplosionMaterials[materialIndex] != null)
                        {
                            Destroy(binding.ImplosionMaterials[materialIndex]);
                        }
                    }

                    binding.ImplosionMaterials = null;
                }

                binding.OriginalMaterials = null;
            }

            materialsReplaced = false;
            return true;
        }
    }
}
