using Unity.Netcode;
using UnityEngine;

namespace Player.Equipment.Flashlight
{
    // Runs after PlayerHeadSync (order 100) so beam proximity damping uses the solved world pose.
    [DefaultExecutionOrder(115)]
    public sealed class Flashlight : Item
    {
        [Header("Light & Volumetric Cone")]
        [SerializeField] private Light spotLight;
        [SerializeField] private Transform beamOrigin;
        [SerializeField] private MeshRenderer beamRenderer;
        [SerializeField, Min(0.1f)] private float baseSpotIntensity = 78f;
        [SerializeField, Min(0.01f)] private float filamentRampSeconds = 0.07f;

        [Header("Near-Surface Anti-Glare (Library / Tight Corridors)")]
        [Tooltip("Damps SpotLight intensity smoothly when shining point-blank at nearby surfaces to prevent bloom and lens-dirt washout.")]
        [SerializeField] private LayerMask nearSurfaceMask = ~((1 << 2) | (1 << 5) | (1 << 8) | (1 << 9) | (1 << 10) | (1 << 31));
        [SerializeField, Min(0.2f)] private float nearFadeStartDistance = 5.5f;
        [SerializeField, Min(0.1f)] private float nearFadeMinDistance = 0.55f;
        [SerializeField, Range(0.01f, 1f)] private float minNearIntensityScale = 0.045f;
        [SerializeField, Min(0.02f)] private float nearProbeRadius = 0.14f;
        [SerializeField, Min(1f)] private float intensitySmoothSpeed = 12f;

        [Header("Volumetric Cone Profiles")]
        [SerializeField, Range(0f, 1f)] private float ownerBeamIntensity = 0.24f;
        [SerializeField, Range(0.5f, 6f)] private float ownerFresnelPower = 1.05f;
        [SerializeField, Range(0.5f, 6f)] private float ownerCoreFocus = 1.45f;
        [SerializeField, Min(0.05f)] private float ownerCameraFadeStart = 0.42f;
        [SerializeField, Min(0.1f)] private float ownerCameraFadeEnd = 1.30f;
        [SerializeField, Range(0f, 1f)] private float ownerBackFaceWeight = 0.36f;
        [SerializeField, Range(0f, 1f)] private float worldBeamIntensity = 0.21f;
        [SerializeField, Range(0.5f, 6f)] private float worldFresnelPower = 3.25f;
        [SerializeField, Range(0.5f, 6f)] private float worldCoreFocus = 2.65f;
        [SerializeField, Min(0.05f)] private float worldCameraFadeStart = 0.35f;
        [SerializeField, Min(0.1f)] private float worldCameraFadeEnd = 1.25f;
        [SerializeField, Range(0f, 1f)] private float worldBackFaceWeight = 0.52f;

        [Header("Housing Presentation")]
        [SerializeField] private Renderer lensRenderer;
        [SerializeField] private Renderer reflectorRenderer;
        [SerializeField] private Renderer indicatorRenderer;
        [SerializeField] private Transform thumbSwitch;
        [SerializeField] private float switchSlideDistance = 0.0055f;

        [Header("Audio")]
        [SerializeField] private AudioClip turnOnClip;
        [SerializeField] private AudioClip turnOffClip;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int FresnelPowerId = Shader.PropertyToID("_FresnelPower");
        private static readonly int CoreFocusId = Shader.PropertyToID("_CoreFocus");
        private static readonly int CameraFadeStartId = Shader.PropertyToID("_CameraFadeStart");
        private static readonly int CameraFadeEndId = Shader.PropertyToID("_CameraFadeEnd");
        private static readonly int BackFaceWeightId = Shader.PropertyToID("_BackFaceWeight");

        private static readonly Color LensOffColor = new(0.24f, 0.23f, 0.20f, 1f);
        private static readonly Color LensOnColor = new(0.98f, 0.90f, 0.72f, 1f);
        private static readonly Color LensOnEmission = new(1.15f, 0.92f, 0.56f, 1f);
        private static readonly Color ReflectorOnEmission = new(0.45f, 0.34f, 0.18f, 1f);
        private static readonly Color IndicatorOffColor = new(0.10f, 0.12f, 0.10f, 1f);
        private static readonly Color IndicatorOnColor = new(0.38f, 0.92f, 0.48f, 1f);
        private static readonly Color IndicatorOnEmission = new(0.55f, 0.85f, 0.42f, 1f);

        private readonly NetworkVariable<bool> isOn = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly RaycastHit[] probeHits = new RaycastHit[8];

        private MaterialPropertyBlock beamBlock;
        private MaterialPropertyBlock lensBlock;
        private MaterialPropertyBlock reflectorBlock;
        private MaterialPropertyBlock indicatorBlock;

        private Vector3 switchOffLocalPosition;
        private bool hasSwitchBasePosition;
        private float powerVisualWeight;
        private float currentNearScale = 1f;
        private float currentConeNearScale = 1f;
        private float basePitch = 1f;

        public bool IsOn => isOn.Value;

        public override void Awake()
        {
            base.Awake();
            if (audioSource != null) basePitch = audioSource.pitch;
            if (thumbSwitch != null)
            {
                switchOffLocalPosition = thumbSwitch.localPosition;
                hasSwitchBasePosition = true;
            }
            ApplyImmediateVisualState(powered: false);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            isOn.OnValueChanged += OnPowerStateChanged;
            ApplyImmediateVisualState(isOn.Value);
        }

        public override void OnNetworkDespawn()
        {
            isOn.OnValueChanged -= OnPowerStateChanged;
            ApplyImmediateVisualState(powered: false);
            base.OnNetworkDespawn();
        }

        protected override void OnDisable()
        {
            ApplyImmediateVisualState(powered: false);
            base.OnDisable();
        }

        #region Item Actions & Networking

        protected override void ExecuteItemAction(GameObject player)
        {
            if (IsClient && IsSpawned)
            {
                TogglePowerServerRpc();
            }
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            isOn.Value = !isOn.Value;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TogglePowerServerRpc(RpcParams rpc = default)
        {
            if (!TryGetUsableHolderServer(rpc.Receive.SenderClientId, out _)) return;
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (IsServer && isOn.Value)
            {
                isOn.Value = false;
            }
        }

        public override string GetInfo() => isOn.Value.ToString();

        public override void ApplyInfo(string info)
        {
            if (IsServer && bool.TryParse(info, out bool loadedState))
            {
                isOn.Value = loadedState;
            }
        }

        private void OnPowerStateChanged(bool previousValue, bool newValue)
        {
            if (IsInventoryVisible && audioSource != null && audioSource.isActiveAndEnabled && !audioSource.mute)
            {
                AudioClip clip = newValue ? turnOnClip : turnOffClip;
                if (clip == null) clip = turnOnClip != null ? turnOnClip : turnOffClip;
                if (clip != null)
                {
                    float pitchOffset = Random.Range(-pitchVariation, pitchVariation);
                    audioSource.pitch = Mathf.Clamp(basePitch + pitchOffset, 0.5f, 2f);
                    audioSource.PlayOneShot(clip);
                }
            }

            UpdateSwitchPose(newValue);
        }

        #endregion

        #region Optics & Presentation

        protected override void LateUpdate()
        {
            base.LateUpdate();

            bool visible = IsInventoryVisible;
            if (!visible)
            {
                if (powerVisualWeight > 0f || (spotLight != null && spotLight.enabled) || (beamRenderer != null && beamRenderer.enabled))
                {
                    ApplyImmediateVisualState(powered: false);
                }
                return;
            }

            bool targetOn = IsSpawned && isOn.Value;
            float targetWeight = targetOn ? 1f : 0f;
            float rampStep = Time.deltaTime / Mathf.Max(0.01f, filamentRampSeconds);
            powerVisualWeight = Mathf.MoveTowards(powerVisualWeight, targetWeight, rampStep);

            bool active = powerVisualWeight > 0.001f;
            if (!active)
            {
                if (spotLight != null && spotLight.enabled) spotLight.enabled = false;
                if (beamRenderer != null && beamRenderer.enabled) beamRenderer.enabled = false;
                ApplyHousingEmission(0f);
                return;
            }

            float targetNearDistance = EvaluateNearSurfaceDistance();
            float nearT = Mathf.InverseLerp(nearFadeMinDistance, nearFadeStartDistance, targetNearDistance);
            float targetNearScale = Mathf.Lerp(minNearIntensityScale, 1f, nearT * nearT);
            float targetConeNearScale = Mathf.Lerp(0.22f, 1f, nearT);

            float smooth = 1f - Mathf.Exp(-intensitySmoothSpeed * Time.deltaTime);
            currentNearScale = Mathf.Lerp(currentNearScale, targetNearScale, smooth);
            currentConeNearScale = Mathf.Lerp(currentConeNearScale, targetConeNearScale, smooth);

            float shapedPower = powerVisualWeight * powerVisualWeight * (3f - 2f * powerVisualWeight);
            ApplyOptics(shapedPower, currentNearScale, currentConeNearScale);
            ApplyHousingEmission(shapedPower);
        }

        private float EvaluateNearSurfaceDistance()
        {
            Transform emitter = beamOrigin != null ? beamOrigin : transform;
            Vector3 origin = emitter.position;
            Vector3 forward = emitter.forward;

            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                nearProbeRadius,
                forward,
                probeHits,
                nearFadeStartDistance,
                nearSurfaceMask,
                QueryTriggerInteraction.Ignore);

            if (hitCount == 0) return nearFadeStartDistance;

            Transform ignoredRoot = transform.parent != null && isCurrentlyHeld ? transform.parent : transform;
            float nearest = nearFadeStartDistance;
            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCollider = probeHits[i].collider;
                if (hitCollider == null) continue;
                Transform hitTransform = hitCollider.transform;
                if (hitTransform == transform || hitTransform.IsChildOf(transform) ||
                    (ignoredRoot != transform && (hitTransform == ignoredRoot || hitTransform.IsChildOf(ignoredRoot))))
                {
                    continue;
                }

                float d = probeHits[i].distance;
                if (d < nearest) nearest = d;
            }

            return nearest;
        }

        private bool IsLocalOwnerViewing()
        {
            return isCurrentlyHeld && IsEquipped && NetworkManager != null && IsHeldByClient(NetworkManager.LocalClientId);
        }

        private void ApplyOptics(float powerWeight, float spotNearScale, float coneNearScale)
        {
            if (spotLight != null)
            {
                spotLight.enabled = true;
                spotLight.intensity = baseSpotIntensity * spotNearScale * powerWeight;
            }

            if (beamRenderer != null)
            {
                beamRenderer.enabled = true;
                beamRenderer.forceRenderingOff = false;

                bool ownerView = IsLocalOwnerViewing();
                float targetBeamIntensity = (ownerView ? ownerBeamIntensity : worldBeamIntensity) * coneNearScale * powerWeight;
                float fresnel = ownerView ? ownerFresnelPower : worldFresnelPower;
                float coreFocus = ownerView ? ownerCoreFocus : worldCoreFocus;
                float camStart = ownerView ? ownerCameraFadeStart : worldCameraFadeStart;
                float camEnd = ownerView ? ownerCameraFadeEnd : worldCameraFadeEnd;
                float backWeight = ownerView ? ownerBackFaceWeight : worldBackFaceWeight;

                beamBlock ??= new MaterialPropertyBlock();
                beamRenderer.GetPropertyBlock(beamBlock);
                beamBlock.SetFloat(IntensityId, targetBeamIntensity);
                beamBlock.SetFloat(FresnelPowerId, fresnel);
                beamBlock.SetFloat(CoreFocusId, coreFocus);
                beamBlock.SetFloat(CameraFadeStartId, camStart);
                beamBlock.SetFloat(CameraFadeEndId, camEnd);
                beamBlock.SetFloat(BackFaceWeightId, backWeight);
                beamRenderer.SetPropertyBlock(beamBlock);
            }
        }

        private void ApplyHousingEmission(float powerWeight)
        {
            if (lensRenderer != null)
            {
                lensBlock ??= new MaterialPropertyBlock();
                lensRenderer.GetPropertyBlock(lensBlock);
                lensBlock.SetColor(BaseColorId, Color.Lerp(LensOffColor, LensOnColor, powerWeight));
                lensBlock.SetColor(EmissionColorId, LensOnEmission * powerWeight);
                lensRenderer.SetPropertyBlock(lensBlock);
            }

            if (reflectorRenderer != null)
            {
                reflectorBlock ??= new MaterialPropertyBlock();
                reflectorRenderer.GetPropertyBlock(reflectorBlock);
                reflectorBlock.SetColor(EmissionColorId, ReflectorOnEmission * powerWeight);
                reflectorRenderer.SetPropertyBlock(reflectorBlock);
            }

            if (indicatorRenderer != null)
            {
                indicatorBlock ??= new MaterialPropertyBlock();
                indicatorRenderer.GetPropertyBlock(indicatorBlock);
                indicatorBlock.SetColor(BaseColorId, Color.Lerp(IndicatorOffColor, IndicatorOnColor, powerWeight));
                indicatorBlock.SetColor(EmissionColorId, IndicatorOnEmission * powerWeight);
                indicatorRenderer.SetPropertyBlock(indicatorBlock);
            }
        }

        private void UpdateSwitchPose(bool powered)
        {
            if (!hasSwitchBasePosition || thumbSwitch == null) return;
            thumbSwitch.localPosition = switchOffLocalPosition + new Vector3(0f, 0f, powered ? switchSlideDistance : 0f);
        }

        private void ApplyImmediateVisualState(bool powered)
        {
            bool effective = powered && IsInventoryVisible;
            powerVisualWeight = effective ? 1f : 0f;
            currentNearScale = 1f;
            currentConeNearScale = 1f;

            UpdateSwitchPose(powered);
            ApplyHousingEmission(powerVisualWeight);

            if (!effective)
            {
                if (spotLight != null) spotLight.enabled = false;
                if (beamRenderer != null) beamRenderer.enabled = false;
            }
            else
            {
                ApplyOptics(1f, 1f, 1f);
            }
        }

        #endregion
    }
}
