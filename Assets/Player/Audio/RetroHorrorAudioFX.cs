using Enemy;
using Unity.Netcode;
using UnityEngine;

namespace Player.Audio
{
    /// <summary>
    /// Real-time retro horror DSP filter placed on the local player's AudioListener GameObject.
    /// Drives:
    /// 1) True temporal Audio Datamoshing on death (codec buffer stutter loop, sample-rate decimation,
    ///    bitcrushing, tape-stop downward pitch melt, muffled low-pass) synced 1:1 to visual datamoshing.
    /// 2) Enemy proximity dread audio (sub-bass beating drone, synced muffled heartbeat, subtle tunnel low-pass).
    /// 3) Subtle 1990s camcorder microphone warm soft-clip saturation on sudden loud peaks.
    /// Zero allocations on both main and audio threads.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioListener))]
    public sealed class RetroHorrorAudioFX : MonoBehaviour
    {
        private const int RingFrames = 32768; // ~0.68s @ 48kHz, power-of-two for fast bitmask wrap
        private const int RingMask = RingFrames - 1;

        [Header("Ownership & Detection")]
        [SerializeField] private NetworkObject ownerNetworkObject;
        [SerializeField, Min(0.05f)] private float dreadScanInterval = 0.10f;
        [SerializeField, Min(2f)] private float dreadStartDistance = 17f;
        [SerializeField, Min(0.5f)] private float dreadMaxDistance = 3.2f;

        [Header("Death Audio Datamoshing")]
        [SerializeField, Range(0f, 1f)] private float datamoshIntensity = 0.92f;
        [SerializeField, Range(20f, 180f)] private float minStutterMs = 36f;
        [SerializeField, Range(40f, 260f)] private float maxStutterMs = 105f;
        [SerializeField, Range(200f, 3000f)] private float deathLowPassHz = 680f;
        [SerializeField, Range(0f, 0.08f)] private float deathStaticLevel = 0.022f;

        [Header("Enemy Dread Audio")]
        [SerializeField, Range(0f, 0.25f)] private float dreadSubDroneGain = 0.085f;
        [SerializeField, Range(0f, 0.35f)] private float dreadHeartbeatGain = 0.14f;
        [SerializeField, Range(1500f, 12000f)] private float dreadTunnelLowPassHz = 3600f;

        [Header("1990s Camcorder Mic Character")]
        [SerializeField] private bool enableCamcorderSoftClip = true;
        [SerializeField, Range(0.45f, 0.95f)] private float softClipThreshold = 0.72f;
        [SerializeField, Range(1.0f, 3.0f)] private float softClipDrive = 1.45f;

        // Pre-allocated audio-thread buffers (allocated once in Awake, never touched by GC)
        private float[] ringL;
        private float[] ringR;
        private int sampleRate = 48000;
        private bool dspReady;

        // Audio-thread DSP state
        private int writeIndex;
        private float readPhase;
        private int stutterAnchor;
        private int stutterLengthFrames = 2400;
        private int stutterRelatchCountdown;
        private bool wasMoshing;
        private int holdCounter;
        private float heldL;
        private float heldR;
        private float lpStateL;
        private float lpStateR;
        private float dronePhaseA;
        private float dronePhaseB;
        private float heartOscPhase;
        private uint rngState = 0x9E3779B9u;

        // Main-thread -> Audio-thread scalar parameters (32-bit float writes/reads are atomic)
        private volatile float sharedDeathMosh;
        private volatile float sharedDread;
        private volatile float sharedHeartbeat;
        private volatile float sharedNoiseAllowed = 1f;

        private float smoothedDread;
        private float nextDreadEvalTime;

        private void Awake()
        {
            sampleRate = Mathf.Max(AudioSettings.outputSampleRate, 22050);
            stutterLengthFrames = Mathf.Clamp(Mathf.RoundToInt(sampleRate * 0.055f), 256, RingFrames / 4);
        }

        private void OnEnable()
        {
            AudioSettings.OnAudioConfigurationChanged += HandleAudioConfigurationChanged;
            if (ownerNetworkObject != null && ownerNetworkObject.IsSpawned && !ownerNetworkObject.IsOwner)
            {
                enabled = false;
                return;
            }

            EnsureBuffers();
        }

        private void Start()
        {
            if (ownerNetworkObject != null && ownerNetworkObject.IsSpawned && !ownerNetworkObject.IsOwner)
            {
                enabled = false;
                return;
            }

            EnsureBuffers();
        }

        private void EnsureBuffers()
        {
            if (dspReady) return;
            sampleRate = Mathf.Max(AudioSettings.outputSampleRate, 22050);
            ringL = new float[RingFrames];
            ringR = new float[RingFrames];
            stutterLengthFrames = Mathf.Clamp(Mathf.RoundToInt(sampleRate * 0.055f), 256, RingFrames / 4);
            dspReady = true;
        }

        private void HandleAudioConfigurationChanged(bool deviceWasChanged)
        {
            sampleRate = Mathf.Max(AudioSettings.outputSampleRate, 22050);
            stutterLengthFrames = Mathf.Clamp(Mathf.RoundToInt(sampleRate * 0.055f), 256, RingFrames / 4);
        }

        private void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
            sharedDeathMosh = 0f;
            sharedDread = 0f;
            sharedHeartbeat = 0f;
        }

        private void Update()
        {
            if (ownerNetworkObject != null && ownerNetworkObject.IsSpawned && !ownerNetworkObject.IsOwner)
            {
                enabled = false;
                return;
            }

            float mosh = GrungeHorrorCameraFeature.CurrentDeathDatamosh * datamoshIntensity;
            sharedDeathMosh = Mathf.Clamp01(mosh);
            sharedNoiseAllowed = GrungeHorrorCameraFeature.FilmGrainEnabled ? 1f : 0f;

            if (Time.unscaledTime >= nextDreadEvalTime)
            {
                nextDreadEvalTime = Time.unscaledTime + dreadScanInterval;
                Transform tr = transform;
                float rawDread = EnemyProximityRegistry.EvaluateDread(
                    tr.position,
                    tr.forward,
                    dreadStartDistance,
                    dreadMaxDistance,
                    chaseBoost: 0.35f);
                float speed = rawDread > smoothedDread ? 5.0f : 1.8f;
                smoothedDread = Mathf.MoveTowards(smoothedDread, rawDread, speed * dreadScanInterval);
            }

            sharedDread = smoothedDread;
            sharedHeartbeat = ComputeHeartbeatEnvelope(smoothedDread);
        }

        private static float ComputeHeartbeatEnvelope(float dread)
        {
            if (dread <= 0.18f) return 0f;
            float rate = Mathf.Lerp(1.25f, 2.4f, dread);
            float phase = (Time.realtimeSinceStartup * rate) % 1f;
            float beat1 = Mathf.Exp(-Mathf.Pow((phase - 0.14f) / 0.06f, 2f));
            float beat2 = Mathf.Exp(-Mathf.Pow((phase - 0.32f) / 0.075f, 2f)) * 0.65f;
            return Mathf.Clamp01((beat1 + beat2) * Mathf.InverseLerp(0.18f, 0.85f, dread));
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!dspReady || data == null || channels <= 0) return;

            float mosh = sharedDeathMosh;
            float dread = sharedDread;
            float heartbeat = sharedHeartbeat;
            float noiseAllowed = sharedNoiseAllowed;

            bool moshActive = mosh > 0.002f;
            bool dreadActive = dread > 0.03f;

            // Fast bypass when calm & soft-clip disabled
            if (!moshActive && !dreadActive && !enableCamcorderSoftClip)
            {
                wasMoshing = false;
                return;
            }

            int frameCount = data.Length / channels;
            float sr = sampleRate;
            float twoPiOverSr = 6.2831853f / sr;

            // Precompute per-block filter coefficient (single-pole lowpass)
            float cutoffHz = 20000f;
            if (moshActive)
            {
                cutoffHz = Mathf.Lerp(14000f, deathLowPassHz, mosh * mosh);
            }
            else if (dreadActive)
            {
                cutoffHz = Mathf.Lerp(19000f, dreadTunnelLowPassHz, dread * dread);
            }
            float lpAlpha = 1f - Mathf.Exp(-twoPiOverSr * cutoffHz);
            bool applyLowPass = cutoffHz < 18500f;

            // Precompute datamosh decimation & bitcrush settings
            int holdStride = moshActive ? (1 + Mathf.FloorToInt(mosh * mosh * 13f)) : 1;
            float quantLevels = moshActive ? Mathf.Lerp(1024f, 14f, mosh * mosh) : 0f;
            float tapeSpeed = moshActive ? Mathf.Lerp(1.0f, 0.30f, mosh * mosh) : 1f;
            float wetMix = moshActive ? Mathf.Clamp01(mosh * 1.15f) : 0f;

            int minStutterFrames = Mathf.Clamp(Mathf.RoundToInt(sr * (minStutterMs * 0.001f)), 256, RingFrames / 4);
            int maxStutterFrames = Mathf.Clamp(Mathf.RoundToInt(sr * (maxStutterMs * 0.001f)), minStutterFrames + 64, RingFrames / 2);

            if (moshActive && !wasMoshing)
            {
                wasMoshing = true;
                stutterLengthFrames = NextIntRange(minStutterFrames, maxStutterFrames);
                stutterAnchor = (writeIndex - stutterLengthFrames) & RingMask;
                readPhase = 0f;
                stutterRelatchCountdown = Mathf.RoundToInt(sr * 0.24f);
                holdCounter = 0;
            }
            else if (!moshActive)
            {
                wasMoshing = false;
            }

            float droneGain = dreadActive ? (dread * dread * dreadSubDroneGain * (1f - wetMix * 0.6f)) : 0f;
            float heartGain = (dreadActive && heartbeat > 0.005f) ? (heartbeat * dreadHeartbeatGain * (1f - wetMix * 0.7f)) : 0f;

            for (int f = 0; f < frameCount; f++)
            {
                int idx = f * channels;
                float inL = data[idx];
                float inR = channels > 1 ? data[idx + 1] : inL;

                // Always keep ring buffer primed with recent audio so death impact instantly catches live sound!
                ringL[writeIndex] = inL;
                ringR[writeIndex] = inR;
                writeIndex = (writeIndex + 1) & RingMask;

                float outL = inL;
                float outR = inR;

                // 1) Temporal Audio Datamoshing (Frozen Stutter Loop + Tape-Stop Melt + Sample-Rate Decimation + Bitcrush)
                if (moshActive)
                {
                    stutterRelatchCountdown--;
                    if (stutterRelatchCountdown <= 0)
                    {
                        // Re-grab a fresh corrupted slice occasionally so the falling world bleeds through the glitch!
                        stutterLengthFrames = NextIntRange(minStutterFrames, maxStutterFrames);
                        stutterAnchor = (writeIndex - stutterLengthFrames - NextIntRange(0, 512)) & RingMask;
                        readPhase = 0f;
                        stutterRelatchCountdown = NextIntRange(Mathf.RoundToInt(sr * 0.14f), Mathf.RoundToInt(sr * 0.38f));
                    }

                    readPhase += tapeSpeed;
                    if (readPhase >= stutterLengthFrames)
                        readPhase -= stutterLengthFrames;

                    int p0 = (stutterAnchor + (int)readPhase) & RingMask;
                    int p1 = (p0 + 1) & RingMask;
                    float frac = readPhase - (int)readPhase;

                    float moshL = ringL[p0] + (ringL[p1] - ringL[p0]) * frac;
                    float moshR = ringR[p0] + (ringR[p1] - ringR[p0]) * frac;

                    // Sample-rate decimation (zero-order hold)
                    holdCounter++;
                    if (holdCounter >= holdStride)
                    {
                        holdCounter = 0;
                        heldL = moshL;
                        heldR = moshR;
                    }
                    moshL = heldL;
                    moshR = heldR;

                    // Codec bitcrushing
                    if (quantLevels > 1f)
                    {
                        moshL = Mathf.Round(moshL * quantLevels) / quantLevels;
                        moshR = Mathf.Round(moshR * quantLevels) / quantLevels;
                    }

                    // Faint broken-tape crackle burst (respects Film Noise streamer setting)
                    if (noiseAllowed > 0.5f && deathStaticLevel > 0.0001f)
                    {
                        float crackle = (NextFloatSigned() * deathStaticLevel) * mosh;
                        moshL += crackle;
                        moshR += crackle * 0.85f;
                    }

                    outL = inL + (moshL - inL) * wetMix;
                    outR = inR + (moshR - inR) * wetMix;
                }

                // 2) Single-pole muffled LowPass (death tape smother + dread tunnel hearing)
                if (applyLowPass)
                {
                    lpStateL += (outL - lpStateL) * lpAlpha;
                    lpStateR += (outR - lpStateR) * lpAlpha;
                    outL = lpStateL;
                    outR = lpStateR;
                }
                else
                {
                    lpStateL = outL;
                    lpStateR = outR;
                }

                // 3) Enemy Proximity Dread Sub-Bass Drone & Synced Heartbeat Thump
                if (droneGain > 0.0005f)
                {
                    dronePhaseA += 47.0f * twoPiOverSr;
                    dronePhaseB += 50.3f * twoPiOverSr;
                    if (dronePhaseA > 6.2831853f) dronePhaseA -= 6.2831853f;
                    if (dronePhaseB > 6.2831853f) dronePhaseB -= 6.2831853f;
                    float drone = (Mathf.Sin(dronePhaseA) * 0.65f + Mathf.Sin(dronePhaseB) * 0.35f) * droneGain;
                    outL += drone;
                    outR += drone;
                }

                if (heartGain > 0.0005f)
                {
                    heartOscPhase += (38f + heartbeat * 26f) * twoPiOverSr;
                    if (heartOscPhase > 6.2831853f) heartOscPhase -= 6.2831853f;
                    float thump = Mathf.Sin(heartOscPhase) * heartGain;
                    outL += thump;
                    outR += thump;
                }

                // 4) Subtle 1990s Camcorder Mic Warm Soft-Clip Saturation on sudden loud peaks
                if (enableCamcorderSoftClip)
                {
                    outL = SoftClipSample(outL, softClipThreshold, softClipDrive);
                    outR = SoftClipSample(outR, softClipThreshold, softClipDrive);
                }

                data[idx] = outL;
                if (channels > 1)
                {
                    data[idx + 1] = outR;
                }
            }
        }

        private static float SoftClipSample(float x, float threshold, float drive)
        {
            float absX = x >= 0f ? x : -x;
            if (absX <= threshold) return x;

            float excess = (absX - threshold) * drive;
            float compressed = threshold + (1f - threshold) * (excess / (1f + excess));
            return x >= 0f ? compressed : -compressed;
        }

        private uint NextRng()
        {
            uint x = rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            rngState = x;
            return x;
        }

        private int NextIntRange(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextRng() % (uint)(maxExclusive - minInclusive));
        }

        private float NextFloatSigned()
        {
            return (NextRng() & 0xFFFFu) * (2f / 65535f) - 1f;
        }
    }
}
