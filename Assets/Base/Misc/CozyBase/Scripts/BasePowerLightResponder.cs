using System;
using System.Collections;
using System.Collections.Generic;
using Base.BaseUpgrader;
using UnityEngine;

namespace Base.CozyBase
{
    [DisallowMultipleComponent]
    public sealed class BasePowerLightResponder : MonoBehaviour
    {
        [Serializable]
        public struct EmissiveEntry
        {
            public Renderer renderer;
            [Min(0)] public int materialIndex;
            public string colorProperty;
        }

        private struct CachedEmissive
        {
            public Renderer renderer;
            public int materialIndex;
            public int propertyId;
            public Color baseColor;
            public bool valid;
        }

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Power Grid")]
        [SerializeField] private PowerGrid powerGrid;

        [Header("Controlled Lights & Visuals")]
        [SerializeField] private Light[] controlledLights = Array.Empty<Light>();
        [SerializeField] private EmissiveEntry[] emissiveRenderers = Array.Empty<EmissiveEntry>();
        [SerializeField] private GameObject[] toggleObjectsDuringBlackout = Array.Empty<GameObject>();

        [Header("Audio")]
        [SerializeField] private AudioSource flickerAudioSource;
        [SerializeField] private AudioClip flickerClip;

        [Header("Transition & Hum Settings")]
        [SerializeField, Min(0.01f)] private float sputterDuration = 0.45f;
        [SerializeField, Min(0.01f)] private float restoreDuration = 0.65f;
        [SerializeField] private bool enableSubtleHumBreath = false;
        [SerializeField, Range(0f, 0.25f)] private float breathAmplitude = 0.02f;
        [SerializeField, Min(0f)] private float breathSpeed = 1.6f;

        private float[] baseLightIntensities = Array.Empty<float>();
        private bool[] baseLightEnabled = Array.Empty<bool>();
        private CachedEmissive[] cachedEmissives = Array.Empty<CachedEmissive>();
        private MaterialPropertyBlock propertyBlock;

        private Coroutine transitionCoroutine;
        private float currentFactor = 1f;
        private float breathPhaseOffset;
        private bool isOverloaded;
        private bool hasStarted;

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();

            Vector3 pos = transform.position;
            breathPhaseOffset = (pos.x * 1.37f + pos.y * 0.73f + pos.z * 2.19f) % (Mathf.PI * 2f);

            CacheLights();
            CacheEmissiveEntries();
        }

        private void OnEnable()
        {
            if (powerGrid != null)
            {
                powerGrid.IsGridOverloaded.OnValueChanged += HandleOverloadChanged;
            }

            if (hasStarted)
            {
                bool overloaded = powerGrid != null && powerGrid.IsGridOverloaded.Value;
                ApplyStateImmediate(overloaded);
            }
        }

        private void Start()
        {
            hasStarted = true;
            bool overloaded = powerGrid != null && powerGrid.IsGridOverloaded.Value;
            ApplyStateImmediate(overloaded);
        }

        private void OnDisable()
        {
            if (powerGrid != null)
            {
                powerGrid.IsGridOverloaded.OnValueChanged -= HandleOverloadChanged;
            }

            StopTransition();
        }

        private void Update()
        {
            if (!enableSubtleHumBreath || isOverloaded || transitionCoroutine != null || breathAmplitude <= 0f)
            {
                return;
            }

            float t = Time.time * breathSpeed;
            float wave = Mathf.Sin(t + breathPhaseOffset) * 0.7f
                + Mathf.Sin(t * 2.13f + breathPhaseOffset * 1.7f) * 0.3f;
            float factor = Mathf.Max(0f, 1f + wave * breathAmplitude);
            currentFactor = factor;
            ApplyVisualFactor(factor, lightsEnabled: true);
        }

        private void CacheLights()
        {
            int count = controlledLights != null ? controlledLights.Length : 0;
            baseLightIntensities = new float[count];
            baseLightEnabled = new bool[count];

            for (int i = 0; i < count; i++)
            {
                Light lightComponent = controlledLights[i];
                if (lightComponent == null) continue;

                baseLightIntensities[i] = lightComponent.intensity;
                baseLightEnabled[i] = lightComponent.enabled;
            }
        }

        private void CacheEmissiveEntries()
        {
            int count = emissiveRenderers != null ? emissiveRenderers.Length : 0;
            cachedEmissives = new CachedEmissive[count];
            if (count == 0) return;

            var sharedMaterials = new List<Material>(4);
            for (int i = 0; i < count; i++)
            {
                EmissiveEntry entry = emissiveRenderers[i];
                if (entry.renderer == null) continue;

                sharedMaterials.Clear();
                entry.renderer.GetSharedMaterials(sharedMaterials);

                int matIndex = entry.materialIndex;
                if (matIndex < 0 || matIndex >= sharedMaterials.Count) continue;

                Material material = sharedMaterials[matIndex];
                if (material == null) continue;

                int propertyId;
                if (!string.IsNullOrWhiteSpace(entry.colorProperty))
                {
                    propertyId = Shader.PropertyToID(entry.colorProperty);
                    if (!material.HasProperty(propertyId)) continue;
                }
                else if (material.HasProperty(EmissionColorId))
                {
                    propertyId = EmissionColorId;
                }
                else if (material.HasProperty(BaseColorId))
                {
                    propertyId = BaseColorId;
                }
                else
                {
                    continue;
                }

                cachedEmissives[i] = new CachedEmissive
                {
                    renderer = entry.renderer,
                    materialIndex = matIndex,
                    propertyId = propertyId,
                    baseColor = material.GetColor(propertyId),
                    valid = true
                };
            }
        }

        private void HandleOverloadChanged(bool previousValue, bool newValue)
        {
            if (previousValue == newValue) return;

            StopTransition();

            if (newValue)
            {
                if (flickerAudioSource != null && flickerClip != null)
                {
                    flickerAudioSource.PlayOneShot(flickerClip);
                }

                transitionCoroutine = StartCoroutine(FlickerOutRoutine());
            }
            else
            {
                transitionCoroutine = StartCoroutine(RestorePowerRoutine());
            }
        }

        private void StopTransition()
        {
            if (transitionCoroutine != null)
            {
                StopCoroutine(transitionCoroutine);
                transitionCoroutine = null;
            }
        }

        private void ApplyStateImmediate(bool overloaded)
        {
            StopTransition();
            isOverloaded = overloaded;
            currentFactor = overloaded ? 0f : 1f;
            ApplyVisualFactor(currentFactor, lightsEnabled: !overloaded);
            SetToggleObjectsActive(!overloaded);
        }

        private IEnumerator FlickerOutRoutine()
        {
            isOverloaded = true;
            float startFactor = currentFactor;
            float duration = Mathf.Max(0.01f, sputterDuration);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float factor = startFactor * EvaluateSputterEnvelope(t);
                currentFactor = factor;
                ApplyVisualFactor(factor, lightsEnabled: true);
                yield return null;
            }

            currentFactor = 0f;
            ApplyVisualFactor(0f, lightsEnabled: false);
            SetToggleObjectsActive(false);
            transitionCoroutine = null;
        }

        private IEnumerator RestorePowerRoutine()
        {
            isOverloaded = false;
            SetToggleObjectsActive(true);

            float startFactor = currentFactor;
            float peakFactor = Mathf.Max(startFactor, 1.08f);
            float duration = Mathf.Max(0.01f, restoreDuration);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                float factor;
                if (t < 0.75f)
                {
                    float u = Mathf.SmoothStep(0f, 1f, t / 0.75f);
                    factor = Mathf.Lerp(startFactor, peakFactor, u);
                }
                else
                {
                    float u = Mathf.SmoothStep(0f, 1f, (t - 0.75f) / 0.25f);
                    factor = Mathf.Lerp(peakFactor, 1f, u);
                }

                currentFactor = factor;
                ApplyVisualFactor(factor, lightsEnabled: true);
                yield return null;
            }

            currentFactor = 1f;
            ApplyVisualFactor(1f, lightsEnabled: true);
            transitionCoroutine = null;
        }

        private static float EvaluateSputterEnvelope(float t)
        {
            if (t < 0.15f)
            {
                return Mathf.Lerp(1f, 0.25f, t / 0.15f);
            }

            if (t < 0.28f)
            {
                return Mathf.Lerp(0.25f, 0.88f, (t - 0.15f) / 0.13f);
            }

            if (t < 0.44f)
            {
                return Mathf.Lerp(0.88f, 0.12f, (t - 0.28f) / 0.16f);
            }

            if (t < 0.56f)
            {
                return Mathf.Lerp(0.12f, 0.52f, (t - 0.44f) / 0.12f);
            }

            if (t < 0.72f)
            {
                return Mathf.Lerp(0.52f, 0.08f, (t - 0.56f) / 0.16f);
            }

            float cool = 1f - Mathf.Clamp01((t - 0.72f) / 0.28f);
            return 0.08f * cool * cool;
        }

        private void ApplyVisualFactor(float factor, bool lightsEnabled)
        {
            int lightCount = controlledLights != null ? controlledLights.Length : 0;
            for (int i = 0; i < lightCount; i++)
            {
                Light lightComponent = controlledLights[i];
                if (lightComponent == null) continue;

                bool shouldEnable = lightsEnabled && baseLightEnabled[i];
                if (lightComponent.enabled != shouldEnable)
                {
                    lightComponent.enabled = shouldEnable;
                }

                lightComponent.intensity = shouldEnable ? baseLightIntensities[i] * factor : 0f;
            }

            for (int i = 0; i < cachedEmissives.Length; i++)
            {
                CachedEmissive entry = cachedEmissives[i];
                if (!entry.valid || entry.renderer == null) continue;

                Color scaled = new Color(
                    entry.baseColor.r * factor,
                    entry.baseColor.g * factor,
                    entry.baseColor.b * factor,
                    entry.baseColor.a);

                entry.renderer.GetPropertyBlock(propertyBlock, entry.materialIndex);
                propertyBlock.SetColor(entry.propertyId, scaled);
                entry.renderer.SetPropertyBlock(propertyBlock, entry.materialIndex);
            }
        }

        private void SetToggleObjectsActive(bool active)
        {
            if (toggleObjectsDuringBlackout == null) return;

            for (int i = 0; i < toggleObjectsDuringBlackout.Length; i++)
            {
                GameObject target = toggleObjectsDuringBlackout[i];
                if (target != null && target.activeSelf != active)
                {
                    target.SetActive(active);
                }
            }
        }
    }
}
