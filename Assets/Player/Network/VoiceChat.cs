using System;
using System.Collections.Generic;
using System.IO;
using Assets.Player.UI;
using Enemy;
using FileSystem.Scripts;
using Player.Equipment;
using Player.Movement;
using Steamworks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Player.Network
{
    public class VoiceChat : NetworkBehaviour
    {
        private const int MaxVoicePacketBytes = 32768;
        private const float VoiceGateHoldSeconds = 0.22f;
        private const float VoiceLevelDecaySeconds = 0.12f;

        [Header("Audio Settings")]
        [Tooltip("3D AudioSource на голові персонажа (живий голос гравця поруч)")]
        [SerializeField] private AudioSource proximityAudioSource;

        [Header("Enemy Hearing")]
        [SerializeField] private SoundProducer voiceSoundProducer;
        [SerializeField, Range(0f, 1f)] private float voiceNoiseThreshold = SettingsSave.DefaultVoiceNoiseThreshold;

        [Header("Local HUD")]
        [SerializeField] private GameObject voiceIndicator;

        private readonly NetworkVariable<ulong> ownerSteamId = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private static readonly Dictionary<ulong, float> serverJammedClientsUntil = new();
        private static float localJammedUntilTime;
        private static VoiceChat activeLocalInstance;
        private static bool micMonitorRequested;
        private static float currentLocalVoiceLevel;

        public static bool IsLocalPlayerJammed => Time.unscaledTime < localJammedUntilTime;
        public static bool HasActiveLocalVoiceChat => activeLocalInstance != null && activeLocalInstance.IsSpawned;
        public static float CurrentLocalVoiceLevel => currentLocalVoiceLevel;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVoiceStaticState()
        {
            serverJammedClientsUntil.Clear();
            localJammedUntilTime = 0f;
            activeLocalInstance = null;
            micMonitorRequested = false;
            currentLocalVoiceLevel = 0f;
        }

        public static void SetMicMonitorRequested(bool requested)
        {
            micMonitorRequested = requested;
            if (activeLocalInstance != null && activeLocalInstance.IsSpawned && activeLocalInstance.IsOwner)
            {
                activeLocalInstance.UpdateRecordingState();
            }
        }

        public static void ApplyHushJamServer(Vector3 origin, float radius, float duration)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || duration <= 0f || radius <= 0f)
                return;

            float radiusSq = radius * radius;
            float expiresAt = Time.unscaledTime + duration;
            var clients = NetworkManager.Singleton.ConnectedClientsList;
            for (int i = 0; i < clients.Count; i++)
            {
                NetworkClient client = clients[i];
                if (client.PlayerObject == null) continue;
                if ((client.PlayerObject.transform.position - origin).sqrMagnitude > radiusSq) continue;

                if (serverJammedClientsUntil.TryGetValue(client.ClientId, out float existing))
                    serverJammedClientsUntil[client.ClientId] = Mathf.Max(existing, expiresAt);
                else
                    serverJammedClientsUntil[client.ClientId] = expiresAt;
            }
        }

        public static bool IsClientJammedServer(ulong clientId)
        {
            if (!serverJammedClientsUntil.TryGetValue(clientId, out float expiresAt)) return false;
            if (Time.unscaledTime < expiresAt) return true;
            serverJammedClientsUntil.Remove(clientId);
            return false;
        }

        public static void ApplyLocalHushJam(float duration)
        {
            if (duration <= 0f) return;
            localJammedUntilTime = Mathf.Max(localJammedUntilTime, Time.unscaledTime + duration);
        }

        private MemoryStream voiceInputStream;
        private MemoryStream voiceOutputStream;
        private MemoryStream voiceAnalysisStream;
        private MemoryStream voiceCompressedReceiveStream;

        private struct VoicePacket : INetworkSerializable
        {
            private static byte[] sharedReceiveBuffer = new byte[MaxVoicePacketBytes];
            public byte[] Buffer;
            public int Length;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                if (!serializer.IsReader && (Buffer == null || Length <= 0 || Length > Buffer.Length || Length > MaxVoicePacketBytes))
                {
                    Length = 0;
                }

                serializer.SerializeValue(ref Length);
                if (Length <= 0)
                {
                    if (serializer.IsReader) Buffer = null;
                    return;
                }

                if (serializer.IsReader)
                {
                    var reader = serializer.GetFastBufferReader();
                    if (Length > MaxVoicePacketBytes || Length > reader.Length - reader.Position)
                    {
                        Buffer = null;
                        Length = 0;
                        return;
                    }

                    if (sharedReceiveBuffer == null || sharedReceiveBuffer.Length < Length)
                    {
                        sharedReceiveBuffer = new byte[Mathf.NextPowerOfTwo(Length)];
                    }

                    reader.ReadBytesSafe(ref sharedReceiveBuffer, Length);
                    Buffer = sharedReceiveBuffer;
                }
                else
                {
                    serializer.GetFastBufferWriter().WriteBytesSafe(Buffer, Length);
                }
            }
        }

        private int sampleRate;
        private VoiceAudioBuffer proximityBuffer;
        private AudioClip proximityClip;
        private SettingsFile settingsFile;
        private Inventory inventory;
        private Human human;
        private InputAction boundVoiceAction;
        private VoiceMode voiceMode = VoiceMode.ButtonHold;
        private float activeNoiseThreshold = SettingsSave.DefaultVoiceNoiseThreshold;
        private bool isVoiceButtonHeld;
        private bool isRecording;
        private float lastSpeechTime = float.NegativeInfinity;
        private float lastVoiceAboveThresholdTime = float.NegativeInfinity;
        private float lastVoiceSampleTime = float.NegativeInfinity;

        public override void OnNetworkSpawn()
        {
            human = GetComponent<Human>();
            ownerSteamId.OnValueChanged += OnOwnerSteamIdChanged;
            if (ownerSteamId.Value != 0)
            {
                VoiceVolumeManager.RegisterPlayer(OwnerClientId, ownerSteamId.Value);
            }

            if (!IsClient) return;

            inventory = GetComponentInParent<Inventory>();
            SetVoiceIndicatorVisible(false);
            activeNoiseThreshold = voiceNoiseThreshold;

            sampleRate = ResolveSampleRate();

            voiceInputStream = new MemoryStream();
            voiceOutputStream = new MemoryStream();
            voiceAnalysisStream = new MemoryStream();
            voiceCompressedReceiveStream = new MemoryStream();

            if (!IsOwner)
            {
                proximityBuffer = new VoiceAudioBuffer(sampleRate, bufferSeconds: 1.0f, prebufferSeconds: 0.06f, maxLatencySeconds: 0.35f);
                SetupProximityAudio();
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            }
            else
            {
                activeLocalInstance = this;
                currentLocalVoiceLevel = 0f;
                BindInput();
                LoadVoiceSettings();

                ulong steamId = 0;
                if (SteamClient.IsValid)
                {
                    try { steamId = (ulong)SteamClient.SteamId; } catch { }
                }
                if (steamId != 0)
                {
                    RegisterSteamIdServerRpc(steamId);
                }
            }
        }

        private static int ResolveSampleRate()
        {
            int rate = 24000;
            if (SteamClient.IsValid)
            {
                try
                {
                    rate = (int)SteamUser.OptimalSampleRate;
                }
                catch
                {
                    rate = 24000;
                }
            }
            return rate > 0 ? rate : 24000;
        }

        private void OnOwnerSteamIdChanged(ulong previousValue, ulong newValue)
        {
            if (newValue != 0)
            {
                VoiceVolumeManager.RegisterPlayer(OwnerClientId, newValue);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RegisterSteamIdServerRpc(ulong steamId, RpcParams rpcParams = default)
        {
            if (!IsServer || rpcParams.Receive.SenderClientId != OwnerClientId || steamId == 0) return;
            ownerSteamId.Value = steamId;
        }

        private void SetupProximityAudio()
        {
            if (proximityAudioSource == null) return;

            if (proximityClip != null)
            {
                Destroy(proximityClip);
                proximityClip = null;
            }

            proximityClip = AudioClip.Create("Voice_Proximity", sampleRate, 1, sampleRate, true, OnAudioRead);
            proximityAudioSource.clip = proximityClip;
            proximityAudioSource.loop = true;
            proximityAudioSource.Play();
        }

        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (!IsSpawned || !IsClient || IsOwner || proximityAudioSource == null || proximityClip == null) return;

            // Unity stops active streaming AudioSources when the OS audio device changes.
            if (proximityAudioSource.clip != proximityClip)
            {
                proximityAudioSource.clip = proximityClip;
            }
            if (!proximityAudioSource.isPlaying && proximityAudioSource.isActiveAndEnabled)
            {
                proximityAudioSource.Play();
            }
        }

        private void BindInput()
        {
            if (boundVoiceAction != null) return;
            if (PlayerMovement.Instance == null || PlayerMovement.Instance.controls == null) return;

            boundVoiceAction = PlayerMovement.Instance.controls.Gameplay.Voice;
            boundVoiceAction.started += OnVoiceStarted;
            boundVoiceAction.canceled += OnVoiceCanceled;
            isVoiceButtonHeld = !InputBindings.IsAnyRebindingActive && boundVoiceAction.IsPressed();
        }

        private void UnbindInput()
        {
            if (boundVoiceAction == null) return;
            boundVoiceAction.started -= OnVoiceStarted;
            boundVoiceAction.canceled -= OnVoiceCanceled;
            boundVoiceAction = null;
            isVoiceButtonHeld = false;
        }

        private void OnVoiceStarted(InputAction.CallbackContext ctx)
        {
            if (InputBindings.IsAnyRebindingActive) return;
            isVoiceButtonHeld = true;
            UpdateRecordingState();
        }

        private void OnVoiceCanceled(InputAction.CallbackContext ctx)
        {
            isVoiceButtonHeld = false;
            UpdateRecordingState();
        }

        private void Update()
        {
            if (!IsSpawned || !IsClient) return;

            if (!IsOwner)
            {
                if (IsLocalPlayerJammed && proximityBuffer != null && proximityBuffer.HasBufferedAudio)
                {
                    proximityBuffer.Clear();
                }
                return;
            }

            if (boundVoiceAction == null)
                BindInput();

            if (settingsFile == null)
                LoadVoiceSettings();

            if (!Application.isFocused)
            {
                isVoiceButtonHeld = false;
                currentLocalVoiceLevel = 0f;
                SetRecording(false);
                SetVoiceIndicatorVisible(false);
                return;
            }

            // Poll actual key state each frame so Alt-Tab releases, rebinds, or analog thresholds never stick Push-to-Talk open.
            isVoiceButtonHeld = boundVoiceAction != null &&
                                boundVoiceAction.enabled &&
                                !InputBindings.IsAnyRebindingActive &&
                                boundVoiceAction.IsPressed();

            UpdateRecordingState();
            ListenForVoice();

            if (Time.unscaledTime - lastVoiceSampleTime > VoiceLevelDecaySeconds)
            {
                currentLocalVoiceLevel = Mathf.MoveTowards(currentLocalVoiceLevel, 0f, Time.unscaledDeltaTime * 2.5f);
            }

            if (IsLocalPlayerJammed || Time.unscaledTime - lastSpeechTime > VoiceGateHoldSeconds)
            {
                SetVoiceIndicatorVisible(false);
            }
        }

        private void LoadVoiceSettings()
        {
            if (GameFileHandler.Instance == null) return;

            SettingsFile foundSettings =
                GameFileHandler.Instance.SearchForFileByName("Settings") as SettingsFile;
            if (foundSettings == null) return;

            if (settingsFile != foundSettings)
            {
                if (settingsFile != null) SettingsFile.OnSettingsChanged -= OnSettingsChanged;
                settingsFile = foundSettings;
                SettingsFile.OnSettingsChanged += OnSettingsChanged;
            }

            ApplySettingsValues();
        }

        private void OnSettingsChanged()
        {
            if (settingsFile == null) return;
            ApplySettingsValues();
        }

        private void ApplySettingsValues()
        {
            voiceMode = settingsFile.save.voiceMode;
            activeNoiseThreshold = Mathf.Clamp01(settingsFile.save.voiceNoiseThreshold);
            UpdateRecordingState();
        }

        private void UpdateRecordingState()
        {
            if (!IsSpawned || !IsOwner) return;

            bool shouldRecord = Application.isFocused &&
                                (voiceMode == VoiceMode.VoiceActivation || isVoiceButtonHeld || micMonitorRequested);
            SetRecording(shouldRecord);
        }

        private void SetRecording(bool shouldRecord)
        {
            if (isRecording == shouldRecord || !SteamClient.IsValid) return;

            try
            {
                SteamUser.VoiceRecord = shouldRecord;
                isRecording = shouldRecord;
            }
            catch
            {
                isRecording = false;
            }
        }

        private void ListenForVoice()
        {
            if (!Application.isFocused || !SteamClient.IsValid || voiceInputStream == null) return;

            while (SteamUser.HasVoiceData)
            {
                voiceInputStream.SetLength(0);
                int compressedBytesWritten = SteamUser.ReadVoiceData(voiceInputStream);
                if (compressedBytesWritten <= 0 || compressedBytesWritten > MaxVoicePacketBytes) continue;

                float voiceLevel = GetVoiceLevel(compressedBytesWritten);
                float now = Time.unscaledTime;
                currentLocalVoiceLevel = voiceLevel;
                lastVoiceSampleTime = now;

                bool aboveThreshold = voiceLevel >= activeNoiseThreshold;
                if (aboveThreshold)
                {
                    lastVoiceAboveThresholdTime = now;
                }

                // Keep the voice activation gate open briefly after speech dips so word endings are not chopped.
                bool voiceGateOpen = aboveThreshold || (now - lastVoiceAboveThresholdTime) <= VoiceGateHoldSeconds;

                bool shouldTransmit = voiceMode == VoiceMode.VoiceActivation
                    ? voiceGateOpen
                    : isVoiceButtonHeld;

                if (!shouldTransmit) continue;

                if (IsLocalPlayerJammed)
                {
                    SetVoiceIndicatorVisible(false);
                    continue;
                }

                if (voiceMode == VoiceMode.VoiceActivation || voiceGateOpen)
                {
                    lastSpeechTime = now;
                    SetVoiceIndicatorVisible(true);
                }

                WalkieTalkie radio = inventory != null ? inventory.GetActiveItem() as WalkieTalkie : null;
                bool isTransmittingRadio = radio != null && radio.CanTransmit();
                if (isTransmittingRadio) radio.NotifyLocalTransmission();

                var packet = new VoicePacket
                {
                    Buffer = voiceInputStream.GetBuffer(),
                    Length = compressedBytesWritten
                };
                SendVoiceServerRpc(packet, isTransmittingRadio, voiceLevel);
            }
        }

        private float GetVoiceLevel(int compressedBytes)
        {
            if (!SteamClient.IsValid || voiceInputStream == null || voiceAnalysisStream == null) return 0f;

            voiceInputStream.Position = 0;
            voiceAnalysisStream.SetLength(0);
            voiceAnalysisStream.Position = 0;

            int uncompressedBytes = SteamUser.DecompressVoice(
                voiceInputStream,
                compressedBytes,
                voiceAnalysisStream);

            return ComputePcmRms(voiceAnalysisStream.GetBuffer(), uncompressedBytes);
        }

        public static float ComputePcmRms(byte[] rawBuffer, int uncompressedBytes)
        {
            if (rawBuffer == null || uncompressedBytes < 2) return 0f;

            int validBytes = Math.Min(uncompressedBytes, rawBuffer.Length) & ~1;
            int sampleCount = validBytes / 2;
            if (sampleCount <= 0) return 0f;

            double sumSquares = 0d;
            for (int i = 0; i < validBytes; i += 2)
            {
                short sample = (short)(rawBuffer[i] | (rawBuffer[i + 1] << 8));
                float normalizedSample = sample * (1f / 32768f);
                sumSquares += normalizedSample * normalizedSample;
            }

            return Mathf.Clamp01(Mathf.Sqrt((float)(sumSquares / sampleCount)));
        }

        // Reliable delivery ensures NGO fragments larger compressed Steam voice packets without OverflowException.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SendVoiceServerRpc(
            VoicePacket packet,
            bool isRadio,
            float voiceLevel,
            RpcParams rpcParams = default)
        {
            if (!IsServer || !IsSpawned) return;
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (packet.Buffer == null || packet.Length <= 0 || packet.Length > MaxVoicePacketBytes) return;

            ulong senderClientId = rpcParams.Receive.SenderClientId;
            if (IsClientJammedServer(senderClientId)) return;

            float safeVoiceLevel = float.IsFinite(voiceLevel) ? Mathf.Clamp01(voiceLevel) : 0f;
            bool isAlive = human == null || !human.isDead.Value;

            if (isAlive && voiceSoundProducer != null && safeVoiceLevel >= voiceNoiseThreshold)
            {
                voiceSoundProducer.RefreshContinuousNoise();
            }

            WalkieTalkie transmittingRadio = isAlive && isRadio ? WalkieTalkie.GetTransmittingRadio(senderClientId) : null;
            isRadio = transmittingRadio != null;
            if (transmittingRadio != null)
            {
                transmittingRadio.RefreshTransmissionServer();
                if (safeVoiceLevel >= voiceNoiseThreshold) transmittingRadio.RefreshNoiseFromVoice();
            }

            ReceiveVoiceClientRpc(packet, isRadio, senderClientId);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void ReceiveVoiceClientRpc(VoicePacket packet, bool isRadio, ulong senderClientId)
        {
            if (!SteamClient.IsValid || packet.Buffer == null || packet.Length <= 0 || packet.Length > packet.Buffer.Length) return;
            if (IsLocalPlayerJammed) return;
            if (NetworkManager.Singleton == null) return;

            bool isMyOwnVoice = senderClientId == NetworkManager.Singleton.LocalClientId;

            // Skip decompressing our own voice completely unless another powered radio exists in the world.
            if (isMyOwnVoice && (!isRadio || !HasOtherPoweredRadio(senderClientId)))
                return;

            float normalizedVolume = isMyOwnVoice ? 1f : VoiceVolumeManager.GetNormalizedVolume(senderClientId);

            // Якщо гравець вимкнув звук цього учасника на 0% — пропускаємо декомпресію (економія CPU)
            if (!isMyOwnVoice && normalizedVolume <= 0.001f) return;

            if (voiceOutputStream == null) voiceOutputStream = new MemoryStream();
            voiceOutputStream.SetLength(0);
            voiceCompressedReceiveStream ??= new MemoryStream();
            voiceCompressedReceiveStream.SetLength(0);
            voiceCompressedReceiveStream.Write(packet.Buffer, 0, packet.Length);
            voiceCompressedReceiveStream.Position = 0;

            int uncompressedWritten = SteamUser.DecompressVoice(voiceCompressedReceiveStream, packet.Length, voiceOutputStream);
            if (uncompressedWritten <= 0) return;

            byte[] rawBuffer = voiceOutputStream.GetBuffer();

            // 1. Просторовий голос від тіла гравця
            if (!isMyOwnVoice && proximityBuffer != null)
            {
                if (proximityAudioSource != null && proximityClip != null &&
                    !proximityAudioSource.isPlaying && proximityAudioSource.isActiveAndEnabled)
                {
                    proximityAudioSource.clip = proximityClip;
                    proximityAudioSource.Play();
                }

                proximityBuffer.WriteData(rawBuffer, uncompressedWritten, normalizedVolume);
            }

            // 2. Трансляція через рації
            if (isRadio)
            {
                foreach (var radio in WalkieTalkie.AllRadios)
                {
                    if (radio == null || !radio.isOn.Value) continue;

                    // Пропускаємо лише ту конкретну рацію, яку тримає сам відправник,
                    // щоб не відтворювати луну власного голосу назад у себе.
                    if (isMyOwnVoice && radio.IsHeldByClient(senderClientId)) continue;

                    radio.WriteVoiceData(senderClientId, rawBuffer, uncompressedWritten, normalizedVolume);
                }
            }
        }

        private static bool HasOtherPoweredRadio(ulong senderClientId)
        {
            foreach (var radio in WalkieTalkie.AllRadios)
            {
                if (radio != null && radio.isOn.Value && !radio.IsHeldByClient(senderClientId))
                    return true;
            }
            return false;
        }

        private void OnAudioRead(float[] data)
        {
            if (proximityBuffer != null)
            {
                proximityBuffer.ReadData(data);
            }
            else
            {
                Array.Clear(data, 0, data.Length);
            }
        }

        private void SetVoiceIndicatorVisible(bool isVisible)
        {
            isVisible = isVisible && IsSpawned && IsOwner;
            if (voiceIndicator != null && voiceIndicator.activeSelf != isVisible)
                voiceIndicator.SetActive(isVisible);
        }

        public override void OnNetworkDespawn()
        {
            ownerSteamId.OnValueChanged -= OnOwnerSteamIdChanged;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;

            if (IsOwner)
            {
                UnbindInput();
                if (settingsFile != null)
                {
                    SettingsFile.OnSettingsChanged -= OnSettingsChanged;
                    settingsFile = null;
                }
                SetRecording(false);
                localJammedUntilTime = 0f;
                currentLocalVoiceLevel = 0f;
                if (activeLocalInstance == this) activeLocalInstance = null;
            }

            VoiceVolumeManager.UnregisterPlayer(OwnerClientId);
            if (IsServer) serverJammedClientsUntil.Remove(OwnerClientId);

            isVoiceButtonHeld = false;
            SetVoiceIndicatorVisible(false);

            if (proximityAudioSource != null)
            {
                proximityAudioSource.Stop();
                proximityAudioSource.clip = null;
            }
            if (proximityClip != null)
            {
                Destroy(proximityClip);
                proximityClip = null;
            }
            proximityBuffer = null;

            DisposeStreams();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            UnbindInput();
            if (settingsFile != null)
            {
                SettingsFile.OnSettingsChanged -= OnSettingsChanged;
                settingsFile = null;
            }
            if (activeLocalInstance == this)
            {
                activeLocalInstance = null;
                currentLocalVoiceLevel = 0f;
            }
            if (proximityClip != null)
            {
                Destroy(proximityClip);
                proximityClip = null;
            }
            DisposeStreams();
            base.OnDestroy();
        }

        private void DisposeStreams()
        {
            voiceInputStream?.Dispose();
            voiceOutputStream?.Dispose();
            voiceAnalysisStream?.Dispose();
            voiceCompressedReceiveStream?.Dispose();
            voiceInputStream = null;
            voiceOutputStream = null;
            voiceAnalysisStream = null;
            voiceCompressedReceiveStream = null;
        }
    }
}
