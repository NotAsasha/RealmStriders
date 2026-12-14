using System;
using System.Collections.Generic;
using System.IO;
using Steamworks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Player.Movement;
using Player.Equipment;
using Enemy;
using FileSystem.Scripts;

namespace Player.Network
{
    public class VoiceChat : NetworkBehaviour
    {
        [Header("Audio Settings")]
        [Tooltip("3D AudioSource на голові персонажа (живий голос гравця поруч)")]
        [SerializeField] private AudioSource proximityAudioSource;

        [Header("Enemy Hearing")]
        [SerializeField] private SoundProducer voiceSoundProducer;
        [SerializeField, Range(0f, 1f)] private float voiceNoiseThreshold = 0.04f;

        [Header("Local HUD")]
        [SerializeField] private GameObject voiceIndicator;

        private static readonly Dictionary<ulong, float> serverJammedClientsUntil = new();
        private static float localJammedUntilTime;

        public static bool IsLocalPlayerJammed => Time.unscaledTime < localJammedUntilTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVoiceJamState()
        {
            serverJammedClientsUntil.Clear();
            localJammedUntilTime = 0f;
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
            private static byte[] sharedReceiveBuffer = new byte[32768];
            public byte[] Buffer;
            public int Length;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                if (!serializer.IsReader && (Buffer == null || Length <= 0 || Length > Buffer.Length))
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
                    if (Length > reader.Length - reader.Position)
                    {
                        Buffer = null;
                        reader.ReadBytesSafe(ref sharedReceiveBuffer, Length);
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
        private VoiceMode voiceMode = VoiceMode.ButtonHold;
        private bool isVoiceButtonHeld;
        private bool isRecording;
        private float lastSpeechTime;

        public override void OnNetworkSpawn()
        {
            if (!IsClient) return;
            inventory = GetComponentInParent<Inventory>();
            SetVoiceIndicatorVisible(false);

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
            else
            {
                sampleRate = 24000;
            }

            if (sampleRate <= 0) sampleRate = 24000;

            voiceInputStream = new MemoryStream();
            voiceOutputStream = new MemoryStream();
            voiceAnalysisStream = new MemoryStream();
            voiceCompressedReceiveStream = new MemoryStream();

            if (!IsOwner)
            {
                // Створюємо буфер із пре-буферизацією ~80 мс
                proximityBuffer = new VoiceAudioBuffer(sampleRate, bufferSeconds: 2.5f, prebufferSeconds: 0.08f);
                SetupProximityAudio();
            }
            else
            {
                BindInput();
                LoadVoiceMode();

                // Реєструємо маппінг SteamId ↔ NGO ClientId на всіх клієнтах
                ulong steamId = 0;
                if (SteamClient.IsValid)
                {
                    try { steamId = (ulong)SteamClient.SteamId; } catch { }
                }
                RegisterSteamIdServerRpc(steamId);
            }
        }

        [Rpc(SendTo.Server)]
        private void RegisterSteamIdServerRpc(ulong steamId, RpcParams rpcParams = default)
        {
            BroadcastSteamIdClientRpc(rpcParams.Receive.SenderClientId, steamId);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastSteamIdClientRpc(ulong clientId, ulong steamId)
        {
            VoiceVolumeManager.RegisterPlayer(clientId, steamId);
        }

        private void SetupProximityAudio()
        {
            if (proximityAudioSource != null)
            {
                proximityClip = AudioClip.Create("Voice_Proximity", sampleRate, 1, sampleRate, true, OnAudioRead);
                proximityAudioSource.clip = proximityClip;
                proximityAudioSource.Play();
            }
        }

        private void BindInput()
        {
            if (PlayerMovement.Instance != null && PlayerMovement.Instance.controls != null)
            {
                var voiceAction = PlayerMovement.Instance.controls.Gameplay.Voice;
                voiceAction.started += OnVoiceStarted;
                voiceAction.canceled += OnVoiceCanceled;
            }
        }

        private void OnVoiceStarted(InputAction.CallbackContext ctx)
        {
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
            if (!IsSpawned || !IsOwner) return;

            if (settingsFile == null)
                LoadVoiceMode();

            if (!Application.isFocused)
            {
                SetRecording(false);
                SetVoiceIndicatorVisible(false);
                return;
            }

            UpdateRecordingState();
            ListenForVoice();

            if (Time.unscaledTime - lastSpeechTime > 0.15f)
                SetVoiceIndicatorVisible(false);
        }

        private void LoadVoiceMode()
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

            voiceMode = settingsFile.save.voiceMode;
            UpdateRecordingState();
        }

        private void OnSettingsChanged()
        {
            if (settingsFile == null) return;

            voiceMode = settingsFile.save.voiceMode;
            UpdateRecordingState();
        }

        private void UpdateRecordingState()
        {
            if (!IsSpawned || !IsOwner) return;

            bool shouldRecord = Application.isFocused &&
                                (voiceMode == VoiceMode.VoiceActivation || isVoiceButtonHeld);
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
            if (!Application.isFocused || !SteamClient.IsValid) return;

            // Вичитуємо всі накопичені аудіо-пакети зі Steam
            while (SteamUser.HasVoiceData)
            {
                voiceInputStream.SetLength(0);
                int compressedBytesWritten = SteamUser.ReadVoiceData(voiceInputStream);

                if (compressedBytesWritten > 0)
                {
                    float voiceLevel = GetVoiceLevel(compressedBytesWritten);
                    bool isSpeaking = voiceLevel >= voiceNoiseThreshold;
                    if (isSpeaking)
                    {
                        lastSpeechTime = Time.unscaledTime;
                        SetVoiceIndicatorVisible(true);
                    }

                    if (voiceMode == VoiceMode.VoiceActivation && !isSpeaking)
                        continue;

                    if (IsLocalPlayerJammed)
                    {
                        SetVoiceIndicatorVisible(false);
                        continue;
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
        }

        private float GetVoiceLevel(int compressedBytes)
        {
            if (!SteamClient.IsValid) return 0f;

            voiceInputStream.Position = 0;
            voiceAnalysisStream.SetLength(0);
            voiceAnalysisStream.Position = 0;

            int uncompressedBytes = SteamUser.DecompressVoice(
                voiceInputStream,
                compressedBytes,
                voiceAnalysisStream);

            if (uncompressedBytes < 2) return 0f;

            byte[] rawBuffer = voiceAnalysisStream.GetBuffer();
            int sampleCount = uncompressedBytes / 2;
            double sumSquares = 0d;

            for (int i = 0; i < sampleCount; i++)
            {
                short sample = (short)(rawBuffer[i * 2] | (rawBuffer[i * 2 + 1] << 8));
                float normalizedSample = sample / 32768f;
                sumSquares += normalizedSample * normalizedSample;
            }

            return Mathf.Clamp01(Mathf.Sqrt((float)(sumSquares / sampleCount)));
        }

        // Прибрали Delivery = RpcDelivery.Unreliable! Тепер Netcode сам фрагментує будь-які розміри без OverflowException
        [Rpc(SendTo.Server)]
        private void SendVoiceServerRpc(
            VoicePacket packet,
            bool isRadio,
            float voiceLevel,
            RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

            ulong senderClientId = rpcParams.Receive.SenderClientId;
            if (IsClientJammedServer(senderClientId)) return;

            if (voiceSoundProducer != null && voiceLevel >= voiceNoiseThreshold)
            {
                voiceSoundProducer.RefreshContinuousNoise();
            }

            WalkieTalkie transmittingRadio = isRadio ? WalkieTalkie.GetTransmittingRadio(senderClientId) : null;
            isRadio = transmittingRadio != null;
            if (transmittingRadio != null)
            {
                transmittingRadio.RefreshTransmissionServer();
                if (voiceLevel >= voiceNoiseThreshold) transmittingRadio.RefreshNoiseFromVoice();
            }

            ReceiveVoiceClientRpc(packet, isRadio, senderClientId);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ReceiveVoiceClientRpc(VoicePacket packet, bool isRadio, ulong senderClientId)
        {
            if (!SteamClient.IsValid || packet.Buffer == null || packet.Length <= 0 || packet.Length > packet.Buffer.Length) return;
            if (IsLocalPlayerJammed) return;

            bool isMyOwnVoice = (senderClientId == NetworkManager.Singleton.LocalClientId);

            // Отримуємо налаштовану користувачем гучність для цього конкретного гравця
            float playerVolume = VoiceVolumeManager.GetVolume(senderClientId);

            // Якщо гравець вимкнув звук цього учасника на 0% — пропускаємо декомпресію (економія CPU)
            if (!isMyOwnVoice && playerVolume <= 0.001f) return;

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
                proximityBuffer.WriteData(rawBuffer, uncompressedWritten, playerVolume);
            }

            // 2. Трансляція через рації
            if (isRadio)
            {
                foreach (var radio in WalkieTalkie.AllRadios)
                {
                    if (radio == null || !radio.isOn.Value) continue;

                    // Пропускаємо лише ту конкретну рацію, яку тримає сам відправник,
                    // щоб не відтворювати луну власного голосу назад у себе.
                    // Не можна використовувати radio.IsOwner — він вказує на NetworkObject-власника
                    // (сервер/хост), а не на гравця, що тримає рацію, через що хост
                    // некоректно пропускав би запис у всі рації.
                    if (isMyOwnVoice && radio.IsHeldByClient(senderClientId)) continue;

                    radio.WriteVoiceData(rawBuffer, uncompressedWritten, playerVolume);
                }
            }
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
            if (IsOwner && PlayerMovement.Instance != null && PlayerMovement.Instance.controls != null)
            {
                var voiceAction = PlayerMovement.Instance.controls.Gameplay.Voice;
                voiceAction.started -= OnVoiceStarted;
                voiceAction.canceled -= OnVoiceCanceled;
            }

            VoiceVolumeManager.UnregisterPlayer(OwnerClientId);

            if (IsOwner && settingsFile != null)
                SettingsFile.OnSettingsChanged -= OnSettingsChanged;

            if (IsOwner)
            {
                SetRecording(false);
                localJammedUntilTime = 0f;
            }
            if (IsServer) serverJammedClientsUntil.Remove(OwnerClientId);
            isVoiceButtonHeld = false;
            SetVoiceIndicatorVisible(false);
            if (proximityAudioSource != null)
            {
                proximityAudioSource.Stop();
                proximityAudioSource.clip = null;
            }
            if (proximityClip != null) Destroy(proximityClip);
            proximityClip = null;
            proximityBuffer = null;
            voiceInputStream?.Dispose();
            voiceOutputStream?.Dispose();
            voiceAnalysisStream?.Dispose();
            voiceCompressedReceiveStream?.Dispose();
            voiceInputStream = null;
            voiceOutputStream = null;
            voiceAnalysisStream = null;
            voiceCompressedReceiveStream = null;
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            voiceInputStream?.Dispose();
            voiceOutputStream?.Dispose();
            voiceAnalysisStream?.Dispose();
            voiceCompressedReceiveStream?.Dispose();
            base.OnDestroy();
        }
    }
}
