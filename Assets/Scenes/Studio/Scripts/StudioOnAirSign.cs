using TMPro;
using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Presentation controller for a studio ON AIR lightbox (red emissive screen, TMP label and optional glow light).
    /// Driven by <see cref="StudioBroadcastController"/> so all signs stay in sync with the broadcast phase.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioOnAirSign : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("References")]
        [SerializeField] private Renderer screenRenderer;
        [SerializeField, Min(0)] private int screenMaterialIndex = 2;
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private Light optionalGlowLight;

        [Header("Colors")]
        [SerializeField] private Color offScreenBase = new(0.16f, 0.02f, 0.02f, 1f);
        [SerializeField] private Color offScreenEmission = new(0.08f, 0.008f, 0.008f, 1f);
        [SerializeField] private Color onAirScreenBase = new(0.65f, 0.04f, 0.03f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color onAirScreenEmission = new(3.2f, 0.18f, 0.10f, 1f);

        [SerializeField] private Color offTextColor = new(0.35f, 0.08f, 0.08f, 0.65f);
        [SerializeField] private Color onAirTextColor = new(1.0f, 0.94f, 0.88f, 1f);

        [Header("Live Pulse")]
        [SerializeField, Range(0f, 0.5f)] private float pulseAmplitude = 0.16f;
        [SerializeField, Min(0.1f)] private float pulseSpeed = 3.2f;

        private MaterialPropertyBlock propertyBlock;
        private bool isOnAir;
        private bool initialized;
        private float baseLightIntensity;

        private void Awake()
        {
            Initialize();
            ApplyVisuals(false, 1f);
        }

        private void Initialize()
        {
            if (initialized) return;
            initialized = true;
            propertyBlock = new MaterialPropertyBlock();
            if (optionalGlowLight != null)
            {
                baseLightIntensity = optionalGlowLight.intensity;
            }
        }

        public void SetOnAir(bool active)
        {
            Initialize();
            isOnAir = active;
            ApplyVisuals(active, 1f);
        }

        private void Update()
        {
            if (!isOnAir || pulseAmplitude <= 0.001f) return;

            float pulse = 1f + Mathf.Sin(Time.time * pulseSpeed) * pulseAmplitude;
            ApplyVisuals(true, pulse);
        }

        private void ApplyVisuals(bool active, float pulseMultiplier)
        {
            if (screenRenderer != null && screenMaterialIndex >= 0)
            {
                screenRenderer.GetPropertyBlock(propertyBlock, screenMaterialIndex);
                propertyBlock.SetColor(BaseColorId, active ? onAirScreenBase : offScreenBase);
                propertyBlock.SetColor(EmissionColorId, active ? onAirScreenEmission * pulseMultiplier : offScreenEmission);
                screenRenderer.SetPropertyBlock(propertyBlock, screenMaterialIndex);
            }

            if (labelText != null)
            {
                labelText.color = active ? onAirTextColor : offTextColor;
            }

            if (optionalGlowLight != null)
            {
                optionalGlowLight.enabled = active;
                if (active)
                {
                    optionalGlowLight.intensity = baseLightIntensity * pulseMultiplier;
                }
            }
        }
    }
}
