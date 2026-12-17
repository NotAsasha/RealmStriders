using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Player.Equipment.Dosimeter
{
    public class Dosimeter : Item
    {
        [SerializeField] private TMP_Text danger;
        [SerializeField] private Transform spinObj;
        [SerializeField, Min(0f)] private float spinSpeed = 360f;
        [SerializeField, Min(0f)] private float spinAcceleration = 720f;
        [SerializeField, Min(0f)] private float spinDeceleration = 900f;

        [Header("Analog Radiation Dial")]
        [SerializeField] private RectTransform needlePivot;
        [SerializeField] private Image needleBody;
        [SerializeField] private Image[] scaleSegments;
        [SerializeField] private float safeAngleZ = 64f;
        [SerializeField] private float dangerAngleZ = -64f;
        [SerializeField, Min(0.01f)] private float needleSmoothTime = 0.14f;

        [Header("Geiger Audio")]
        [Tooltip("Optional custom short Geiger click clips. If empty, procedural Geiger-Muller clicks are generated.")]
        [SerializeField] private AudioClip[] customGeigerClicks;
        [SerializeField, Range(0.05f, 1f)] private float geigerVolume = 0.42f;

        private const int CriticalThresholdSeconds = 60;
        private const int WarningThresholdSeconds = 120;

        private static readonly Color SafeGreenColor = new(0.18f, 0.90f, 0.42f, 1f);
        private static readonly Color MidYellowColor = new(0.95f, 0.85f, 0.20f, 1f);
        private static readonly Color WarnOrangeColor = new(1.0f, 0.46f, 0.12f, 1f);
        private static readonly Color HazardRedColor = new(1.0f, 0.16f, 0.14f, 1f);
        private static readonly Color TextOffColor = new(0.45f, 0.45f, 0.48f, 0.22f);
        private static readonly Color TextLobbyColor = new(0.75f, 0.80f, 0.72f, 0.55f);
        private static readonly Color TextNominalColor = new(0.88f, 0.90f, 0.84f, 0.82f);

        private static AudioClip[] proceduralGeigerClips;

        private int displayedSeconds = int.MinValue;
        private bool displayedMissionActive;
        private bool displayedPowered;
        private int maxObservedMissionSeconds = 720;
        private float currentSpinSpeed;

        private float currentNeedleAngle;
        private float needleVelocity;
        private float needleKick;
        private float nextGeigerClickTime;

        NetworkVariable<bool> isOn = new(false, 0, 0);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetProceduralClips()
        {
            proceduralGeigerClips = null;
        }

        private void Start()
        {
            currentNeedleAngle = safeAngleZ + 4f;
            ApplyNeedleRotation(currentNeedleAngle);
            isOn.OnValueChanged += OnPowerChanged;
            RefreshDisplay(forceText: true);
        }

        public override void OnNetworkDespawn()
        {
            isOn.OnValueChanged -= OnPowerChanged;
            base.OnNetworkDespawn();
        }

        private void OnPowerChanged(bool previous, bool current)
        {
            if (current)
            {
                nextGeigerClickTime = Time.time + Random.Range(0.06f, 0.22f);
            }
            RefreshDisplay(forceText: true);
        }

        #region Item Specific Functionality

        protected override void ExecuteItemAction(GameObject player)
        {
            SwitchStateServerRpc();
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            isOn.Value = !isOn.Value;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SwitchStateServerRpc(RpcParams rpcParams = default)
        {
            if (!IsHeldByClient(rpcParams.Receive.SenderClientId)) return;
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (isOn.Value)
            {
                isOn.Value = false;
            }
        }
        #endregion

        private void Update()
        {
            UpdateSpinAnimation();
            RefreshDisplay(forceText: false);
        }

        private void RefreshDisplay(bool forceText)
        {
            bool powered = isOn.Value;
            GameManager gm = GameManager.Instance;
            bool missionActive = gm != null && gm.IsSpawned && gm.hasStartedMission.Value;
            int remaining = missionActive ? Mathf.Max(0, gm.MissionSecondsRemaining) : 0;

            if (missionActive)
            {
                int baseline = Mathf.Max(60, gm.defaultMissionTime);
                if (!displayedMissionActive)
                {
                    maxObservedMissionSeconds = Mathf.Max(baseline, remaining);
                }
                else if (remaining > maxObservedMissionSeconds)
                {
                    maxObservedMissionSeconds = remaining;
                }
            }
            else
            {
                maxObservedMissionSeconds = gm != null ? Mathf.Max(60, gm.defaultMissionTime) : 720;
            }

            // Radiation / instability level: 0 = safe (green, full time), 1 = critical (red, 0s left).
            float radiationLevel = 0f;
            if (powered && missionActive && maxObservedMissionSeconds > 0)
            {
                float fracRemaining = Mathf.Clamp01((float)remaining / maxObservedMissionSeconds);
                radiationLevel = 1f - fracRemaining;
                // Ensure the last 60s clearly push deep into the red hazard zone regardless of mission length.
                if (remaining <= CriticalThresholdSeconds)
                {
                    float critBoost = Mathf.Lerp(0.84f, 1.0f, 1f - Mathf.Clamp01((float)remaining / CriticalThresholdSeconds));
                    radiationLevel = Mathf.Max(radiationLevel, critBoost);
                }
            }

            UpdateGeigerAudio(powered, missionActive, radiationLevel);
            UpdateAnalogDial(powered, missionActive, radiationLevel);
            UpdateDigitalSubtext(powered, missionActive, remaining, radiationLevel, forceText);

            displayedPowered = powered;
            displayedMissionActive = missionActive;
            displayedSeconds = remaining;
        }

        private void UpdateAnalogDial(bool powered, bool missionActive, float radiationLevel)
        {
            float dt = Time.deltaTime;
            if (needleKick > 0f)
            {
                needleKick = Mathf.Max(0f, needleKick - dt * 26f);
            }

            // Target needle angle: resting far-left when off, subtle idle deflection in lobby, green -> red in mission.
            float targetAngle;
            if (!powered)
            {
                targetAngle = safeAngleZ + 5f;
            }
            else if (!missionActive)
            {
                targetAngle = safeAngleZ - 3.5f + Mathf.Sin(Time.time * 2.4f) * 1.4f - needleKick * 0.6f;
            }
            else
            {
                float jitterAmp = Mathf.Lerp(0.9f, 5.2f, radiationLevel * radiationLevel);
                float tremor = (Mathf.PerlinNoise(Time.time * (6f + radiationLevel * 18f), 1.37f) - 0.5f) * 2f * jitterAmp;
                targetAngle = Mathf.Lerp(safeAngleZ, dangerAngleZ, radiationLevel) + tremor - needleKick;
                targetAngle = Mathf.Clamp(targetAngle, dangerAngleZ - 3f, safeAngleZ + 2f);
            }

            currentNeedleAngle = dt > 0f
                ? Mathf.SmoothDamp(currentNeedleAngle, targetAngle, ref needleVelocity, needleSmoothTime)
                : targetAngle;

            ApplyNeedleRotation(currentNeedleAngle);

            if (needleBody != null)
            {
                float redBlend = Mathf.InverseLerp(0.65f, 1f, radiationLevel);
                needleBody.color = powered
                    ? Color.Lerp(new Color(0.96f, 0.94f, 0.88f, 0.98f), new Color(1.0f, 0.28f, 0.18f, 1f), redBlend)
                    : new Color(0.50f, 0.50f, 0.52f, 0.55f);
            }

            if (scaleSegments != null && scaleSegments.Length > 0)
            {
                float critPulse = 0.72f + 0.28f * Mathf.Sin(Time.time * 12f);
                for (int i = 0; i < scaleSegments.Length; i++)
                {
                    if (scaleSegments[i] == null) continue;
                    float segT = scaleSegments.Length > 1 ? (float)i / (scaleSegments.Length - 1) : 0f;
                    Color baseCol = EvaluateScaleColor(segT);

                    if (!powered)
                    {
                        // Unpowered painted gauge markings: dim matte ink directly on the dial.
                        scaleSegments[i].color = new Color(baseCol.r * 0.34f, baseCol.g * 0.34f, baseCol.b * 0.34f, 0.52f);
                    }
                    else if (!missionActive)
                    {
                        scaleSegments[i].color = new Color(baseCol.r * 0.65f, baseCol.g * 0.65f, baseCol.b * 0.65f, 0.72f);
                    }
                    else
                    {
                        bool reached = segT <= radiationLevel + 0.04f;
                        float brightness = reached ? 1.0f : 0.42f;
                        if (reached && segT >= 0.78f && radiationLevel >= 0.80f)
                        {
                            brightness *= critPulse;
                        }
                        scaleSegments[i].color = new Color(baseCol.r * brightness, baseCol.g * brightness, baseCol.b * brightness, reached ? 0.98f : 0.55f);
                    }
                }
            }
        }

        private void UpdateDigitalSubtext(bool powered, bool missionActive, int remaining, float radiationLevel, bool forceText)
        {
            if (danger == null) return;

            bool stateChanged = forceText
                || powered != displayedPowered
                || missionActive != displayedMissionActive
                || remaining != displayedSeconds;

            if (stateChanged)
            {
                if (!powered || !missionActive)
                {
                    danger.SetText("--:--");
                }
                else
                {
                    int mins = remaining / 60;
                    int secs = remaining % 60;
                    danger.SetText("{0:00}:{1:00}", (float)mins, (float)secs);
                }
            }

            if (!powered)
            {
                danger.color = TextOffColor;
            }
            else if (!missionActive)
            {
                danger.color = TextLobbyColor;
            }
            else if (remaining <= CriticalThresholdSeconds)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 11f);
                danger.color = Color.Lerp(HazardRedColor, new Color(1.0f, 0.64f, 0.58f, 1f), pulse * 0.5f);
            }
            else if (remaining <= WarningThresholdSeconds)
            {
                danger.color = WarnOrangeColor;
            }
            else
            {
                danger.color = Color.Lerp(TextNominalColor, MidYellowColor, Mathf.Clamp01(radiationLevel * 0.55f));
            }
        }

        private void UpdateGeigerAudio(bool powered, bool missionActive, float radiationLevel)
        {
            if (!powered || Time.time < nextGeigerClickTime) return;

            // Poisson-distributed stochastic Geiger-Muller click intervals.
            float clicksPerSecond;
            float volScale;
            if (!missionActive)
            {
                // Eerie low background radiation ticks when turned on in the lobby.
                clicksPerSecond = 0.65f;
                volScale = 0.42f;
            }
            else
            {
                // Non-linear escalation: calm sparse ticks in green -> tense chatter in yellow -> frantic crackle in red.
                float curve = radiationLevel * radiationLevel;
                clicksPerSecond = Mathf.Lerp(1.3f, 26f, curve);
                volScale = Mathf.Lerp(0.55f, 1.0f, radiationLevel);
            }

            float u = Mathf.Clamp(Random.value, 0.03f, 0.999f);
            float wait = -Mathf.Log(u) / Mathf.Max(0.2f, clicksPerSecond);
            nextGeigerClickTime = Time.time + Mathf.Clamp(wait, 0.022f, 2.8f);

            // Physical needle recoil impulse synced with every Geiger click.
            needleKick = Mathf.Min(7.5f, needleKick + Mathf.Lerp(1.6f, 4.2f, radiationLevel));

            if (audioSource == null || !audioSource.isActiveAndEnabled || audioSource.mute) return;

            AudioClip[] clips = (customGeigerClicks != null && customGeigerClicks.Length > 0)
                ? customGeigerClicks
                : GetOrCreateProceduralGeigerClips();
            if (clips == null || clips.Length == 0) return;

            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip == null) return;

            audioSource.pitch = Random.Range(0.90f, 1.15f);
            audioSource.PlayOneShot(clip, geigerVolume * volScale * Random.Range(0.75f, 1.08f));
        }

        private void ApplyNeedleRotation(float angleZ)
        {
            if (needlePivot != null)
            {
                needlePivot.localRotation = Quaternion.Euler(0f, 0f, angleZ);
            }
        }

        public static Color EvaluateScaleColor(float t)
        {
            t = Mathf.Clamp01(t);
            if (t < 0.48f) return Color.Lerp(SafeGreenColor, MidYellowColor, t / 0.48f);
            if (t < 0.78f) return Color.Lerp(MidYellowColor, WarnOrangeColor, (t - 0.48f) / 0.30f);
            return Color.Lerp(WarnOrangeColor, HazardRedColor, (t - 0.78f) / 0.22f);
        }

        private static AudioClip[] GetOrCreateProceduralGeigerClips()
        {
            if (proceduralGeigerClips != null && proceduralGeigerClips.Length > 0 && proceduralGeigerClips[0] != null)
            {
                return proceduralGeigerClips;
            }

            const int sampleRate = 44100;
            const int sampleCount = 620; // ~14 ms crisp Geiger-Muller discharge transient
            float[] baseFreqs = { 2850f, 3420f, 4080f, 4680f };
            proceduralGeigerClips = new AudioClip[baseFreqs.Length];

            for (int v = 0; v < baseFreqs.Length; v++)
            {
                var samples = new float[sampleCount];
                uint seed = (uint)(0x9E3779B9u + v * 7919u);
                float prevNoise = 0f;
                float f1 = baseFreqs[v];
                float f2 = f1 * 1.47f;
                float peak = 0.0001f;

                for (int i = 0; i < sampleCount; i++)
                {
                    float t = (float)i / sampleRate;
                    // Deterministic xorshift for crisp dry micro-crackle
                    seed ^= seed << 13;
                    seed ^= seed >> 17;
                    seed ^= seed << 5;
                    float rawNoise = ((seed & 0xFFFFu) / 32767.5f) - 1f;
                    float hpNoise = rawNoise - 0.72f * prevNoise;
                    prevNoise = rawNoise;

                    // Sharp tube-discharge impulse + dry tinny speaker piezo ring + short micro-static
                    float spike = Mathf.Exp(-t / 0.00024f) * (i < 6 ? 1f : -0.35f);
                    float ring = (Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.55f +
                                  Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.35f) * Mathf.Exp(-t / 0.00135f);
                    float crackle = hpNoise * Mathf.Exp(-t / 0.0016f) * 0.42f;

                    float envFade = i > sampleCount - 64 ? (float)(sampleCount - i) / 64f : 1f;
                    float val = (spike * 0.85f + ring * 0.65f + crackle) * envFade;
                    samples[i] = val;
                    float absVal = Mathf.Abs(val);
                    if (absVal > peak) peak = absVal;
                }

                float norm = 0.88f / peak;
                for (int i = 0; i < sampleCount; i++) samples[i] *= norm;

                var clip = AudioClip.Create($"GeigerClick_{v}", sampleCount, 1, sampleRate, false);
                clip.hideFlags = HideFlags.DontSave;
                clip.SetData(samples, 0);
                proceduralGeigerClips[v] = clip;
            }

            return proceduralGeigerClips;
        }

        private void UpdateSpinAnimation()
        {
            if (spinObj == null) return;

            float targetSpeed = isOn.Value ? spinSpeed : 0f;
            float speedChange = (isOn.Value ? spinAcceleration : spinDeceleration) * Time.deltaTime;
            currentSpinSpeed = Mathf.MoveTowards(currentSpinSpeed, targetSpeed, speedChange);

            if (currentSpinSpeed > 0f)
            {
                spinObj.Rotate(Vector3.right, currentSpinSpeed * Time.deltaTime, Space.Self);
            }
        }
    }
}
