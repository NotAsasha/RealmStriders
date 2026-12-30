using System;
using System.Collections.Generic;
using Enemy;
using Player;
using Player.Network;
using Steamworks;
using Unity.Netcode;
using UnityEngine;

namespace Player.Equipment
{
    [RequireComponent(typeof(AudioSource))]
    public class WalkieTalkie : Item
    {
        public static readonly HashSet<WalkieTalkie> AllRadios = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticRadios() => AllRadios.Clear();

        [Header("Walkie-Talkie Settings")]
        public NetworkVariable<bool> isOn = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Header("Audio Components")]
        [SerializeField] private AudioSource speakerSource;
        [SerializeField] private AudioClip turnOnClip;
        [SerializeField] private AudioClip turnOffClip;
        [SerializeField] private SoundProducer soundProducer;

        [Header("Visual Feedback")]
        [SerializeField] private Renderer indicatorRenderer;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private readonly NetworkVariable<bool> isTransmitting = new(false);
        private MaterialPropertyBlock indicatorProperties;
        private float transmissionExpiresAt;
        private float localTransmissionExpiresAt;
        private const float TransmissionHoldSeconds = 0.35f;

        private int sampleRate;
        private AudioClip radioClip;
        private readonly object audioBuffersLock = new();
        private readonly Dictionary<ulong, VoiceAudioBuffer> senderBuffers = new();
        private readonly List<VoiceAudioBuffer> activeBuffers = new();

        public override bool IsHoldActionActive => CanTransmit() &&
            (isTransmitting.Value || (NetworkManager != null && IsHeldByClient(NetworkManager.LocalClientId) &&
                                     Time.unscaledTime < localTransmissionExpiresAt));

        public void NotifyLocalTransmission()
        {
            localTransmissionExpiresAt = Time.unscaledTime + TransmissionHoldSeconds;
        }

        public void RefreshTransmissionServer()
        {
            if (!IsServer || !CanTransmit()) return;
            transmissionExpiresAt = Time.unscaledTime + TransmissionHoldSeconds;
            isTransmitting.Value = true;
        }

        private void Update()
        {
            if (IsSpawned && IsServer && isTransmitting.Value &&
                (!CanTransmit() || Time.unscaledTime >= transmissionExpiresAt))
                isTransmitting.Value = false;
        }

        #region Unity & Network Lifecycle

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            AllRadios.Add(this);
            if (soundProducer == null) soundProducer = GetComponent<SoundProducer>();

            try { InitAudioBuffer(); }
            catch (Exception ex)
            {
                Debug.LogError(ex);
            }

            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            VoiceVolumeManager.OnPlayerUnregistered += HandlePlayerUnregistered;
            isOn.OnValueChanged += OnPowerStateChanged;
            UpdateVisualsAndAudioState(isOn.Value, playSound: false);
        }

        public override void OnNetworkDespawn()
        {
            AllRadios.Remove(this);
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            VoiceVolumeManager.OnPlayerUnregistered -= HandlePlayerUnregistered;
            isOn.OnValueChanged -= OnPowerStateChanged;
            CleanupAudioBuffer();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            AllRadios.Remove(this);
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            VoiceVolumeManager.OnPlayerUnregistered -= HandlePlayerUnregistered;
            CleanupAudioBuffer();
            base.OnDestroy();
        }

        private void InitAudioBuffer()
        {
            sampleRate = 24000;
            if (SteamClient.IsValid)
            {
                try
                {
                    sampleRate = (int)SteamUser.OptimalSampleRate;
                }
                catch
                {
                    sampleRate = 24000;
                }
            }
            if (sampleRate <= 0) sampleRate = 24000;

            if (speakerSource == null) speakerSource = GetComponent<AudioSource>();
            if (speakerSource == null) return;

            if (radioClip != null)
            {
                Destroy(radioClip);
                radioClip = null;
            }

            radioClip = AudioClip.Create("RadioSpeakerClip", sampleRate, 1, sampleRate, true, OnAudioRead);
            speakerSource.clip = radioClip;
            speakerSource.loop = true;
            speakerSource.spatialBlend = 1.0f;
            speakerSource.Play();
        }

        private void CleanupAudioBuffer()
        {
            if (speakerSource != null)
            {
                speakerSource.Stop();
                if (speakerSource.clip == radioClip)
                {
                    speakerSource.clip = null;
                }
            }

            if (radioClip != null)
            {
                Destroy(radioClip);
                radioClip = null;
            }

            lock (audioBuffersLock)
            {
                senderBuffers.Clear();
                activeBuffers.Clear();
            }
        }

        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (!IsSpawned || speakerSource == null || radioClip == null) return;

            if (speakerSource.clip != radioClip)
            {
                speakerSource.clip = radioClip;
            }
            if (!speakerSource.isPlaying && speakerSource.isActiveAndEnabled)
            {
                speakerSource.Play();
            }
        }

        private void HandlePlayerUnregistered(ulong clientId, SteamId steamId)
        {
            lock (audioBuffersLock)
            {
                if (senderBuffers.TryGetValue(clientId, out VoiceAudioBuffer buffer))
                {
                    senderBuffers.Remove(clientId);
                    activeBuffers.Remove(buffer);
                }
            }
        }

        #endregion

        #region Item Actions

        protected override void ExecuteItemAction(GameObject player)
        {
            TogglePowerServerRpc();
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
            if (!IsHeldByClient(rpc.Receive.SenderClientId)) return;
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (!IsServer) return;
            isTransmitting.Value = false;
            localTransmissionExpiresAt = 0f;
            if (isOn.Value)
            {
                isOn.Value = false;
            }
        }

        private void OnPowerStateChanged(bool previousValue, bool newValue)
        {
            if (!newValue)
            {
                ClearAllVoiceBuffers();
            }
            UpdateVisualsAndAudioState(newValue, playSound: true);
        }

        private void ClearAllVoiceBuffers()
        {
            lock (audioBuffersLock)
            {
                for (int i = 0; i < activeBuffers.Count; i++)
                {
                    activeBuffers[i].Clear();
                }
            }
        }

        private void UpdateVisualsAndAudioState(bool active, bool playSound)
        {
            if (indicatorRenderer != null)
            {
                indicatorProperties ??= new MaterialPropertyBlock();
                Color color = active ? Color.green : Color.red;
                indicatorRenderer.GetPropertyBlock(indicatorProperties);
                indicatorProperties.SetColor(BaseColorId, color);
                indicatorProperties.SetColor(ColorId, color);
                indicatorRenderer.SetPropertyBlock(indicatorProperties);
            }

            if (playSound && audioSource != null)
            {
                AudioClip clipToPlay = active ? turnOnClip : (turnOffClip != null ? turnOffClip : turnOnClip);
                if (clipToPlay != null) audioSource.PlayOneShot(clipToPlay);
            }
        }

        #endregion

        #region Audio Streaming

        public void WriteVoiceData(byte[] uncompressedData, int size, float normalizedVolume = 1.0f)
        {
            WriteVoiceData(0, uncompressedData, size, normalizedVolume);
        }

        public void WriteVoiceData(ulong senderClientId, byte[] uncompressedData, int size, float normalizedVolume = 1.0f)
        {
            if (!isOn.Value || uncompressedData == null || size < 2 || normalizedVolume <= 0.001f) return;

            if (speakerSource != null && radioClip != null &&
                !speakerSource.isPlaying && speakerSource.isActiveAndEnabled)
            {
                speakerSource.clip = radioClip;
                speakerSource.Play();
            }

            VoiceAudioBuffer buffer;
            lock (audioBuffersLock)
            {
                if (!senderBuffers.TryGetValue(senderClientId, out buffer))
                {
                    int rate = sampleRate > 0 ? sampleRate : 24000;
                    buffer = new VoiceAudioBuffer(rate, bufferSeconds: 1.0f, prebufferSeconds: 0.06f, maxLatencySeconds: 0.35f);
                    senderBuffers[senderClientId] = buffer;
                    activeBuffers.Add(buffer);
                }
            }

            buffer.WriteData(uncompressedData, size, normalizedVolume);
        }

        public void RefreshNoiseFromVoice()
        {
            if (!IsServer || !CanTransmit() || soundProducer == null) return;

            soundProducer.RefreshContinuousNoise();
        }

        public static WalkieTalkie GetTransmittingRadio(ulong clientId)
        {
            if (NetworkManager.Singleton == null
                || !NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                || client.PlayerObject == null)
            {
                return null;
            }

            foreach (var radio in AllRadios)
            {
                if (IsHeldByPlayer(radio, client.PlayerObject))
                {
                    return radio;
                }
            }

            return null;
        }

        private void OnAudioRead(float[] data)
        {
            Array.Clear(data, 0, data.Length);
            if (!isOn.Value) return;

            int activeSpeakers = 0;
            lock (audioBuffersLock)
            {
                for (int i = 0; i < activeBuffers.Count; i++)
                {
                    if (activeBuffers[i].MixInto(data))
                    {
                        activeSpeakers++;
                    }
                }
            }

            // Soft-limit when multiple teammates transmit over radio at the same time.
            if (activeSpeakers > 1)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    data[i] = VoiceAudioBuffer.SoftLimit(data[i], 0.75f, 0.98f);
                }
            }
        }

        #endregion

        #region Helpers & Save

        public bool CanTransmit()
        {
            if (!isCurrentlyHeld || !IsEquipped || !isOn.Value) return false;
            if (NetworkManager != null && IsHeldByClient(NetworkManager.LocalClientId) && VoiceChat.IsLocalPlayerJammed)
                return false;
            return true;
        }

        public static bool IsLocalPlayerHoldingActiveRadio()
        {
            NetworkClient localClient = NetworkManager.Singleton?.LocalClient;
            NetworkObject localPlayer = localClient?.PlayerObject;
            if (localPlayer == null) return false;

            foreach (var radio in AllRadios)
            {
                if (IsHeldByPlayer(radio, localPlayer))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsHeldByPlayer(WalkieTalkie radio, NetworkObject player)
        {
            return radio != null
                && radio.gameObject.activeInHierarchy
                && radio.CanTransmit()
                && radio.transform.IsChildOf(player.transform);
        }

        public override string GetInfo() => isOn.Value.ToString();

        public override void ApplyInfo(string info)
        {
            if (bool.TryParse(info, out bool loadedState) && IsServer)
            {
                isOn.Value = loadedState;
            }
        }

        #endregion
    }
}
