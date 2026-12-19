using System;
using System.Collections.Generic;
using Player;
using Steamworks;
using Unity.Netcode;
using UnityEngine;
using Player.Network;
using Enemy;

namespace Player.Equipment
{
    [RequireComponent(typeof(AudioSource))]
    public class WalkieTalkie : Item
    {
        public static readonly HashSet<WalkieTalkie> AllRadios = new();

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

        private int sampleRate;
        private VoiceAudioBuffer radioBuffer;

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

            isOn.OnValueChanged += OnPowerStateChanged;
            UpdateVisualsAndAudioState(isOn.Value, playSound: false);
        }

        public override void OnNetworkDespawn()
        {
            AllRadios.Remove(this);
            isOn.OnValueChanged -= OnPowerStateChanged;


            base.OnNetworkDespawn();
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

            radioBuffer = new VoiceAudioBuffer(sampleRate, bufferSeconds: 2.5f, prebufferSeconds: 0.08f);

            if (speakerSource == null) speakerSource = GetComponent<AudioSource>();

            speakerSource.clip = AudioClip.Create("RadioSpeakerClip", sampleRate, 1, sampleRate, true, OnAudioRead);
            speakerSource.loop = true;
            speakerSource.spatialBlend = 1.0f; // 3D просторовий звук
            speakerSource.Play();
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
            UpdateVisualsAndAudioState(newValue, playSound: true);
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
                AudioClip clipToPlay = active ? turnOnClip : turnOffClip;
                if (clipToPlay != null) audioSource.PlayOneShot(clipToPlay);
            }
        }

        #endregion

        #region Audio Streaming

        public void WriteVoiceData(byte[] uncompressedData, int size, float volumeMultiplier = 1.0f)
        {
            if (!isOn.Value || radioBuffer == null) return;
            radioBuffer.WriteData(uncompressedData, size, volumeMultiplier);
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
            if (radioBuffer != null && isOn.Value)
            {
                radioBuffer.ReadData(data);
            }
            else
            {
                Array.Clear(data, 0, data.Length);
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