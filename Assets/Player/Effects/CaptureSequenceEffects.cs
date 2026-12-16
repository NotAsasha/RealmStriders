using Enemy;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Player
{
    public struct CaptureSequenceAudioConfig
    {
        public AudioClip[] ErrorGlitchClips;
        public AudioClip TvOffClip;
        public AudioClip BoxCloseClip;
        public AudioClip FallbackLoop;
        public AudioClip FallbackPop;
        public float MasterVolume;
    }

    /// <summary>
    /// Lives at the capture point so the CRT shutdown horizontal phosphor line, lingering cathode
    /// dot, restrained containment vapor, visor micro-shock, and layered analog capture audio
    /// finish cleanly after the captured monster despawns and drops its EnemyCage.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CaptureSequenceEffects : MonoBehaviour
    {
        private const float LineAppearProgress = 0.42f;
        private const float TvOffProgress = 0.50f;
        private const float ImpactProgress = 0.85f;
        private const float BoxClosePeakOffsetSeconds = 0.35f; // Measured peak of BoxClose.wav
        private const float DotAfterglowDuration = 0.62f;
        private const float LightFadeDuration = 0.72f;
        private const float EffectTailDuration = 1.15f;
        private const float VisorPulseMaxDistance = 18f;
        private const int GeneratedAudioSampleRate = 22050;

        private static readonly int CaptureRingId = Shader.PropertyToID("_CaptureRing");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private static Mesh sharedQuadMesh;
        private static AudioClip generatedCrtChargeLoop;
        private static AudioClip generatedCrtShutdownSnap;

        private double startTime;
        private float sequenceDuration;
        private float tvOffTime;
        private float boxCloseTime;
        private float impactTime;
        private float endTime;
        private float radius;
        private Color accentColor;
        private CaptureSequenceAudioConfig audioConfig;
        private bool useLayeredClips;

        private Light glow;
        private AudioSource glitchSource;
        private AudioSource tvOffSource;
        private AudioSource boxCloseSource;
        private AudioClip chosenErrorClip;
        private AudioClip fallbackPopClip;

        private ParticleSystem vortex;
        private Transform crtLineTransform;
        private MeshRenderer crtLineRenderer;
        private MaterialPropertyBlock crtLineProps;
        private Camera cachedCamera;

        private bool tvOffPlayed;
        private bool boxClosePlayed;
        private bool released;

        public static void Play(Scene scene, Vector3 center, double startTime, float duration,
            float radius, Color color, CaptureSequenceAudioConfig audioConfig)
        {
            if (Time.unscaledTimeAsDouble - startTime >= duration + EffectTailDuration) return;

            GameObject root = new("Capture CRT Shutdown VFX");
            if (scene.IsValid()) SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = center;
            root.AddComponent<CaptureSequenceEffects>().Initialize(startTime, duration, radius, color, audioConfig);
        }

        public static void Play(Scene scene, Vector3 center, double startTime, float duration,
            float radius, Color color, float volume, AudioClip loop, AudioClip pop)
        {
            var config = new CaptureSequenceAudioConfig
            {
                FallbackLoop = loop,
                FallbackPop = pop,
                MasterVolume = volume
            };
            Play(scene, center, startTime, duration, radius, color, config);
        }

        private void Initialize(double localStartTime, float duration, float effectRadius, Color color,
            CaptureSequenceAudioConfig config)
        {
            startTime = localStartTime;
            sequenceDuration = Mathf.Max(0.1f, duration);
            tvOffTime = sequenceDuration * TvOffProgress;
            boxCloseTime = Mathf.Max(0.05f, sequenceDuration - BoxClosePeakOffsetSeconds);
            impactTime = sequenceDuration * ImpactProgress;
            endTime = sequenceDuration + EffectTailDuration;
            radius = Mathf.Max(0.75f, effectRadius);
            accentColor = Color.Lerp(new Color(1.0f, 0.56f, 0.16f, 1f), color, 0.55f);
            audioConfig = config;
            cachedCamera = Camera.main;

            glow = gameObject.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.shadows = LightShadows.None;

            chosenErrorClip = PickRandomClip(config.ErrorGlitchClips);
            useLayeredClips = chosenErrorClip != null || config.TvOffClip != null || config.BoxCloseClip != null;

            glitchSource = CreateSpatialAudioSource();
            if (useLayeredClips)
            {
                tvOffSource = CreateSpatialAudioSource();
                boxCloseSource = CreateSpatialAudioSource();
            }
            else
            {
                fallbackPopClip = config.FallbackPop != null
                    ? config.FallbackPop
                    : (generatedCrtShutdownSnap ??= CreateCrtShutdownSnap());
            }

            CreateCrtShutdownLine();

            float elapsed = (float)(Time.unscaledTimeAsDouble - startTime);
            if (elapsed < impactTime)
            {
                vortex = CreateParticleEffect("CaptureEffects/CaptureVortex", CaptureParticleEffectKind.Vortex);
                if (elapsed > 0f)
                {
                    vortex.Simulate(Mathf.Min(elapsed, vortex.main.startLifetime.constantMax), true, true, false);
                    vortex.Play(true);
                }

                if (useLayeredClips)
                {
                    if (chosenErrorClip != null && elapsed < chosenErrorClip.length)
                    {
                        glitchSource.clip = chosenErrorClip;
                        glitchSource.loop = false;
                        glitchSource.pitch = Random.Range(0.95f, 1.06f);
                        glitchSource.volume = config.MasterVolume * 0.80f;
                        glitchSource.time = Mathf.Max(0f, elapsed);
                        glitchSource.Play();
                    }
                }
                else
                {
                    glitchSource.clip = config.FallbackLoop != null
                        ? config.FallbackLoop
                        : (generatedCrtChargeLoop ??= CreateCrtChargeLoop());
                    glitchSource.loop = true;
                    glitchSource.Play();
                }
            }

            ApplyElapsedTime(elapsed);
        }

        private AudioSource CreateSpatialAudioSource()
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.maxDistance = 22f;
            source.playOnAwake = false;
            return source;
        }

        private static AudioClip PickRandomClip(AudioClip[] clips)
        {
            if (clips == null || clips.Length == 0) return null;

            int validCount = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null) validCount++;
            }
            if (validCount == 0) return null;

            int pick = Random.Range(0, validCount);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null) continue;
                if (pick == 0) return clips[i];
                pick--;
            }
            return null;
        }

        private void Update()
        {
            ApplyElapsedTime((float)(Time.unscaledTimeAsDouble - startTime));
        }

        private void CreateCrtShutdownLine()
        {
            GameObject lineObj = new("CRT Shutdown Line");
            lineObj.transform.SetParent(transform, false);
            crtLineTransform = lineObj.transform;

            MeshFilter mf = lineObj.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateQuadMesh();

            crtLineRenderer = lineObj.AddComponent<MeshRenderer>();
            crtLineRenderer.sharedMaterial = CaptureParticleEffect.GetParticleMaterial();
            crtLineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            crtLineRenderer.receiveShadows = false;
            crtLineRenderer.enabled = false;

            crtLineProps = new MaterialPropertyBlock();
        }

        private void ApplyElapsedTime(float elapsed)
        {
            if (elapsed >= endTime)
            {
                Destroy(gameObject);
                return;
            }

            float progress = Mathf.Clamp01(elapsed / sequenceDuration);
            float charge = Mathf.SmoothStep(0f, 1f, elapsed / impactTime);
            float sinceImpact = elapsed - impactTime;

            UpdateCrtLineVisual(progress, sinceImpact);
            UpdateLight(charge, sinceImpact);
            UpdateAudio(elapsed, charge, sinceImpact);

            if (sinceImpact < 0f || released)
                return;

            released = true;
            if (vortex != null) vortex.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            TriggerLocalVisorShock();

            ParticleSystem flash = CreateParticleEffect("CaptureEffects/CaptureFlash", CaptureParticleEffectKind.Flash);
            if (sinceImpact < flash.main.startLifetime.constantMax)
            {
                flash.Simulate(sinceImpact, true, true, false);
                flash.Play(true);
            }
            else
            {
                flash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void UpdateAudio(float elapsed, float charge, float sinceImpact)
        {
            float master = audioConfig.MasterVolume;

            if (useLayeredClips)
            {
                // Layer 1: Duck the opening Error glitch cleanly as TvOff cuts in so the collapse reads sharply.
                if (glitchSource != null && glitchSource.isPlaying)
                {
                    float duck = 1f - Mathf.SmoothStep(tvOffTime - 0.04f, tvOffTime + 0.14f, elapsed);
                    glitchSource.volume = master * 0.80f * duck;
                    if (duck <= 0.01f) glitchSource.Stop();
                }

                // Layer 2: TvOff.wav (0.30s) synced with CRT horizontal ribbon collapsing to the pinpoint dot.
                if (!tvOffPlayed && elapsed >= tvOffTime && audioConfig.TvOffClip != null)
                {
                    tvOffPlayed = true;
                    float offset = elapsed - tvOffTime;
                    if (offset < audioConfig.TvOffClip.length)
                    {
                        tvOffSource.clip = audioConfig.TvOffClip;
                        tvOffSource.pitch = Random.Range(0.96f, 1.04f);
                        // TvOff.wav peaks around 0.53, so boost cleanly to match BoxClose & Error1.
                        tvOffSource.volume = Mathf.Min(1f, master * 1.15f);
                        tvOffSource.time = Mathf.Max(0f, offset);
                        tvOffSource.Play();
                    }
                }

                // Layer 3: BoxClose.wav (0.57s, slam peak at 0.35s) lands its heavy shut right as EnemyCage spawns.
                if (!boxClosePlayed && elapsed >= boxCloseTime && audioConfig.BoxCloseClip != null)
                {
                    boxClosePlayed = true;
                    float offset = elapsed - boxCloseTime;
                    if (offset < audioConfig.BoxCloseClip.length)
                    {
                        boxCloseSource.clip = audioConfig.BoxCloseClip;
                        boxCloseSource.pitch = Random.Range(0.95f, 1.03f);
                        boxCloseSource.volume = Mathf.Min(1f, master * 0.95f);
                        boxCloseSource.time = Mathf.Max(0f, offset);
                        boxCloseSource.Play();
                    }
                }

                return;
            }

            // Legacy procedural fallback when no CaptureSounds clips are assigned.
            if (sinceImpact < 0f)
            {
                glitchSource.volume = master * (0.35f + 0.65f * charge);
                glitchSource.pitch = Mathf.Lerp(0.85f, 1.48f, charge * charge);
            }
            else if (!released && fallbackPopClip != null)
            {
                glitchSource.Stop();
                glitchSource.pitch = 1f;
                if (sinceImpact < fallbackPopClip.length)
                {
                    glitchSource.loop = false;
                    glitchSource.clip = fallbackPopClip;
                    glitchSource.volume = master * 1.1f;
                    glitchSource.time = sinceImpact;
                    glitchSource.Play();
                }
            }
        }

        private void UpdateCrtLineVisual(float progress, float sinceImpact)
        {
            if (crtLineRenderer == null || crtLineTransform == null)
                return;

            if (progress < LineAppearProgress || sinceImpact >= DotAfterglowDuration)
            {
                crtLineRenderer.enabled = false;
                return;
            }

            crtLineRenderer.enabled = true;

            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main;
            if (cachedCamera != null)
            {
                Vector3 toCam = cachedCamera.transform.position - transform.position;
                toCam.y *= 0.35f;
                if (toCam.sqrMagnitude > 0.0001f)
                    crtLineTransform.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
            }

            float width;
            float height;
            Color lineCol;

            if (sinceImpact < 0f)
            {
                float t = Mathf.InverseLerp(LineAppearProgress, ImpactProgress, progress);
                float flareIn = Mathf.SmoothStep(0f, 1f, t * 3.5f);
                float hSnap = Mathf.Pow(Mathf.SmoothStep(0.32f, 1f, t), 2.6f);

                width = Mathf.Lerp(radius * 2.55f, 0.24f, hSnap) * flareIn;
                height = Mathf.Lerp(0.36f, 0.18f, hSnap) * (0.75f + 0.25f * flareIn);
                lineCol = Color.Lerp(accentColor, new Color(1f, 0.96f, 0.88f, 1f), Mathf.SmoothStep(0.2f, 0.9f, t));
                lineCol.a = Mathf.Clamp01(flareIn * 1.15f);
            }
            else
            {
                float dotT = Mathf.Clamp01(sinceImpact / DotAfterglowDuration);
                float shrink = 1f - Mathf.Pow(dotT, 0.7f);
                width = Mathf.Lerp(0.05f, 0.34f, shrink);
                height = Mathf.Lerp(0.04f, 0.22f, shrink);

                Color hotWhite = new(1f, 0.97f, 0.90f, 1f);
                lineCol = Color.Lerp(hotWhite, accentColor, Mathf.SmoothStep(0f, 0.65f, dotT));
                lineCol.a = Mathf.Pow(1f - dotT, 1.5f);
            }

            crtLineTransform.localScale = new Vector3(width, height, 1f);
            crtLineProps.Clear();
            crtLineProps.SetFloat(CaptureRingId, 2f);
            crtLineProps.SetColor(BaseColorId, lineCol);
            crtLineRenderer.SetPropertyBlock(crtLineProps);
        }

        private void UpdateLight(float charge, float sinceImpact)
        {
            if (glow == null) return;

            if (sinceImpact < 0f)
            {
                float step = Mathf.Floor(Time.unscaledTime * 16f);
                float flicker = 0.68f + 0.32f * DeterministicNoise((int)step + 17);
                glow.intensity = (1.6f + 4.2f * charge * charge) * flicker;
                glow.range = radius * Mathf.Lerp(2.0f, 4.4f, charge);
                glow.color = Color.Lerp(accentColor, new Color(1f, 0.94f, 0.82f), charge * 0.65f);
            }
            else
            {
                float fade = 1f - Mathf.SmoothStep(0f, 1f, sinceImpact / LightFadeDuration);
                float spike = Mathf.Exp(-sinceImpact * 18f) * 3.2f;
                glow.intensity = (2.8f * fade * fade) + spike;
                glow.range = radius * Mathf.Lerp(1.2f, 4.2f, fade);
                glow.color = Color.Lerp(accentColor, Color.white, Mathf.Clamp01(spike * 0.45f));
            }
        }

        private void TriggerLocalVisorShock()
        {
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main;
            if (cachedCamera == null) return;

            float dist = Vector3.Distance(cachedCamera.transform.position, transform.position);
            if (dist >= VisorPulseMaxDistance) return;

            float proximity = 1f - Mathf.Clamp01(dist / VisorPulseMaxDistance);
            EnemyProximityRegistry.AddDreadPulse(0.24f + 0.42f * proximity * proximity);
        }

        private ParticleSystem CreateParticleEffect(string resourcePath, CaptureParticleEffectKind fallbackKind)
        {
            GameObject prefab = Resources.Load<GameObject>(resourcePath);
            GameObject effectObject = prefab != null
                ? Instantiate(prefab, transform, false)
                : new GameObject(fallbackKind == CaptureParticleEffectKind.Vortex ? "Capture CRT Shards" : "Capture CRT Impact");

            if (prefab == null)
                effectObject.transform.SetParent(transform, false);

            if (!effectObject.TryGetComponent(out CaptureParticleEffect particleEffect))
            {
                particleEffect = effectObject.AddComponent<CaptureParticleEffect>();
                particleEffect.SetKind(fallbackKind);
            }

            return particleEffect.Play(accentColor, radius);
        }

        private static Mesh GetOrCreateQuadMesh()
        {
            if (sharedQuadMesh != null) return sharedQuadMesh;

            sharedQuadMesh = new Mesh { name = "CaptureCRTQuad" };
            sharedQuadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            sharedQuadMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            sharedQuadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            sharedQuadMesh.RecalculateBounds();
            return sharedQuadMesh;
        }

        private static AudioClip CreateCrtChargeLoop()
        {
            const float duration = 1f;
            int sampleCount = Mathf.RoundToInt(GeneratedAudioSampleRate * duration);
            float[] samples = new float[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)GeneratedAudioSampleRate;
                float hum = Mathf.Sin(t * Mathf.PI * 2f * 60f) * 0.24f
                          + Mathf.Sin(t * Mathf.PI * 2f * 180f) * 0.11f;
                float flyback = Mathf.Sin(t * Mathf.PI * 2f * 3150f + Mathf.Sin(t * 28f) * 1.4f) * 0.055f;
                float r = DeterministicNoise(i);
                float crackle = r > 0.985f ? (r - 0.985f) * 14f : (r - 0.5f) * 0.05f;
                samples[i] = Mathf.Clamp(hum + flyback + crackle, -0.9f, 0.9f);
            }

            AudioClip clip = AudioClip.Create("Generated CRT Charge Loop", sampleCount, 1, GeneratedAudioSampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateCrtShutdownSnap()
        {
            const float duration = 0.58f;
            int sampleCount = Mathf.RoundToInt(GeneratedAudioSampleRate * duration);
            float[] samples = new float[sampleCount];

            float phaseLow = 0f;
            float phaseChirp = 0f;
            float dt = 1f / GeneratedAudioSampleRate;

            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)GeneratedAudioSampleRate;
                float norm = t / duration;

                float lowFreq = Mathf.Lerp(210f, 42f, Mathf.Pow(norm, 0.45f));
                phaseLow += lowFreq * Mathf.PI * 2f * dt;
                float thunk = Mathf.Sin(phaseLow) * Mathf.Exp(-t * 11f) * 0.68f;

                float chirpEnv = Mathf.Exp(-t * 24f);
                float chirpFreq = Mathf.Lerp(4200f, 320f, Mathf.Clamp01(t / 0.15f));
                phaseChirp += chirpFreq * Mathf.PI * 2f * dt;
                float chirp = Mathf.Sin(phaseChirp) * chirpEnv * 0.28f;

                float n = DeterministicNoise(i * 3 + 7);
                float snap = (n - 0.5f) * 1.15f * Mathf.Exp(-t * 36f);
                samples[i] = Mathf.Clamp(thunk + chirp + snap, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create("Generated CRT Shutdown Snap", sampleCount, 1, GeneratedAudioSampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static float DeterministicNoise(int sampleIndex)
        {
            float value = Mathf.Sin(sampleIndex * 12.9898f) * 43758.5453f;
            return value - Mathf.Floor(value);
        }
    }
}
