using System.Collections;
using System.Collections.Generic;
using Player.Equipment;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;

namespace Base.CozyBase
{
    [DisallowMultipleComponent]
    public sealed class CozyRadioController : Item
    {
        [Header("Spatial Audio")]
        [SerializeField] private AudioSource musicSource;

        [Header("Switch Feedback")]
        [SerializeField] private AudioSource clickSource;
        [SerializeField] private AudioClip toggleClickClip;

        [Header("Dial Visuals")]
        [SerializeField] private Renderer dialRenderer;
        [SerializeField, Min(0)] private int dialMaterialIndex = 0;
        [SerializeField] private string dialColorProperty = "_BaseColor";
        [SerializeField, ColorUsage(true, true)] private Color dialOnColor = new Color(1.8f, 1.05f, 0.35f, 1f);
        [SerializeField, ColorUsage(true, true)] private Color dialOffColor = new Color(0.08f, 0.06f, 0.05f, 1f);
        [SerializeField] private Light dialGlowLight;

        [Header("Playback Settings")]
        [SerializeField] private bool startTurnedOn = true;
        [SerializeField, Range(0f, 1f)] private float targetVolume = 0.22f;
        [SerializeField, Min(0.01f)] private float fadeSpeed = 3.5f;
        [SerializeField, Min(0f)] private float startOffsetSeconds = 0f;

        public NetworkVariable<bool> isOn = new(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private MaterialPropertyBlock propertyBlock;
        private int dialColorPropertyId;
        private bool hasValidDialRenderer;
        private float baseDialLightIntensity;

        private Coroutine playbackCoroutine;
        private bool localTurnedOn;
        private float currentFade;

        private bool IsTurnedOn => IsSpawned ? isOn.Value : localTurnedOn;

        public override void Awake()
        {
            base.Awake();

            propertyBlock = new MaterialPropertyBlock();
            string propName = string.IsNullOrWhiteSpace(dialColorProperty) ? "_BaseColor" : dialColorProperty;
            dialColorPropertyId = Shader.PropertyToID(propName);

            if (dialRenderer != null)
            {
                var sharedMaterials = new List<Material>(4);
                dialRenderer.GetSharedMaterials(sharedMaterials);
                hasValidDialRenderer = dialMaterialIndex >= 0
                    && dialMaterialIndex < sharedMaterials.Count
                    && sharedMaterials[dialMaterialIndex] != null;
            }

            if (dialGlowLight != null)
            {
                baseDialLightIntensity = dialGlowLight.intensity;
            }

            localTurnedOn = startTurnedOn;
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            if (musicSource != null)
            {
                musicSource.mute = true;
            }

            SyncImmediateFade(IsTurnedOn);

            if (musicSource != null)
            {
                playbackCoroutine = StartCoroutine(BeginPlayback());
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                isOn.Value = startTurnedOn;
            }

            isOn.OnValueChanged += HandlePowerStateChanged;
            SyncImmediateFade(isOn.Value);
        }

        public override void OnNetworkDespawn()
        {
            isOn.OnValueChanged -= HandlePowerStateChanged;
            base.OnNetworkDespawn();
        }

        protected override void OnDisable()
        {
            if (playbackCoroutine != null)
            {
                StopCoroutine(playbackCoroutine);
                playbackCoroutine = null;
            }

            if (musicSource != null)
            {
                musicSource.Stop();
                musicSource.mute = true;
            }

            base.OnDisable();
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();

            bool turnedOn = IsTurnedOn;
            float desiredFade = turnedOn ? 1f : 0f;
            float nextFade = (!IsInventoryVisible && !turnedOn)
                ? 0f
                : Mathf.MoveTowards(currentFade, desiredFade, fadeSpeed * Time.deltaTime);

            if (Mathf.Abs(nextFade - currentFade) > 1e-5f)
            {
                currentFade = nextFade;
                ApplyVolumeAndDial(currentFade);
            }

            if (musicSource == null) return;

            CameraMovement cameraMovement = CameraMovement.Instance;
            Transform listener = cameraMovement != null ? cameraMovement.AudioListenerTransform : null;
            float maxDist = musicSource.maxDistance;
            bool nearby = listener != null
                && (musicSource.transform.position - listener.position).sqrMagnitude < maxDist * maxDist;
            bool shouldEmit = IsInventoryVisible && nearby && currentFade > 0.0005f && musicSource.isPlaying;

            // Mute when hidden, outside range, stopped, or faded out so zero native DSP tails leak.
            if (musicSource.mute != !shouldEmit)
            {
                musicSource.mute = !shouldEmit;
            }
        }

        protected override void ExecuteItemAction(GameObject player)
        {
            if (!IsSpawned)
            {
                localTurnedOn = !localTurnedOn;
                PlayToggleClick();
                return;
            }

            TogglePowerServerRpc();
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            SetPowerServer(!isOn.Value, playClick: true);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TogglePowerServerRpc(RpcParams rpc = default)
        {
            if (!TryGetUsableHolderServer(rpc.Receive.SenderClientId, out _)) return;
            SetPowerServer(!isOn.Value, playClick: true);
        }

        public override void TurnOffServer()
        {
            if (!IsServer || !isOn.Value) return;
            SetPowerServer(false, playClick: false);
        }

        public override string GetInfo() => isOn.Value.ToString();

        public override void ApplyInfo(string info)
        {
            if (!IsServer || !bool.TryParse(info, out bool loadedState)) return;
            isOn.Value = loadedState;
            SyncImmediateFade(loadedState);
        }

        private void SetPowerServer(bool nextState, bool playClick)
        {
            if (!IsServer) return;
            if (isOn.Value != nextState)
            {
                isOn.Value = nextState;
            }

            if (playClick)
            {
                PlayToggleClickClientRpc();
            }
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void PlayToggleClickClientRpc()
        {
            PlayToggleClick();
        }

        private void HandlePowerStateChanged(bool previousValue, bool newValue)
        {
            localTurnedOn = newValue;
            if (!newValue && !IsInventoryVisible)
            {
                SyncImmediateFade(false);
            }
        }

        private IEnumerator BeginPlayback()
        {
            AudioClip clip = musicSource.clip;
            if (clip == null)
            {
                playbackCoroutine = null;
                yield break;
            }

            if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            while (clip.loadState == AudioDataLoadState.Loading) yield return null;
            if (clip.loadState != AudioDataLoadState.Loaded)
            {
                playbackCoroutine = null;
                yield break;
            }

            if (clip.samples > 0)
            {
                long totalSamples = (long)(startOffsetSeconds * clip.frequency);
                int sampleOffset = (int)(totalSamples % clip.samples);
                musicSource.timeSamples = sampleOffset < 0 ? 0 : sampleOffset;
            }

            musicSource.volume = currentFade * targetVolume;
            musicSource.Play();
            playbackCoroutine = null;
        }

        private void SyncImmediateFade(bool turnedOn)
        {
            localTurnedOn = turnedOn;
            currentFade = turnedOn ? 1f : 0f;
            ApplyVolumeAndDial(currentFade);

            if (!turnedOn && musicSource != null)
            {
                musicSource.mute = true;
            }
        }

        private void ApplyVolumeAndDial(float fade)
        {
            if (musicSource != null)
            {
                musicSource.volume = fade * targetVolume;
            }

            if (hasValidDialRenderer && dialRenderer != null)
            {
                Color dialColor = Color.Lerp(dialOffColor, dialOnColor, fade);
                dialRenderer.GetPropertyBlock(propertyBlock, dialMaterialIndex);
                propertyBlock.SetColor(dialColorPropertyId, dialColor);
                dialRenderer.SetPropertyBlock(propertyBlock, dialMaterialIndex);
            }

            if (dialGlowLight != null)
            {
                float intensity = baseDialLightIntensity * fade;
                dialGlowLight.intensity = intensity;
                bool shouldEnable = IsInventoryVisible && fade > 0.001f && baseDialLightIntensity > 0f;
                if (dialGlowLight.enabled != shouldEnable)
                {
                    dialGlowLight.enabled = shouldEnable;
                }
            }
        }

        private void PlayToggleClick()
        {
            if (!IsInventoryVisible) return;

            AudioSource source = clickSource != null ? clickSource : audioSource;
            if (source == null || !source.isActiveAndEnabled || source.mute) return;

            float pitchOffset = Random.Range(-pitchVariation, pitchVariation);
            source.pitch = Mathf.Clamp(1.0f + pitchOffset, 0.5f, 2.0f);

            if (toggleClickClip != null)
            {
                source.PlayOneShot(toggleClickClip);
            }
            else if (source.clip != null)
            {
                source.Play();
            }
        }
    }
}
