using FileSystem.Scripts;
using Player.Movement;
using UnityEngine;

namespace Scenes.Christmas
{
    /// <summary>
    /// Drives a dense 3-layer howling polar blizzard around the local player camera on the
    /// Christmas surface: heavy driving snowflakes, high-speed wind sleet streaks, and close-range
    /// rushing snow-fog wisps, with dynamic storm gusts that periodically thicken fog and swell
    /// the blizzard wind audio. Suppresses cleanly while underground in Lobby and scales with
    /// graphics quality settings.
    /// </summary>
    public sealed class ChristmasSnowfallFollower : MonoBehaviour
    {
        [Header("Particle Systems")]
        [SerializeField] private ParticleSystem primarySnow;
        [SerializeField] private ParticleSystem windFlurrySnow;
        [SerializeField] private ParticleSystem stormWisps;

        [Header("Follow Placement")]
        [SerializeField] private float heightAboveCamera = 6.5f;
        [SerializeField] private float forwardLead = 4.0f;
        [SerializeField] private Vector3 upwindOffset = new(9.0f, 0f, 5.5f);
        [SerializeField] private float undergroundCutoffY = -20f;

        [Header("Blizzard Gust Dynamics")]
        [SerializeField] private bool enableStormGusts = true;
        [SerializeField, Min(0.01f)] private float gustSpeed = 0.055f;
        [SerializeField, Range(0f, 1f)] private float gustEmissionBoost = 0.65f;
        [SerializeField, Range(0f, 0.5f)] private float gustFogBoost = 0.22f;
        [SerializeField] private AudioSource windAudioSource;
        [SerializeField, Range(0f, 0.5f)] private float gustAudioPitchBoost = 0.14f;

        [Header("Quality Scaling")]
        [SerializeField, Range(0.1f, 1f)] private float performantMultiplier = 0.45f;
        [SerializeField, Range(0.1f, 1f)] private float balancedMultiplier = 0.75f;
        [SerializeField, Range(0.1f, 1f)] private float highFidelityMultiplier = 1.0f;

        private Camera cachedCamera;
        private float authoredPrimaryRate = 650f;
        private float authoredFlurryRate = 520f;
        private float authoredWispRate = 26f;
        private float qualityMultiplier = 1f;
        private float baseFogDensity;
        private bool capturedBaseFog;
        private float baseWindPitch = 1f;
        private bool emissionActive = true;

        private void Awake()
        {
            if (primarySnow != null)
                authoredPrimaryRate = primarySnow.emission.rateOverTimeMultiplier;
            if (windFlurrySnow != null)
                authoredFlurryRate = windFlurrySnow.emission.rateOverTimeMultiplier;
            if (stormWisps != null)
                authoredWispRate = stormWisps.emission.rateOverTimeMultiplier;
            if (windAudioSource != null)
                baseWindPitch = windAudioSource.pitch;
        }

        private void OnEnable()
        {
            baseFogDensity = RenderSettings.fogDensity;
            capturedBaseFog = true;
            SettingsFile.OnSettingsChanged += ApplyQualityTier;
            ApplyQualityTier();
        }

        private void OnDisable()
        {
            SettingsFile.OnSettingsChanged -= ApplyQualityTier;
            if (capturedBaseFog)
            {
                RenderSettings.fogDensity = baseFogDensity;
                capturedBaseFog = false;
            }
            if (windAudioSource != null)
            {
                windAudioSource.pitch = baseWindPitch;
            }
        }

        private void LateUpdate()
        {
            if (cachedCamera == null && PlayerMovement.Instance != null)
            {
                cachedCamera = PlayerMovement.Instance.playerCamera;
            }
            if (cachedCamera == null) return;

            Transform camT = cachedCamera.transform;
            Vector3 camPos = camT.position;
            bool onSurface = camPos.y > undergroundCutoffY;

            if (onSurface != emissionActive)
            {
                emissionActive = onSurface;
                SetEmissionEnabled(primarySnow, onSurface);
                SetEmissionEnabled(windFlurrySnow, onSurface);
                SetEmissionEnabled(stormWisps, onSurface);
                if (!onSurface && capturedBaseFog)
                {
                    RenderSettings.fogDensity = baseFogDensity;
                }
            }

            if (!onSurface) return;

            Vector3 flatForward = camT.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude > 0.001f)
            {
                flatForward.Normalize();
            }
            transform.position = new Vector3(
                camPos.x + flatForward.x * forwardLead + upwindOffset.x,
                camPos.y + heightAboveCamera + upwindOffset.y,
                camPos.z + flatForward.z * forwardLead + upwindOffset.z);

            if (enableStormGusts)
            {
                // Organic howling gust surges that periodically cut visibility tighter
                float n1 = Mathf.PerlinNoise(Time.time * gustSpeed, 13.7f);
                float n2 = Mathf.PerlinNoise(Time.time * (gustSpeed * 2.7f), 41.3f);
                float raw = Mathf.Clamp01((n1 * 0.72f + n2 * 0.28f - 0.35f) / 0.50f);
                float gust = raw * raw * (3f - 2f * raw);

                ApplyEmissionRates(qualityMultiplier * (1f + gust * gustEmissionBoost));

                if (capturedBaseFog)
                {
                    RenderSettings.fogDensity = baseFogDensity * (1f + gust * gustFogBoost);
                }
                if (windAudioSource != null)
                {
                    windAudioSource.pitch = baseWindPitch + gust * gustAudioPitchBoost;
                }
            }
        }

        private void ApplyQualityTier()
        {
            int qualityLevel = QualitySettings.GetQualityLevel();
            if (GameFileHandler.Instance != null &&
                GameFileHandler.Instance.SearchForFileByName("Settings") is SettingsFile settings &&
                settings.save != null && settings.save.qualityLevel >= 0)
            {
                qualityLevel = Mathf.Clamp(settings.save.qualityLevel, 0, 2);
            }

            qualityMultiplier = qualityLevel switch
            {
                0 => performantMultiplier,
                1 => balancedMultiplier,
                _ => highFidelityMultiplier
            };

            ApplyEmissionRates(qualityMultiplier);
        }

        private void ApplyEmissionRates(float scale)
        {
            if (primarySnow != null)
            {
                var em = primarySnow.emission;
                em.rateOverTimeMultiplier = authoredPrimaryRate * scale;
            }
            if (windFlurrySnow != null)
            {
                var em = windFlurrySnow.emission;
                em.rateOverTimeMultiplier = authoredFlurryRate * scale;
            }
            if (stormWisps != null)
            {
                var em = stormWisps.emission;
                em.rateOverTimeMultiplier = authoredWispRate * scale;
            }
        }

        private static void SetEmissionEnabled(ParticleSystem ps, bool enabled)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.enabled = enabled;
        }
    }
}
