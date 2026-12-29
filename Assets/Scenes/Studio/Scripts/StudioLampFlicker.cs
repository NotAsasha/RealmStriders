using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Sporadic erratic ballast micro-flicker for failing backstage corridor lamps.
    /// Automatically pauses during ON AIR so <see cref="StudioBroadcastLighting"/> retains full control.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioLampFlicker : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        [Header("References")]
        [SerializeField] private Renderer bulbRenderer;
        [SerializeField] private Renderer coneRenderer;

        [Header("Flicker Timing")]
        [SerializeField] private Vector2 calmIntervalRange = new(3.5f, 9.5f);
        [SerializeField] private Vector2 burstDurationRange = new(0.28f, 0.85f);
        [SerializeField, Range(0f, 0.5f)] private float minDimMultiplier = 0.08f;

        private MaterialPropertyBlock propertyBlock;
        private Color baseBulbEmission;
        private float baseConeIntensity;
        private float stateTimer;
        private bool inBurst;
        private bool appliedOverride;

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();
            if (bulbRenderer != null && bulbRenderer.sharedMaterial != null && bulbRenderer.sharedMaterial.HasProperty(EmissionColorId))
            {
                baseBulbEmission = bulbRenderer.sharedMaterial.GetColor(EmissionColorId);
            }
            if (coneRenderer != null && coneRenderer.sharedMaterial != null && coneRenderer.sharedMaterial.HasProperty(IntensityId))
            {
                baseConeIntensity = coneRenderer.sharedMaterial.GetFloat(IntensityId);
            }

            stateTimer = Random.Range(0.5f, calmIntervalRange.y);
        }

        private void OnDisable()
        {
            ClearOverride();
        }

        private void Update()
        {
            // Yield immediately to ON AIR broadcast alarm controller
            if (StudioBroadcastController.ActiveInstance != null && StudioBroadcastController.ActiveInstance.IsOnAir)
            {
                inBurst = false;
                if (appliedOverride)
                {
                    appliedOverride = false;
                }
                return;
            }

            stateTimer -= Time.deltaTime;
            if (stateTimer <= 0f)
            {
                inBurst = !inBurst;
                stateTimer = inBurst
                    ? Random.Range(burstDurationRange.x, burstDurationRange.y)
                    : Random.Range(calmIntervalRange.x, calmIntervalRange.y);

                if (!inBurst)
                {
                    ClearOverride();
                    return;
                }
            }

            if (!inBurst) return;

            float n = Mathf.PerlinNoise(Time.time * 38f, transform.position.x * 0.7f);
            float mul = n < 0.42f ? minDimMultiplier : (n < 0.68f ? 0.48f : 1.12f);
            ApplyMultiplier(mul);
        }

        private void ApplyMultiplier(float mul)
        {
            appliedOverride = true;

            if (bulbRenderer != null)
            {
                bulbRenderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(EmissionColorId, baseBulbEmission * mul);
                bulbRenderer.SetPropertyBlock(propertyBlock);
            }

            if (coneRenderer != null)
            {
                coneRenderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetFloat(IntensityId, baseConeIntensity * mul);
                coneRenderer.SetPropertyBlock(propertyBlock);
            }
        }

        private void ClearOverride()
        {
            if (!appliedOverride) return;
            appliedOverride = false;
            if (bulbRenderer != null) bulbRenderer.SetPropertyBlock(null);
            if (coneRenderer != null) coneRenderer.SetPropertyBlock(null);
        }
    }
}
