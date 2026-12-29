using Player;
using Unity.Netcode;
using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Retro TV studio camera that scans its sector, tracks nearby entities in line of sight,
    /// blinks its red REC indicator based on threat state, and during ON AIR emits an audible
    /// alert beep that lures nearby enemies whenever a living player steps into its view.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class StudioCameraTracker : NetworkBehaviour
    {
        private enum TrackingState : byte
        {
            Idle = 0,
            TrackingPlayer = 1,
            TrackingEnemy = 2,
            OnAirPlayerAlert = 3
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("Rig References")]
        [Tooltip("Pivot transform rotated around local Y to aim the camera head.")]
        [SerializeField] private Transform yawPivot;
        [Tooltip("Origin point for line-of-sight checks (placed at the front lens).")]
        [SerializeField] private Transform lensOrigin;
        [Tooltip("MeshRenderer of the red REC Indicator bulb.")]
        [SerializeField] private Renderer indicatorRenderer;
        [SerializeField, Min(0)] private int indicatorMaterialIndex;
        [Tooltip("Optional realtime crimson Point Light mounted at the Tally Light bulb.")]
        [SerializeField] private Light tallyGlowLight;
        [Tooltip("Optional additive glow halo mesh around the Tally Light bulb.")]
        [SerializeField] private Renderer tallyHaloRenderer;

        [Header("Detection & Motion")]
        [SerializeField, Min(2f)] private float detectionRange = 18f;
        [SerializeField, Range(15f, 180f)] private float fieldOfViewHalfAngle = 72f;
        [SerializeField, Range(10f, 120f)] private float idleSweepHalfAngle = 42f;
        [SerializeField, Min(0.05f)] private float idleSweepSpeed = 0.42f;
        [SerializeField, Min(10f)] private float trackTurnSpeedDeg = 135f;
        [SerializeField, Min(0.02f)] private float idleYawSmoothTime = 0.24f;
        [SerializeField, Min(0.02f)] private float trackYawSmoothTime = 0.15f;
        [SerializeField, Min(0.05f)] private float serverScanInterval = 0.16f;
        [SerializeField] private LayerMask entityLayer = 1 << 7;
        [SerializeField] private LayerMask occlusionLayer = 1;

        [Header("Indicator Blink Presentation")]
        [SerializeField] private Color indicatorOffBase = new(0.18f, 0.02f, 0.02f, 1f);
        [SerializeField] private Color indicatorOffEmission = new(0.04f, 0.005f, 0.005f, 1f);
        [SerializeField] private Color indicatorOnBase = new(0.95f, 0.06f, 0.05f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color indicatorOnEmission = new(4.8f, 0.22f, 0.14f, 1f);
        [SerializeField, ColorUsage(true, true)] private Color tallyHaloOnColor = new(2.4f, 0.14f, 0.09f, 0.85f);
        [SerializeField, Min(0.1f)] private float idleBlinkPeriod = 1.6f;
        [SerializeField, Min(0.05f)] private float onAirIdleBlinkPeriod = 0.55f;
        [SerializeField, Min(0.05f)] private float enemyBlinkPeriod = 0.24f;
        [SerializeField, Min(0.05f)] private float onAirAlertBlinkPeriod = 0.13f;
        [SerializeField, Range(1f, 3f)] private float alertLightIntensityMultiplier = 1.75f;

        [Header("ON AIR Player Alert & Lure")]
        [SerializeField, Min(0.25f)] private float onAirBeepInterval = 1.35f;
        [SerializeField, Min(5f)] private float onAirLureRadius = 42f;
        [SerializeField] private AudioSource alertAudioSource;
        [Tooltip("Beep clip played when spotting a player during ON AIR (temporary placeholder can be replaced).")]
        [SerializeField] private AudioClip onAirAlertClip;
        [Tooltip("Optional subtle servo motor clip when turning (leave empty until authored).")]
        [SerializeField] private AudioClip motorWhirClip;
        [Tooltip("Dedicated 3D SteamAudio AudioSource for servo motor rotation whirring.")]
        [SerializeField] private AudioSource motorAudioSource;
        [SerializeField, Range(0.3f, 1.2f)] private float motorMinPitch = 0.68f;
        [SerializeField, Range(1.0f, 2.2f)] private float motorMaxPitch = 1.48f;
        [SerializeField, Range(0f, 0.25f)] private float motorPitchVariance = 0.08f;
        [SerializeField, Range(0f, 1f)] private float motorMaxVolume = 0.42f;
        [SerializeField, Min(0.5f)] private float motorFadeSpeed = 2.8f;
        [SerializeField, Min(0.1f)] private float motorActiveSpeedDegPerSec = 1.2f;

        private readonly NetworkVariable<byte> stateNet = new(
            (byte)TrackingState.Idle,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> targetYawOffsetNet = new(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private MaterialPropertyBlock indicatorProps;
        private Collider[] scanBuffer = new Collider[24];
        private float baseLocalYaw;
        private float currentYawOffset;
        private float currentYawVelocity;
        private float nextScanTime;
        private float nextAlertBeepTime;
        private float sweepPhaseOffset;
        private float baseTallyLightIntensity;
        private float motorInstancePitchOffset;
        private float smoothedMotorSpeedNorm;
        private float smoothedMotorVolume;
        private bool indicatorCurrentlyLit;
        private bool indicatorCurrentlyBoosted;
        private bool hasAppliedIndicator;

        private void Awake()
        {
            if (yawPivot == null) yawPivot = transform;
            if (lensOrigin == null) lensOrigin = yawPivot;
            baseLocalYaw = yawPivot.localEulerAngles.y;
            if (tallyGlowLight != null)
            {
                baseTallyLightIntensity = tallyGlowLight.intensity > 0.01f ? tallyGlowLight.intensity : 6.5f;
            }
            indicatorProps = new MaterialPropertyBlock();
            sweepPhaseOffset = Mathf.Abs(transform.position.x * 0.37f + transform.position.z * 0.53f);
            motorInstancePitchOffset = Random.Range(-motorPitchVariance, motorPitchVariance);
            SetIndicatorLit(false, boosted: false, force: true);
        }

        public override void OnNetworkSpawn()
        {
            TrackingState state = (TrackingState)stateNet.Value;
            currentYawOffset = state == TrackingState.Idle ? EvaluateIdleSweepYaw() : targetYawOffsetNet.Value;
            currentYawVelocity = 0f;
            ApplyYaw(currentYawOffset);
            nextScanTime = 0f;
            nextAlertBeepTime = 0f;
        }

        public override void OnNetworkDespawn()
        {
            currentYawVelocity = 0f;
            SetIndicatorLit(false, boosted: false, force: true);
            StopMotorAudio();
        }

        private void OnDisable()
        {
            currentYawVelocity = 0f;
            StopMotorAudio();
        }

        private void Update()
        {
            if (IsSpawned && IsServer && Time.time >= nextScanTime)
            {
                nextScanTime = Time.time + serverScanInterval;
                EvaluateTargetsServer();
            }

            // Continuous frame-rate-smooth sweep in Idle (synced via ServerTime so it never stair-steps on serverScanInterval)
            TrackingState state = IsSpawned ? (TrackingState)stateNet.Value : TrackingState.Idle;
            float desiredYaw = (state == TrackingState.Idle)
                ? EvaluateIdleSweepYaw()
                : targetYawOffsetNet.Value;

            float maxTurnSpeed = (state == TrackingState.Idle) ? trackTurnSpeedDeg * 0.45f : trackTurnSpeedDeg;
            float smoothTime = (state == TrackingState.Idle) ? idleYawSmoothTime : trackYawSmoothTime;
            currentYawOffset = Mathf.SmoothDampAngle(
                currentYawOffset,
                desiredYaw,
                ref currentYawVelocity,
                smoothTime,
                maxTurnSpeed,
                Time.deltaTime);
            ApplyYaw(currentYawOffset);

            UpdateMotorAudio(Mathf.Abs(currentYawVelocity));

            UpdateIndicatorBlink(state);
        }

        private float EvaluateIdleSweepYaw()
        {
            float sweepTime = (IsSpawned && NetworkManager != null)
                ? (float)NetworkManager.ServerTime.Time
                : Time.time;
            return Mathf.Sin(sweepTime * idleSweepSpeed + sweepPhaseOffset) * idleSweepHalfAngle;
        }

        private void EvaluateTargetsServer()
        {
            bool isOnAir = StudioBroadcastController.ActiveInstance != null && StudioBroadcastController.ActiveInstance.IsOnAir;
            Vector3 origin = lensOrigin.position;
            Vector3 baseForward = transform.forward;
            baseForward.y = 0f;
            if (baseForward.sqrMagnitude < 0.0001f) baseForward = Vector3.forward;
            baseForward.Normalize();

            int count = Physics.OverlapSphereNonAlloc(origin, detectionRange, scanBuffer, entityLayer);
            while (count == scanBuffer.Length)
            {
                System.Array.Resize(ref scanBuffer, scanBuffer.Length * 2);
                count = Physics.OverlapSphereNonAlloc(origin, detectionRange, scanBuffer, entityLayer);
            }

            Transform bestEnemy = null;
            float bestEnemyDistSq = float.PositiveInfinity;
            Transform bestPlayer = null;
            float bestPlayerDistSq = float.PositiveInfinity;

            for (int i = 0; i < count; i++)
            {
                Collider col = scanBuffer[i];
                scanBuffer[i] = null;
                if (col == null) continue;

                Entity entity = col.GetComponentInParent<Entity>();
                if (entity == null || !entity.IsSpawned || entity.isDead.Value || entity.IsBeingCaptured) continue;

                Vector3 targetPos = entity.transform.position + Vector3.up * 1.25f;
                Vector3 toTarget = targetPos - origin;
                float distSq = toTarget.sqrMagnitude;
                if (distSq > detectionRange * detectionRange || distSq < 0.04f) continue;

                Vector3 flatDir = new Vector3(toTarget.x, 0f, toTarget.z);
                if (flatDir.sqrMagnitude > 0.001f)
                {
                    float angle = Vector3.Angle(baseForward, flatDir);
                    if (angle > fieldOfViewHalfAngle) continue;
                }

                // Line-of-sight check against solid walls/plywood
                float dist = Mathf.Sqrt(distSq);
                if (Physics.Raycast(origin, toTarget / dist, dist - 0.35f, occlusionLayer, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }

                if (entity is Enemy.Enemy)
                {
                    if (distSq < bestEnemyDistSq)
                    {
                        bestEnemyDistSq = distSq;
                        bestEnemy = entity.transform;
                    }
                }
                else if (entity is Human)
                {
                    if (distSq < bestPlayerDistSq)
                    {
                        bestPlayerDistSq = distSq;
                        bestPlayer = entity.transform;
                    }
                }
            }

            TrackingState newState;
            Transform chosenTarget;

            // During ON AIR, spotting a living player is top priority: beep & lure nearby enemies!
            if (isOnAir && bestPlayer != null)
            {
                newState = TrackingState.OnAirPlayerAlert;
                chosenTarget = bestPlayer;
                if (Time.time >= nextAlertBeepTime)
                {
                    nextAlertBeepTime = Time.time + onAirBeepInterval;
                    PlayOnAirAlertBeepClientRpc();
                    StudioBroadcastController.ActiveInstance?.LureEnemiesNearPositionServer(transform.position, onAirLureRadius);
                }
            }
            else if (bestEnemy != null)
            {
                newState = TrackingState.TrackingEnemy;
                chosenTarget = bestEnemy;
            }
            else if (bestPlayer != null)
            {
                newState = TrackingState.TrackingPlayer;
                chosenTarget = bestPlayer;
            }
            else
            {
                newState = TrackingState.Idle;
                chosenTarget = null;
            }

            stateNet.Value = (byte)newState;

            if (chosenTarget != null)
            {
                Vector3 toT = chosenTarget.position - yawPivot.position;
                toT.y = 0f;
                if (toT.sqrMagnitude > 0.001f)
                {
                    float signedYaw = Vector3.SignedAngle(baseForward, toT.normalized, Vector3.up);
                    targetYawOffsetNet.Value = Mathf.Clamp(signedYaw, -fieldOfViewHalfAngle, fieldOfViewHalfAngle);
                }
            }
        }

        private void ApplyYaw(float yawOffset)
        {
            Vector3 e = yawPivot.localEulerAngles;
            e.y = baseLocalYaw + yawOffset;
            yawPivot.localEulerAngles = e;
        }

        private void UpdateMotorAudio(float angularSpeedDeg)
        {
            if (motorAudioSource == null || motorWhirClip == null) return;

            float dt = Time.deltaTime;
            float speedNorm = Mathf.Clamp01(angularSpeedDeg / Mathf.Max(trackTurnSpeedDeg, 1f));
            float speedLerp = 1f - Mathf.Exp(-6.0f * dt);
            smoothedMotorSpeedNorm = Mathf.Lerp(smoothedMotorSpeedNorm, speedNorm, speedLerp);

            // Smooth ramp from silence at turnaround stops -> subtle idle hum -> urgent tracking whir
            float activity = Mathf.InverseLerp(motorActiveSpeedDegPerSec * 0.5f, motorActiveSpeedDegPerSec * 4.5f, angularSpeedDeg);
            float targetVolume = motorMaxVolume * activity * Mathf.Lerp(0.35f, 1.0f, Mathf.Sqrt(smoothedMotorSpeedNorm));
            float fadeRate = targetVolume > smoothedMotorVolume ? motorFadeSpeed : motorFadeSpeed * 0.55f;
            smoothedMotorVolume = Mathf.MoveTowards(smoothedMotorVolume, targetVolume, fadeRate * dt);

            if (smoothedMotorVolume > 0.001f)
            {
                if (motorAudioSource.clip != motorWhirClip)
                {
                    motorAudioSource.clip = motorWhirClip;
                    motorAudioSource.loop = true;
                }

                if (!motorAudioSource.isPlaying)
                {
                    motorAudioSource.time = Mathf.Repeat(sweepPhaseOffset, Mathf.Max(motorWhirClip.length - 0.1f, 0.1f));
                    motorAudioSource.Play();
                }

                // Pitch scales smoothly from low eerie sweep to urgent high-pitched servo lock-on, with per-camera variation
                float basePitch = Mathf.Lerp(motorMinPitch, motorMaxPitch, smoothedMotorSpeedNorm);
                motorAudioSource.pitch = Mathf.Clamp(basePitch + motorInstancePitchOffset, 0.45f, 1.85f);
                motorAudioSource.volume = smoothedMotorVolume;
            }
            else if (motorAudioSource.isPlaying)
            {
                motorAudioSource.volume = 0f;
                motorAudioSource.Stop();
            }
        }

        private void StopMotorAudio()
        {
            smoothedMotorSpeedNorm = 0f;
            smoothedMotorVolume = 0f;
            if (motorAudioSource != null && motorAudioSource.isPlaying)
            {
                motorAudioSource.volume = 0f;
                motorAudioSource.Stop();
            }
        }

        private void UpdateIndicatorBlink(TrackingState state)
        {
            bool isOnAir = StudioBroadcastController.ActiveInstance != null && StudioBroadcastController.ActiveInstance.IsOnAir;
            bool lit;
            bool boosted = state == TrackingState.OnAirPlayerAlert || (isOnAir && state == TrackingState.TrackingPlayer);
            switch (state)
            {
                case TrackingState.OnAirPlayerAlert:
                    lit = Mathf.Repeat(Time.time, onAirAlertBlinkPeriod) < onAirAlertBlinkPeriod * 0.60f;
                    break;
                case TrackingState.TrackingEnemy:
                    lit = Mathf.Repeat(Time.time, enemyBlinkPeriod) < enemyBlinkPeriod * 0.5f;
                    break;
                case TrackingState.TrackingPlayer:
                    lit = true; // Steady sinister crimson Tally Light while filming a player
                    break;
                default:
                    float period = isOnAir ? onAirIdleBlinkPeriod : idleBlinkPeriod;
                    float duty = isOnAir ? 0.55f : 0.28f;
                    lit = Mathf.Repeat(Time.time + sweepPhaseOffset, period) < period * duty;
                    break;
            }

            SetIndicatorLit(lit, boosted, force: false);
        }

        private void SetIndicatorLit(bool lit, bool boosted, bool force)
        {
            if (!force && hasAppliedIndicator && lit == indicatorCurrentlyLit && boosted == indicatorCurrentlyBoosted) return;
            hasAppliedIndicator = true;
            indicatorCurrentlyLit = lit;
            indicatorCurrentlyBoosted = boosted;

            float boostMul = boosted ? alertLightIntensityMultiplier : 1f;

            if (indicatorRenderer != null)
            {
                indicatorRenderer.GetPropertyBlock(indicatorProps, indicatorMaterialIndex);
                indicatorProps.SetColor(BaseColorId, lit ? indicatorOnBase : indicatorOffBase);
                indicatorProps.SetColor(EmissionColorId, lit ? indicatorOnEmission * boostMul : indicatorOffEmission);
                indicatorRenderer.SetPropertyBlock(indicatorProps, indicatorMaterialIndex);
            }

            if (tallyGlowLight != null)
            {
                tallyGlowLight.enabled = lit;
                if (lit)
                {
                    tallyGlowLight.intensity = baseTallyLightIntensity * boostMul;
                }
            }

            if (tallyHaloRenderer != null)
            {
                tallyHaloRenderer.enabled = lit;
                if (lit)
                {
                    tallyHaloRenderer.GetPropertyBlock(indicatorProps);
                    indicatorProps.SetColor(BaseColorId, tallyHaloOnColor * boostMul);
                    tallyHaloRenderer.SetPropertyBlock(indicatorProps);
                }
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayOnAirAlertBeepClientRpc()
        {
            if (alertAudioSource != null && onAirAlertClip != null)
            {
                alertAudioSource.PlayOneShot(onAirAlertClip);
            }
        }
    }
}
