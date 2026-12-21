using Enemy;
using Player;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Player.Equipment.LeafBlower
{
    [RequireComponent(typeof(EntityDetector))]
    public class LeafBlower : Item, IChargeable
    {
        [SerializeField] private SoundProducer soundProducer;
        [SerializeField] private ParticleSystem particle;
        [SerializeField] private float baseCaptureTime = 2.0f;
        [SerializeField] private float starTimeMultiplier = 1.75f;
        [SerializeField] private float validationInterval = 0.5f;
        [SerializeField, Min(0f)] private float lostTargetGracePeriod = 1f;
        [SerializeField, Range(0f, 1f)] private float lostTargetProgressPenalty = 0.2f;
        [SerializeField] private float capturePitchIncrease = 0.35f;
        [SerializeField] private Slider captureSlider;
        [SerializeField] private AudioClip captureLoopSound;
        [SerializeField] private AudioClip captureStopSound;
        [SerializeField] private AudioClip captureSuccessSound;
        [Header("Connect Target Audio")]
        [Tooltip("Аудіокліп звуку захоплення/підключення променя до цілі")]
        [SerializeField] private AudioClip connectTargetSound;
        [SerializeField, Range(0f, 1f)] private float connectTargetVolume = 0.85f;
        [Header("Lost Target Audio")]
        [Tooltip("AudioSource для відтворення звуку втрати цілі (призначається в інспекторі)")]
        [SerializeField] private AudioSource lostTargetAudioSource;
        [Tooltip("Аудіокліп звуку втрати цілі (якщо не призначено, буде використано кліп з lostTargetAudioSource)")]
        [SerializeField] private AudioClip lostTargetSound;
        [SerializeField] private float captureLoopVolume = 1f;
        [SerializeField] private float captureLoopPitchIncrease = 0.25f;
        [SerializeField] private int maxCharge = 100;
        [SerializeField] private float chargeDrainPerSecond = 1f;
        [SerializeField] private TMP_Text chargeText;

        NetworkVariable<bool> isOn = new(false, 0, 0);
        readonly NetworkVariable<Vector3> aimOrigin = new(
            Vector3.zero,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        readonly NetworkVariable<Vector3> aimForward = new(
            Vector3.forward,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public NetworkVariable<float> CaptureProgressNormalized = new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> Charge = new(
            100,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public readonly NetworkVariable<ulong> LockedTargetNetId = new(
            ulong.MaxValue,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public readonly NetworkVariable<bool> TargetLostSight = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public readonly NetworkVariable<int> TargetBaseStars = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public readonly NetworkVariable<int> TargetEffectiveStars = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public float CaptureProgress => CaptureProgressNormalized.Value;

        EntityDetector detector;
        LeafBlowerBeamVisuals beamVisuals;
        Entity currentTarget;
        private float currentCaptureProgress;
        float validationTimer;
        float lostTargetTimer;
        float basePitch = 1f;
        float baseEmissionRate;
        bool targetIsValid;
        bool suppressStopSound;
        AudioClip defaultAudioClip;
        bool defaultAudioLoop;
        float chargeDrainAccumulator;
        CameraMovement aimCamera;
        float nextAimUpdateTime;
        private float lastFeedbackProgress = -1f;
        private bool lastFeedbackOn;
        private Image sliderFillImage;

        private static readonly Color MinimalCaptureStartColor = new Color(1.0f, 0.54f, 0.12f, 0.96f);
        private static readonly Color MinimalCaptureReadyColor = new Color(0.16f, 0.95f, 1.0f, 1.0f);
        private static readonly Color MinimalChargeNormalColor = new Color(0.84f, 0.96f, 1.0f, 0.92f);
        private static readonly Color MinimalChargeWarnColor = new Color(1.0f, 0.68f, 0.20f, 0.95f);
        private static readonly Color MinimalChargeCriticalColor = new Color(1.0f, 0.28f, 0.22f, 0.98f);

        public override void Awake()
        {
            base.Awake();
            beamVisuals = GetComponent<LeafBlowerBeamVisuals>();
            if (beamVisuals == null)
            {
                beamVisuals = gameObject.AddComponent<LeafBlowerBeamVisuals>();
            }
        }

        private void Start()
        {
            detector = GetComponent<EntityDetector>();
            if (soundProducer == null) soundProducer = GetComponent<SoundProducer>();
            if (audioSource != null)
            {
                basePitch = audioSource.pitch;
                defaultAudioClip = audioSource.clip;
                defaultAudioLoop = audioSource.loop;
            }
            if (particle != null) baseEmissionRate = particle.emission.rateOverTimeMultiplier;
            if (captureSlider != null)
            {
                captureSlider.minValue = 0f;
                captureSlider.maxValue = 1f;
                captureSlider.SetValueWithoutNotify(0f);
                if (captureSlider.fillRect != null)
                {
                    sliderFillImage = captureSlider.fillRect.GetComponent<Image>();
                    if (sliderFillImage != null)
                    {
                        sliderFillImage.color = new Color(MinimalCaptureStartColor.r, MinimalCaptureStartColor.g, MinimalCaptureStartColor.b, 0f);
                    }
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            isOn.OnValueChanged += SwitchState;
            Charge.OnValueChanged += UpdateChargeText;
            UpdateChargeText(0, Charge.Value);
            if (isOn.Value) SwitchState(false, true);
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && currentTarget != null)
            {
                currentTarget.UnregisterCapturerServer(NetworkObjectId);
                currentTarget = null;
            }
            isOn.OnValueChanged -= SwitchState;
            Charge.OnValueChanged -= UpdateChargeText;
            base.OnNetworkDespawn();
        }

        #region Item Specific Functionality

        override protected void ExecuteItemAction(GameObject player)
        {
            aimCamera = player.GetComponentInChildren<CameraMovement>(true);
            if (aimCamera == null)
            {
                Debug.LogWarning($"---LeafBlower: No owner camera found for {name}");
                return;
            }

            SwitchStateServerRpc(aimCamera.transform.position, aimCamera.transform.forward);
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            if (!isOn.Value && Charge.Value <= 0) return false;
            if (!isOn.Value && detector != null)
            {
                aimOrigin.Value = detector.EyePosition;
                aimForward.Value = transform.forward;
            }
            isOn.Value = !isOn.Value;
            return true;
        }

        [Rpc(SendTo.Server)]
        private void SwitchStateServerRpc(Vector3 origin, Vector3 forward, RpcParams rpcParams = default)
        {
            if (!TrySetAim(rpcParams.Receive.SenderClientId, origin, forward)) return;
            if (!isOn.Value && Charge.Value <= 0) return;

            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (isOn.Value)
            {
                isOn.Value = false;
            }
        }

        private void SwitchState(bool oldV, bool newV)
        {
            if (soundProducer != null)
            {
                if (newV) soundProducer.StartContinuousNoise();
                else soundProducer.StopContinuousNoise();
            }

            if (particle != null)
            {
                // Legacy ForceField particle cloud is replaced by LeafBlowerBeamVisuals Bezier energy tethers.
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            UpdateCaptureAudio(newV);

            if (!newV)
            {
                ResetCaptureProgress();
            }
        }

        private void Update()
        {
            UpdateOwnerAim();
            UpdateFeedback();

            if (!IsServer || !isOn.Value) return;

            if (isCurrentlyHeld && !IsEquipped)
            {
                TurnOffServer();
                return;
            }

            if (currentTarget != null)
            {
                if (currentTarget.IsBeingCaptured)
                {
                    Vector3 burstPos = currentTarget.GetVisualCenterWorld();
                    PlayCaptureSuccessSoundRpc(burstPos);
                    isOn.Value = false;
                    ResetCaptureProgress();
                    return;
                }

                if (!currentTarget.CanBeCaptured)
                {
                    ResetCaptureProgress();
                }
            }

            validationTimer += Time.deltaTime;
            DrainCharge();

            if (!isOn.Value) return;

            float effectiveValidationInterval = Mathf.Min(validationInterval, 0.12f);
            if (validationTimer >= effectiveValidationInterval)
            {
                validationTimer = 0f;
                ValidateTarget();
            }

            if (targetIsValid && currentTarget != null)
            {
                float requiredHoldTime = CalculateRequiredHoldTime(currentTarget);
                float ratePerSecond = requiredHoldTime > 0f ? 1f / requiredHoldTime : 10f;
                currentTarget.RegisterOrUpdateCapturerServer(NetworkObjectId, ratePerSecond, transform.position);

                currentCaptureProgress = currentTarget.CaptureProgress;
                SyncTargetMetadataServer(currentTarget, lostSight: false);
            }
            else if (currentTarget != null)
            {
                currentTarget.UnregisterCapturerServer(NetworkObjectId);
                currentCaptureProgress = currentTarget.CaptureProgress;
                if (currentCaptureProgress <= 0.001f)
                {
                    ResetCaptureProgress();
                }
                else
                {
                    SyncTargetMetadataServer(currentTarget, lostSight: true);
                }
            }

            if ((currentCaptureProgress <= 0f && CaptureProgressNormalized.Value != 0f) ||
                (currentCaptureProgress >= 1f && CaptureProgressNormalized.Value < 1f) ||
                Mathf.Abs(CaptureProgressNormalized.Value - currentCaptureProgress) >= 0.005f)
            {
                CaptureProgressNormalized.Value = currentCaptureProgress;
            }
        }

        private void DrainCharge()
        {
            if (chargeDrainPerSecond <= 0f) return;

            chargeDrainAccumulator += chargeDrainPerSecond * Time.deltaTime;
            int chargeToDrain = Mathf.FloorToInt(chargeDrainAccumulator);
            if (chargeToDrain <= 0) return;

            chargeDrainAccumulator -= chargeToDrain;
            ((IChargeable)this).ModifyCharge(-chargeToDrain);

            if (Charge.Value <= 0)
            {
                isOn.Value = false;
            }
        }

        private void UpdateOwnerAim()
        {
            if (!isOn.Value) return;

            if (aimCamera == null &&
                NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                aimCamera = NetworkManager.Singleton.LocalClient.PlayerObject
                    .GetComponentInChildren<CameraMovement>(true);
            }

            if (NetworkManager.Singleton == null ||
                !IsHeldByClient(NetworkManager.Singleton.LocalClientId) ||
                aimCamera == null ||
                Time.time < nextAimUpdateTime)
            {
                return;
            }

            nextAimUpdateTime = Time.time + 0.05f;
            UpdateAimServerRpc(aimCamera.transform.position, aimCamera.transform.forward);
        }

        [Rpc(SendTo.Server)]
        private void UpdateAimServerRpc(Vector3 origin, Vector3 forward, RpcParams rpcParams = default)
        {
            TrySetAim(rpcParams.Receive.SenderClientId, origin, forward);
        }

        private bool TrySetAim(ulong clientId, Vector3 origin, Vector3 forward)
        {
            if (detector == null || !TryGetUsableHolderServer(clientId, out var holder) ||
                !IsValidAim(holder, origin, forward, detector.WallLayer))
            {
                return false;
            }

            aimOrigin.Value = origin;
            aimForward.Value = forward;
            return true;
        }

        private void ValidateTarget()
        {
            if (detector == null) return;

            bool isHeld = TryGetHolderInventory(out var inventory);
            Vector3 origin = isHeld ? aimOrigin.Value : detector.EyePosition;
            Vector3 forward = isHeld ? aimForward.Value : transform.forward;
            Transform holderRoot = isHeld ? inventory.transform : null;
            GameObject entityObject = detector.EntityInSight(origin, forward, true, holderRoot);
            Entity detectedTarget = entityObject != null ? entityObject.GetComponent<Entity>() : null;

            if (detectedTarget == null || !detectedTarget.CanBeCaptured)
            {
                if (currentTarget == null || !currentTarget.CanBeCaptured)
                {
                    ResetCaptureProgress();
                }
                else
                {
                    if (targetIsValid)
                    {
                        targetIsValid = false;
                        PlayLostTargetSoundRpc();
                    }
                }

                return;
            }

            bool newlyLocked = detectedTarget != currentTarget || !targetIsValid;

            if (detectedTarget != currentTarget)
            {
                if (currentTarget != null)
                {
                    currentTarget.UnregisterCapturerServer(NetworkObjectId);
                    if (targetIsValid)
                    {
                        PlayLostTargetSoundRpc();
                    }
                }
                currentCaptureProgress = detectedTarget.CaptureProgress;
                lostTargetTimer = 0f;
            }

            currentTarget = detectedTarget;
            lostTargetTimer = 0f;
            targetIsValid = true;
            SyncTargetMetadataServer(currentTarget, lostSight: false);

            if (newlyLocked)
            {
                PlayConnectTargetSoundRpc();
            }
        }

        private void SyncTargetMetadataServer(Entity target, bool lostSight)
        {
            if (!IsServer || !IsSpawned) return;

            ulong netId = target != null && target.IsSpawned ? target.NetworkObjectId : ulong.MaxValue;
            int baseStars = target != null ? target.BaseDangerStars : 0;
            int effStars = target != null ? target.EffectiveDangerStars : 0;

            if (LockedTargetNetId.Value != netId) LockedTargetNetId.Value = netId;
            if (TargetLostSight.Value != lostSight) TargetLostSight.Value = lostSight;
            if (TargetBaseStars.Value != baseStars) TargetBaseStars.Value = baseStars;
            if (TargetEffectiveStars.Value != effStars) TargetEffectiveStars.Value = effStars;
        }

        public float CalculateRequiredHoldTime(Entity target)
        {
            int stars = Mathf.RoundToInt(target.dangerLevel);

            // Each weakness stack (Subwoofer, Beam, Landmine, Taser+Water) reduces effective stars by 1.
            stars = Mathf.Max(0, stars - target.GetWeakStacks());

            return baseCaptureTime * Mathf.Pow(starTimeMultiplier, Mathf.Max(0, stars - 1));
        }

        private void ResetCaptureProgress()
        {
            if (IsServer && currentTarget != null)
            {
                currentTarget.UnregisterCapturerServer(NetworkObjectId);
            }

            currentTarget = null;
            currentCaptureProgress = 0f;
            validationTimer = 0f;
            lostTargetTimer = 0f;
            targetIsValid = false;

            if (IsServer && IsSpawned)
            {
                CaptureProgressNormalized.Value = 0f;
                LockedTargetNetId.Value = ulong.MaxValue;
                TargetLostSight.Value = false;
                TargetBaseStars.Value = 0;
                TargetEffectiveStars.Value = 0;
            }
        }

        private void ApplyLostTargetPenalty()
        {
            if (lostTargetGracePeriod <= 0f || lostTargetProgressPenalty <= 0f) return;

            while (lostTargetTimer >= lostTargetGracePeriod)
            {
                lostTargetTimer -= lostTargetGracePeriod;
                currentCaptureProgress = Mathf.Max(0f, currentCaptureProgress - lostTargetProgressPenalty);
            }
        }

        private void UpdateFeedback()
        {
            float progress = CaptureProgressNormalized.Value;
            bool on = isOn.Value;

            UpdateBeamVisuals(on, progress);

            if (!on && Mathf.Approximately(lastFeedbackProgress, progress) && !lastFeedbackOn)
            {
                return;
            }

            lastFeedbackProgress = progress;
            lastFeedbackOn = on;

            if (audioSource != null)
            {
                audioSource.pitch = basePitch + capturePitchIncrease * progress;

                if (on && audioSource.isPlaying)
                {
                    audioSource.pitch = basePitch + captureLoopPitchIncrease * progress;
                }
            }

            if (captureSlider != null)
            {
                captureSlider.SetValueWithoutNotify(progress);
                if (sliderFillImage != null)
                {
                    if (progress <= 0.005f)
                    {
                        sliderFillImage.color = new Color(MinimalCaptureStartColor.r, MinimalCaptureStartColor.g, MinimalCaptureStartColor.b, 0f);
                    }
                    else
                    {
                        sliderFillImage.color = Color.Lerp(MinimalCaptureStartColor, MinimalCaptureReadyColor, progress);
                    }
                }
            }
        }

        private void UpdateBeamVisuals(bool on, float progress)
        {
            if (beamVisuals == null) return;

            Entity visualTarget = ResolveLockedTargetClient(LockedTargetNetId.Value);
            ResolveVisualAimRay(out Vector3 rayOrigin, out Vector3 rayDir, out bool hasCameraAim, out bool isLocallyHeld);
            float maxRange = detector != null ? detector.ViewDistance : 10f;
            LayerMask wallMask = detector != null ? detector.WallLayer : 1;

            beamVisuals.SetVisualState(
                on,
                rayOrigin,
                rayDir,
                maxRange,
                wallMask,
                hasCameraAim,
                isLocallyHeld,
                visualTarget,
                progress,
                TargetEffectiveStars.Value,
                TargetLostSight.Value);
        }

        private void ResolveVisualAimRay(out Vector3 origin, out Vector3 forward, out bool hasCameraAim, out bool isLocallyHeld)
        {
            if (NetworkManager.Singleton != null &&
                IsHeldByClient(NetworkManager.Singleton.LocalClientId) &&
                aimCamera != null)
            {
                origin = aimCamera.transform.position;
                forward = aimCamera.transform.forward;
                hasCameraAim = true;
                isLocallyHeld = true;
                return;
            }

            isLocallyHeld = false;
            if (isCurrentlyHeld && aimForward.Value.sqrMagnitude > 0.001f)
            {
                origin = aimOrigin.Value;
                forward = aimForward.Value.normalized;
                hasCameraAim = true;
                return;
            }

            origin = transform.TransformPoint(new Vector3(0f, -0.03f, 0.37f));
            forward = transform.forward;
            hasCameraAim = false;
        }

        private static Entity ResolveLockedTargetClient(ulong targetNetId)
        {
            if (targetNetId == ulong.MaxValue || NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
            {
                return null;
            }

            if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out NetworkObject netObj) &&
                netObj != null)
            {
                return netObj.GetComponent<Entity>();
            }

            return null;
        }

        public override Quaternion GetRemoteGripRotation(Inventory inventory)
        {
            return base.GetRemoteGripRotation(inventory);
        }

        private void UpdateChargeText(int _, int charge)
        {
            if (chargeText != null)
            {
                int clamped = Mathf.Clamp(charge, 0, maxCharge);
                float ratio = maxCharge > 0 ? (float)clamped / maxCharge : 0f;
                chargeText.text = $"{clamped}%";
                chargeText.color = ratio <= 0.15f
                    ? MinimalChargeCriticalColor
                    : (ratio <= 0.35f ? MinimalChargeWarnColor : MinimalChargeNormalColor);
            }
        }

        private void UpdateCaptureAudio(bool shouldPlay)
        {
            if (audioSource == null) return;

            if (shouldPlay)
            {
                audioSource.clip = captureLoopSound != null ? captureLoopSound : defaultAudioClip;
                audioSource.loop = true;
                audioSource.volume = captureLoopVolume;
                audioSource.pitch = basePitch + captureLoopPitchIncrease * CaptureProgressNormalized.Value;
                audioSource.Play();
                return;
            }

            audioSource.Stop();
            audioSource.clip = defaultAudioClip;
            audioSource.loop = defaultAudioLoop;
            audioSource.volume = 1f;
            audioSource.pitch = basePitch;

            if (!suppressStopSound && captureStopSound != null)
            {
                audioSource.PlayOneShot(captureStopSound);
            }

            suppressStopSound = false;
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayCaptureSuccessSoundRpc(Vector3 targetWorldPos)
        {
            suppressStopSound = true;
            beamVisuals?.TriggerCaptureSuccessBurst(targetWorldPos);

            if (audioSource == null || captureSuccessSound == null) return;

            audioSource.PlayOneShot(captureSuccessSound);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayConnectTargetSoundRpc()
        {
            if (connectTargetSound == null) return;

            AudioSource targetSource = lostTargetAudioSource != null ? lostTargetAudioSource : audioSource;
            if (targetSource != null)
            {
                targetSource.PlayOneShot(connectTargetSound, connectTargetVolume);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayLostTargetSoundRpc()
        {
            PlayLostTargetAudio();
        }

        private void PlayLostTargetAudio()
        {
            if (lostTargetAudioSource != null)
            {
                if (lostTargetSound != null)
                {
                    lostTargetAudioSource.PlayOneShot(lostTargetSound);
                }
                else if (lostTargetAudioSource.clip != null)
                {
                    lostTargetAudioSource.PlayOneShot(lostTargetAudioSource.clip);
                }
                else
                {
                    lostTargetAudioSource.Play();
                }
            }
            else if (audioSource != null && lostTargetSound != null)
            {
                audioSource.PlayOneShot(lostTargetSound);
            }
        }

        #region IChargeable Implementation

        public int CurrentCharge => Charge.Value;
        public int MaxCharge => maxCharge;

        void IChargeable.ModifyCharge(int amount)
        {
            if (!IsServer) return;

            Charge.Value = Mathf.Clamp(Charge.Value + amount, 0, maxCharge);
        }

        #endregion

        #endregion
    }
}
