using System;
using Enemy;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Studio
{
    /// <summary>
    /// Drives the Studio-wide ON AIR danger lighting presentation: shifts all stage spotlights,
    /// volumetric cones, dust motes, corridor fixtures, retro TVs, stage haze, and the Studio-local
    /// danger post-processing volume into an unmistakable pulsing crimson alert state.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioBroadcastLighting : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int AlertLevelId = Shader.PropertyToID("_AlertLevel");
        private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        private static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int TintId = Shader.PropertyToID("_Tint");

        [Serializable]
        public struct SpotlightEntry
        {
            public Light spotLight;
            public Renderer beamRenderer;
            public Renderer lensRenderer;
            public Renderer dustRenderer;
        }

        [Serializable]
        public struct CorridorLampEntry
        {
            public Light alarmLight;
            public Renderer bulbRenderer;
            public Renderer coneRenderer;
        }

        private struct CachedSpotlight
        {
            public Color baseLightColor;
            public float baseLightIntensity;
            public Color baseCoreColor;
            public Color baseOuterColor;
            public float baseBeamIntensity;
            public Color baseLensColor;
            public Color baseDustTint;
        }

        private struct CachedCorridorLamp
        {
            public float baseAlarmIntensity;
            public Color baseBulbColor;
            public Color baseBulbEmission;
            public bool bulbHasEmission;
            public Color baseConeCore;
            public Color baseConeOuter;
            public float baseConeIntensity;
        }

        private struct CachedTvScreen
        {
            public Color baseColor;
            public Color baseEmission;
        }

        private struct CachedHaze
        {
            public Color baseColor;
        }

        [Header("Scene Lighting References")]
        [SerializeField] private SpotlightEntry[] spotlights;
        [SerializeField] private CorridorLampEntry[] corridorLamps;
        [SerializeField] private Renderer[] retroTvRenderers;
        [SerializeField, Min(0)] private int retroTvScreenMaterialIndex = 1;
        [SerializeField] private Renderer[] stageHazeRenderers;
        [SerializeField] private Volume onAirDangerVolume;

        [Header("ON AIR Spotlight Alert")]
        [SerializeField] private Color alertSpotColorLow = new(1.0f, 0.08f, 0.04f, 1f);
        [SerializeField] private Color alertSpotColorHigh = new(1.0f, 0.22f, 0.10f, 1f);
        [SerializeField, Range(0.5f, 2.0f)] private float alertSpotIntensityScale = 1.18f;
        [SerializeField, ColorUsage(true, true)] private Color alertBeamCoreColor = new(1.55f, 0.14f, 0.09f, 1.25f);
        [SerializeField, ColorUsage(true, true)] private Color alertBeamOuterColor = new(0.95f, 0.03f, 0.02f, 0.90f);
        [SerializeField, Range(0.1f, 1.0f)] private float alertBeamIntensity = 0.34f;
        [SerializeField, ColorUsage(true, true)] private Color alertLensColor = new(3.2f, 0.22f, 0.12f, 1f);
        [SerializeField, ColorUsage(true, true)] private Color alertDustTint = new(2.6f, 0.32f, 0.18f, 1.85f);

        [Header("ON AIR Corridor Alarm")]
        [SerializeField, ColorUsage(true, true)] private Color alertCorridorBulbBase = new(0.85f, 0.06f, 0.04f, 1f);
        [SerializeField, ColorUsage(true, true)] private Color alertCorridorBulbEmission = new(3.6f, 0.20f, 0.10f, 1f);
        [SerializeField, Range(0.1f, 1.0f)] private float alertCorridorConeIntensity = 0.32f;

        [Header("ON AIR Retro TV & Haze")]
        [SerializeField] private Color alertTvBaseColor = new(0.32f, 0.03f, 0.03f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color alertTvEmissionColor = new(2.4f, 0.14f, 0.10f, 1f);
        [SerializeField] private Color alertHazeColor = new(0.75f, 0.10f, 0.08f, 0.26f);

        [Header("Pulse & Transition")]
        [SerializeField, Min(0.2f)] private float transitionSpeed = 2.4f;
        [SerializeField, Min(0.2f)] private float alarmPulseSpeed = 2.6f;
        [SerializeField, Range(0f, 0.5f)] private float alarmPulseDepth = 0.26f;
        [SerializeField, Range(0.1f, 1.0f)] private float volumeMaxWeight = 0.92f;
        [SerializeField, Min(0f)] private float breakerFlickerDuration = 0.52f;

        private MaterialPropertyBlock propertyBlock;
        private CachedSpotlight[] cachedSpotlights;
        private CachedCorridorLamp[] cachedCorridorLamps;
        private CachedTvScreen[] cachedTvScreens;
        private CachedHaze[] cachedHazes;

        private bool initialized;
        private bool targetOnAir;
        private float currentBlend;
        private float breakerFlickerTimer;
        private bool dirtyOffState;

        private void Awake()
        {
            Initialize();
            ApplyState(0f, 1f, 1f);
        }

        private void OnDisable()
        {
            if (initialized && (currentBlend > 0f || dirtyOffState))
            {
                currentBlend = 0f;
                targetOnAir = false;
                breakerFlickerTimer = 0f;
                RestoreNormalState();
            }
        }

        private void Initialize()
        {
            if (initialized) return;
            initialized = true;
            propertyBlock = new MaterialPropertyBlock();

            if (spotlights != null)
            {
                cachedSpotlights = new CachedSpotlight[spotlights.Length];
                for (int i = 0; i < spotlights.Length; i++)
                {
                    SpotlightEntry entry = spotlights[i];
                    CachedSpotlight c = default;
                    if (entry.spotLight != null)
                    {
                        c.baseLightColor = entry.spotLight.color;
                        c.baseLightIntensity = entry.spotLight.intensity;
                    }
                    if (entry.beamRenderer != null && entry.beamRenderer.sharedMaterial != null)
                    {
                        Material m = entry.beamRenderer.sharedMaterial;
                        c.baseCoreColor = m.HasProperty(CoreColorId) ? m.GetColor(CoreColorId) : Color.white;
                        c.baseOuterColor = m.HasProperty(OuterColorId) ? m.GetColor(OuterColorId) : Color.white;
                        c.baseBeamIntensity = m.HasProperty(IntensityId) ? m.GetFloat(IntensityId) : 0.2f;
                    }
                    if (entry.lensRenderer != null && entry.lensRenderer.sharedMaterial != null)
                    {
                        Material m = entry.lensRenderer.sharedMaterial;
                        c.baseLensColor = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : Color.white;
                    }
                    if (entry.dustRenderer != null && entry.dustRenderer.sharedMaterial != null)
                    {
                        Material m = entry.dustRenderer.sharedMaterial;
                        c.baseDustTint = m.HasProperty(TintId) ? m.GetColor(TintId) : Color.white;
                    }
                    cachedSpotlights[i] = c;
                }
            }

            if (corridorLamps != null)
            {
                cachedCorridorLamps = new CachedCorridorLamp[corridorLamps.Length];
                for (int i = 0; i < corridorLamps.Length; i++)
                {
                    CorridorLampEntry entry = corridorLamps[i];
                    CachedCorridorLamp c = default;
                    if (entry.alarmLight != null)
                    {
                        c.baseAlarmIntensity = entry.alarmLight.intensity > 0.01f ? entry.alarmLight.intensity : 22f;
                        entry.alarmLight.enabled = false;
                    }
                    if (entry.bulbRenderer != null && entry.bulbRenderer.sharedMaterial != null)
                    {
                        Material m = entry.bulbRenderer.sharedMaterial;
                        c.baseBulbColor = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : Color.white;
                        c.bulbHasEmission = m.HasProperty(EmissionColorId);
                        c.baseBulbEmission = c.bulbHasEmission ? m.GetColor(EmissionColorId) : Color.black;
                    }
                    if (entry.coneRenderer != null && entry.coneRenderer.sharedMaterial != null)
                    {
                        Material m = entry.coneRenderer.sharedMaterial;
                        c.baseConeCore = m.HasProperty(CoreColorId) ? m.GetColor(CoreColorId) : Color.white;
                        c.baseConeOuter = m.HasProperty(OuterColorId) ? m.GetColor(OuterColorId) : Color.white;
                        c.baseConeIntensity = m.HasProperty(IntensityId) ? m.GetFloat(IntensityId) : 0.14f;
                    }
                    cachedCorridorLamps[i] = c;
                }
            }

            if (retroTvRenderers != null)
            {
                cachedTvScreens = new CachedTvScreen[retroTvRenderers.Length];
                for (int i = 0; i < retroTvRenderers.Length; i++)
                {
                    Renderer r = retroTvRenderers[i];
                    CachedTvScreen c = default;
                    if (r != null)
                    {
                        Material[] mats = r.sharedMaterials;
                        if (retroTvScreenMaterialIndex >= 0 && retroTvScreenMaterialIndex < mats.Length && mats[retroTvScreenMaterialIndex] != null)
                        {
                            Material m = mats[retroTvScreenMaterialIndex];
                            c.baseColor = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : Color.black;
                            c.baseEmission = m.HasProperty(EmissionColorId) ? m.GetColor(EmissionColorId) : Color.black;
                        }
                    }
                    cachedTvScreens[i] = c;
                }
            }

            if (stageHazeRenderers != null)
            {
                cachedHazes = new CachedHaze[stageHazeRenderers.Length];
                for (int i = 0; i < stageHazeRenderers.Length; i++)
                {
                    Renderer r = stageHazeRenderers[i];
                    CachedHaze c = default;
                    if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty(BaseColorId))
                    {
                        c.baseColor = r.sharedMaterial.GetColor(BaseColorId);
                    }
                    cachedHazes[i] = c;
                }
            }
        }

        public void SetOnAir(bool active, bool instant)
        {
            Initialize();
            bool wasOnAir = targetOnAir;
            targetOnAir = active;

            if (instant)
            {
                breakerFlickerTimer = 0f;
                currentBlend = active ? 1f : 0f;
                if (active)
                {
                    ApplyState(1f, 1f, 1f);
                }
                else
                {
                    RestoreNormalState();
                }
                return;
            }

            if (active && !wasOnAir)
            {
                breakerFlickerTimer = breakerFlickerDuration;
                EnemyProximityRegistry.AddDreadPulse(0.45f);
            }
        }

        private void Update()
        {
            if (!initialized) return;

            float target = targetOnAir ? 1f : 0f;
            if (!targetOnAir && currentBlend <= 0.0001f)
            {
                if (dirtyOffState)
                {
                    RestoreNormalState();
                }
                return;
            }

            currentBlend = Mathf.MoveTowards(currentBlend, target, Time.deltaTime * transitionSpeed);

            // Brief electrical breaker double-dip right as ON AIR slams active.
            float flickerMul = 1f;
            if (breakerFlickerTimer > 0f)
            {
                breakerFlickerTimer = Mathf.Max(0f, breakerFlickerTimer - Time.deltaTime);
                float u = 1f - (breakerFlickerTimer / Mathf.Max(breakerFlickerDuration, 0.01f));
                if (u < 0.22f) flickerMul = 0.22f;
                else if (u < 0.40f) flickerMul = 1.12f;
                else if (u < 0.58f) flickerMul = 0.34f;
                else flickerMul = Mathf.Lerp(0.34f, 1.15f, (u - 0.58f) / 0.42f);
            }

            float wave = 0.5f + 0.5f * Mathf.Sin(Time.time * alarmPulseSpeed);
            float pulse = (1f - alarmPulseDepth * 0.5f) + wave * alarmPulseDepth;
            ApplyState(currentBlend, pulse, flickerMul);
        }

        private void ApplyState(float blend, float pulse, float flickerMul)
        {
            dirtyOffState = blend > 0.0001f;
            float smoothBlend = blend * blend * (3f - 2f * blend);
            float wave01 = Mathf.Clamp01((pulse - (1f - alarmPulseDepth * 0.5f)) / Mathf.Max(alarmPulseDepth, 0.001f));
            Color alertSpotColor = Color.Lerp(alertSpotColorLow, alertSpotColorHigh, wave01);
            float spotEnergy = Mathf.Lerp(1f, alertSpotIntensityScale * pulse, smoothBlend) * flickerMul;

            if (spotlights != null && cachedSpotlights != null)
            {
                for (int i = 0; i < spotlights.Length; i++)
                {
                    SpotlightEntry entry = spotlights[i];
                    CachedSpotlight c = cachedSpotlights[i];

                    if (entry.spotLight != null)
                    {
                        entry.spotLight.color = Color.Lerp(c.baseLightColor, alertSpotColor, smoothBlend);
                        entry.spotLight.intensity = c.baseLightIntensity * spotEnergy;
                    }

                    if (entry.beamRenderer != null)
                    {
                        entry.beamRenderer.GetPropertyBlock(propertyBlock);
                        propertyBlock.SetColor(CoreColorId, Color.Lerp(c.baseCoreColor, alertBeamCoreColor * pulse, smoothBlend));
                        propertyBlock.SetColor(OuterColorId, Color.Lerp(c.baseOuterColor, alertBeamOuterColor * pulse, smoothBlend));
                        propertyBlock.SetFloat(IntensityId, Mathf.Lerp(c.baseBeamIntensity, alertBeamIntensity * pulse, smoothBlend) * flickerMul);
                        entry.beamRenderer.SetPropertyBlock(propertyBlock);
                    }

                    if (entry.lensRenderer != null)
                    {
                        entry.lensRenderer.GetPropertyBlock(propertyBlock);
                        propertyBlock.SetColor(BaseColorId, Color.Lerp(c.baseLensColor, alertLensColor * pulse, smoothBlend) * flickerMul);
                        entry.lensRenderer.SetPropertyBlock(propertyBlock);
                    }

                    if (entry.dustRenderer != null)
                    {
                        entry.dustRenderer.GetPropertyBlock(propertyBlock);
                        propertyBlock.SetColor(TintId, Color.Lerp(c.baseDustTint, alertDustTint * pulse, smoothBlend));
                        entry.dustRenderer.SetPropertyBlock(propertyBlock);
                    }
                }
            }

            if (corridorLamps != null && cachedCorridorLamps != null)
            {
                for (int i = 0; i < corridorLamps.Length; i++)
                {
                    CorridorLampEntry entry = corridorLamps[i];
                    CachedCorridorLamp c = cachedCorridorLamps[i];

                    // Subtle phase offset along corridors so alarm beacons feel alive rather than rigid.
                    float localWave = 0.5f + 0.5f * Mathf.Sin(Time.time * (alarmPulseSpeed * 1.15f) + i * 0.65f);
                    float localPulse = 0.72f + 0.52f * localWave;

                    if (entry.alarmLight != null)
                    {
                        bool enableAlarm = smoothBlend > 0.02f;
                        entry.alarmLight.enabled = enableAlarm;
                        if (enableAlarm)
                        {
                            entry.alarmLight.intensity = c.baseAlarmIntensity * smoothBlend * localPulse * flickerMul;
                        }
                    }

                    if (entry.bulbRenderer != null)
                    {
                        entry.bulbRenderer.GetPropertyBlock(propertyBlock);
                        propertyBlock.SetColor(BaseColorId, Color.Lerp(c.baseBulbColor, alertCorridorBulbBase, smoothBlend));
                        if (c.bulbHasEmission)
                        {
                            propertyBlock.SetColor(EmissionColorId, Color.Lerp(c.baseBulbEmission, alertCorridorBulbEmission * localPulse, smoothBlend) * flickerMul);
                        }
                        entry.bulbRenderer.SetPropertyBlock(propertyBlock);
                    }

                    if (entry.coneRenderer != null)
                    {
                        entry.coneRenderer.GetPropertyBlock(propertyBlock);
                        propertyBlock.SetColor(CoreColorId, Color.Lerp(c.baseConeCore, alertBeamCoreColor * localPulse, smoothBlend));
                        propertyBlock.SetColor(OuterColorId, Color.Lerp(c.baseConeOuter, alertBeamOuterColor * localPulse, smoothBlend));
                        propertyBlock.SetFloat(IntensityId, Mathf.Lerp(c.baseConeIntensity, alertCorridorConeIntensity * localPulse, smoothBlend) * flickerMul);
                        entry.coneRenderer.SetPropertyBlock(propertyBlock);
                    }
                }
            }

            if (retroTvRenderers != null && cachedTvScreens != null)
            {
                float t = Time.time * 13.5f;
                for (int i = 0; i < retroTvRenderers.Length; i++)
                {
                    Renderer r = retroTvRenderers[i];
                    if (r == null) continue;
                    CachedTvScreen c = cachedTvScreens[i];
                    float staticJitter = 0.72f + 0.40f * Mathf.PerlinNoise(t, i * 1.37f);

                    r.GetPropertyBlock(propertyBlock, retroTvScreenMaterialIndex);
                    propertyBlock.SetColor(BaseColorId, Color.Lerp(c.baseColor, alertTvBaseColor, smoothBlend));
                    propertyBlock.SetColor(EmissionColorId, Color.Lerp(c.baseEmission, alertTvEmissionColor * staticJitter, smoothBlend) * flickerMul);
                    propertyBlock.SetFloat(AlertLevelId, Mathf.Clamp01(smoothBlend * flickerMul));
                    r.SetPropertyBlock(propertyBlock, retroTvScreenMaterialIndex);
                }
            }

            if (stageHazeRenderers != null && cachedHazes != null)
            {
                for (int i = 0; i < stageHazeRenderers.Length; i++)
                {
                    Renderer r = stageHazeRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(propertyBlock);
                    propertyBlock.SetColor(BaseColorId, Color.Lerp(cachedHazes[i].baseColor, alertHazeColor, smoothBlend));
                    r.SetPropertyBlock(propertyBlock);
                }
            }

            if (onAirDangerVolume != null)
            {
                float volPulse = Mathf.Lerp(0.86f, 1.0f, wave01);
                onAirDangerVolume.weight = smoothBlend * volumeMaxWeight * volPulse;
            }
        }

        private void RestoreNormalState()
        {
            dirtyOffState = false;

            if (spotlights != null && cachedSpotlights != null)
            {
                for (int i = 0; i < spotlights.Length; i++)
                {
                    SpotlightEntry entry = spotlights[i];
                    CachedSpotlight c = cachedSpotlights[i];
                    if (entry.spotLight != null)
                    {
                        entry.spotLight.color = c.baseLightColor;
                        entry.spotLight.intensity = c.baseLightIntensity;
                    }
                    if (entry.beamRenderer != null) entry.beamRenderer.SetPropertyBlock(null);
                    if (entry.lensRenderer != null) entry.lensRenderer.SetPropertyBlock(null);
                    if (entry.dustRenderer != null) entry.dustRenderer.SetPropertyBlock(null);
                }
            }

            if (corridorLamps != null)
            {
                for (int i = 0; i < corridorLamps.Length; i++)
                {
                    CorridorLampEntry entry = corridorLamps[i];
                    if (entry.alarmLight != null) entry.alarmLight.enabled = false;
                    if (entry.bulbRenderer != null) entry.bulbRenderer.SetPropertyBlock(null);
                    if (entry.coneRenderer != null) entry.coneRenderer.SetPropertyBlock(null);
                }
            }

            if (retroTvRenderers != null)
            {
                for (int i = 0; i < retroTvRenderers.Length; i++)
                {
                    if (retroTvRenderers[i] != null)
                    {
                        retroTvRenderers[i].SetPropertyBlock(null, retroTvScreenMaterialIndex);
                    }
                }
            }

            if (stageHazeRenderers != null)
            {
                for (int i = 0; i < stageHazeRenderers.Length; i++)
                {
                    if (stageHazeRenderers[i] != null)
                    {
                        stageHazeRenderers[i].SetPropertyBlock(null);
                    }
                }
            }

            if (onAirDangerVolume != null)
            {
                onAirDangerVolume.weight = 0f;
            }
        }

#if UNITY_EDITOR
        [ContextMenu("Preview ON AIR Danger")]
        private void EditorPreviewOnAir()
        {
            initialized = false;
            SetOnAir(true, instant: true);
        }

        [ContextMenu("Preview Normal Mode")]
        private void EditorPreviewNormal()
        {
            SetOnAir(false, instant: true);
        }
#endif
    }
}
