using UnityEngine;

namespace Scenes.Christmas
{
    /// <summary>
    /// Subtle local cold-weather voltage wobble and occasional brief flicker for abandoned
    /// Christmas lampposts and star toppers, without per-frame allocations.
    /// </summary>
    public sealed class ChristmasLightFlicker : MonoBehaviour
    {
        [SerializeField] private Light targetLight;
        [SerializeField] private Renderer emissiveRenderer;
        [SerializeField] private int emissiveMaterialSlot = 0;
        [SerializeField, ColorUsage(false, true)] private Color baseEmissionColor = new(1.8f, 1.15f, 0.42f);
        [SerializeField, Range(0f, 1f)] private float wobbleAmplitude = 0.14f;
        [SerializeField, Min(0.2f)] private float wobbleSpeed = 3.2f;
        [SerializeField, Range(0f, 1f)] private float occasionalDipChance = 0.22f;
        [SerializeField] private float phaseOffset = 0f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private float baseIntensity = 2f;
        private MaterialPropertyBlock mpb;

        private void Awake()
        {
            if (targetLight != null)
            {
                baseIntensity = targetLight.intensity;
            }
            if (emissiveRenderer != null)
            {
                mpb = new MaterialPropertyBlock();
            }
        }

        private void Update()
        {
            float t = Time.time * wobbleSpeed + phaseOffset;
            float wave = Mathf.Sin(t) * 0.55f + Mathf.Sin(t * 2.73f + 1.1f) * 0.45f;
            float factor = 1f + wave * wobbleAmplitude;

            // Occasional brief icy voltage dip using smooth deterministic pseudo-noise
            float dipPulse = Mathf.PerlinNoise(Time.time * 4.5f + phaseOffset, phaseOffset * 0.37f);
            if (dipPulse < occasionalDipChance * 0.55f)
            {
                factor *= Mathf.Lerp(0.18f, 0.62f, dipPulse / Mathf.Max(0.01f, occasionalDipChance * 0.55f));
            }

            factor = Mathf.Clamp(factor, 0.12f, 1.25f);

            if (targetLight != null)
            {
                targetLight.intensity = baseIntensity * factor;
            }

            if (emissiveRenderer != null && mpb != null)
            {
                emissiveRenderer.GetPropertyBlock(mpb, emissiveMaterialSlot);
                mpb.SetColor(EmissionColorId, baseEmissionColor * factor);
                emissiveRenderer.SetPropertyBlock(mpb, emissiveMaterialSlot);
            }
        }
    }
}
