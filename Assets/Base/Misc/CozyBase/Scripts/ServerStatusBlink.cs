using System;
using System.Collections.Generic;
using Base.BaseUpgrader;
using UnityEngine;

namespace Base.CozyBase
{
    [DisallowMultipleComponent]
    public sealed class ServerStatusBlink : MonoBehaviour
    {
        private struct CachedLed
        {
            public Renderer renderer;
            public bool hasEmissionColor;
            public bool hasBaseColor;
            public float phaseOffset;
            public float rateMultiplier;
            public bool valid;
        }

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("LED Renderers")]
        [SerializeField] private Renderer[] ledRenderers = Array.Empty<Renderer>();

        [Header("Blink Settings")]
        [SerializeField] private Color baseColor = new Color(0.25f, 1.0f, 0.45f, 1f);
        [SerializeField, Min(0f)] private float hdrIntensity = 2.5f;
        [SerializeField, Min(0f)] private float blinkRate = 1.8f;

        [Header("Power")]
        [SerializeField] private PowerGrid powerGrid;

        private CachedLed[] cachedLeds = Array.Empty<CachedLed>();
        private MaterialPropertyBlock propertyBlock;
        private bool isOverloaded;
        private bool appliedBlackout;
        private bool hasStarted;

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();
            CacheLedRenderers();
        }

        private void OnEnable()
        {
            if (powerGrid != null)
            {
                powerGrid.IsGridOverloaded.OnValueChanged += HandleOverloadChanged;
            }

            if (hasStarted)
            {
                SyncPowerState();
            }
        }

        private void Start()
        {
            hasStarted = true;
            SyncPowerState();
        }

        private void OnDisable()
        {
            if (powerGrid != null)
            {
                powerGrid.IsGridOverloaded.OnValueChanged -= HandleOverloadChanged;
            }
        }

        private void Update()
        {
            if (cachedLeds.Length == 0) return;

            if (isOverloaded)
            {
                if (!appliedBlackout)
                {
                    ApplyBlackout();
                }

                return;
            }

            float time = Time.time;
            for (int i = 0; i < cachedLeds.Length; i++)
            {
                CachedLed led = cachedLeds[i];
                if (!led.valid || led.renderer == null) continue;

                float phase = time * (blinkRate * led.rateMultiplier) + led.phaseOffset;
                float primary = Mathf.Sin(phase * (Mathf.PI * 2f));
                float secondary = Mathf.Sin(phase * (2.71828f * Mathf.PI * 2f) + 1.1f);
                float pulse = primary * 0.65f + secondary * 0.35f;

                float level;
                if (pulse > 0.15f)
                {
                    level = 1f;
                }
                else if (pulse > -0.15f)
                {
                    level = Mathf.InverseLerp(-0.15f, 0.15f, pulse) * 0.88f + 0.12f;
                }
                else
                {
                    level = 0.12f;
                }

                ApplyLedLevel(led, level);
            }
        }

        private void CacheLedRenderers()
        {
            int count = ledRenderers != null ? ledRenderers.Length : 0;
            cachedLeds = new CachedLed[count];
            if (count == 0) return;

            var sharedMaterials = new List<Material>(2);
            for (int i = 0; i < count; i++)
            {
                Renderer target = ledRenderers[i];
                if (target == null) continue;

                sharedMaterials.Clear();
                target.GetSharedMaterials(sharedMaterials);
                if (sharedMaterials.Count == 0 || sharedMaterials[0] == null) continue;

                Material material = sharedMaterials[0];
                bool hasEmission = material.HasProperty(EmissionColorId);
                bool hasBase = material.HasProperty(BaseColorId);
                if (!hasEmission && !hasBase) continue;

                Vector3 pos = target.transform.position;
                float posSeed = pos.x * 3.17f + pos.y * 5.41f + pos.z * 2.63f;
                // Golden-ratio stagger keeps neighboring rack LEDs asynchronous.
                float phaseOffset = i * 0.6180339f + (posSeed - Mathf.Floor(posSeed));
                float rateMultiplier = 0.82f + ((i * 37) % 11) * 0.04f;

                cachedLeds[i] = new CachedLed
                {
                    renderer = target,
                    hasEmissionColor = hasEmission,
                    hasBaseColor = hasBase,
                    phaseOffset = phaseOffset,
                    rateMultiplier = rateMultiplier,
                    valid = true
                };
            }
        }

        private void HandleOverloadChanged(bool previousValue, bool newValue)
        {
            if (previousValue == newValue) return;

            isOverloaded = newValue;
            if (isOverloaded)
            {
                ApplyBlackout();
            }
            else
            {
                appliedBlackout = false;
            }
        }

        private void SyncPowerState()
        {
            isOverloaded = powerGrid != null && powerGrid.IsGridOverloaded.Value;
            if (isOverloaded)
            {
                ApplyBlackout();
            }
            else
            {
                appliedBlackout = false;
            }
        }

        private void ApplyBlackout()
        {
            for (int i = 0; i < cachedLeds.Length; i++)
            {
                CachedLed led = cachedLeds[i];
                if (!led.valid || led.renderer == null) continue;

                ApplyLedLevel(led, 0f);
            }

            appliedBlackout = true;
        }

        private void ApplyLedLevel(CachedLed led, float level)
        {
            led.renderer.GetPropertyBlock(propertyBlock);

            float hdrScale = level * hdrIntensity;
            if (led.hasEmissionColor)
            {
                propertyBlock.SetColor(EmissionColorId, new Color(
                    baseColor.r * hdrScale,
                    baseColor.g * hdrScale,
                    baseColor.b * hdrScale,
                    baseColor.a));

                if (led.hasBaseColor)
                {
                    propertyBlock.SetColor(BaseColorId, new Color(
                        baseColor.r * level,
                        baseColor.g * level,
                        baseColor.b * level,
                        baseColor.a));
                }
            }
            else if (led.hasBaseColor)
            {
                propertyBlock.SetColor(BaseColorId, new Color(
                    baseColor.r * hdrScale,
                    baseColor.g * hdrScale,
                    baseColor.b * hdrScale,
                    baseColor.a));
            }

            led.renderer.SetPropertyBlock(propertyBlock);
        }
    }
}
