using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace Player.Network
{
    public static class VoiceVolumeManager
    {
        // Словник: ClientId гравця -> Множник гучності (від 0.0f до 10.0f, де 5.0f = 100%)
        private static readonly Dictionary<ulong, float> playerVolumes = new();
        // Збережені гучності за SteamId, щоб повзунок працював навіть до завершення синхронізації маппінгу
        private static readonly Dictionary<SteamId, float> steamVolumes = new();

        // Маппінг SteamId <-> NGO ClientId, заповнюється при OnNetworkSpawn кожного VoiceChat
        private static readonly Dictionary<SteamId, ulong> steamToClient = new();
        private static readonly Dictionary<ulong, SteamId> clientToSteam = new();

        // Подія зміни гучності (на випадок, якщо треба оновити UI)
        public static event Action<ulong, float> OnVolumeChanged;

        // Подія реєстрації гравця
        public static event Action<ulong, SteamId> OnPlayerRegistered;

        // Подія відключення гравця
        public static event Action<ulong, SteamId> OnPlayerUnregistered;

        public const float DEFAULT_VOLUME = 5.0f;
        public const float MAX_VOLUME = 10.0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            ResetAll();
            OnVolumeChanged = null;
            OnPlayerRegistered = null;
            OnPlayerUnregistered = null;
        }

        /// <summary>
        /// Реєструє зв'язок між NGO ClientId та SteamId гравця.
        /// Викликати з VoiceChat при OnNetworkSpawn або оновленні ownerSteamId.
        /// </summary>
        public static void RegisterPlayer(ulong clientId, SteamId steamId)
        {
            if (steamId.Value == 0) return;

            if (clientToSteam.TryGetValue(clientId, out SteamId previousSteam) && previousSteam != steamId)
            {
                steamToClient.Remove(previousSteam);
            }
            if (steamToClient.TryGetValue(steamId, out ulong previousClient) && previousClient != clientId)
            {
                clientToSteam.Remove(previousClient);
            }

            steamToClient[steamId] = clientId;
            clientToSteam[clientId] = steamId;

            if (steamVolumes.TryGetValue(steamId, out float pendingVolume))
            {
                playerVolumes[clientId] = pendingVolume;
                OnVolumeChanged?.Invoke(clientId, pendingVolume);
            }
            else if (playerVolumes.TryGetValue(clientId, out float existingVolume))
            {
                steamVolumes[steamId] = existingVolume;
            }

            OnPlayerRegistered?.Invoke(clientId, steamId);
        }

        /// <summary>
        /// Знімає реєстрацію гравця при відключенні.
        /// </summary>
        public static void UnregisterPlayer(ulong clientId)
        {
            if (clientToSteam.TryGetValue(clientId, out SteamId steamId))
            {
                steamToClient.Remove(steamId);
                clientToSteam.Remove(clientId);
                playerVolumes.Remove(clientId);
                steamVolumes.Remove(steamId);
                OnPlayerUnregistered?.Invoke(clientId, steamId);
            }
            else
            {
                clientToSteam.Remove(clientId);
                playerVolumes.Remove(clientId);
            }
        }

        /// <summary>
        /// Отримати SteamId гравця за NGO ClientId.
        /// </summary>
        public static bool TryGetSteamId(ulong clientId, out SteamId steamId)
        {
            return clientToSteam.TryGetValue(clientId, out steamId);
        }

        /// <summary>
        /// Отримати NGO ClientId гравця за SteamId.
        /// </summary>
        public static bool TryGetClientId(SteamId steamId, out ulong clientId)
        {
            return steamToClient.TryGetValue(steamId, out clientId);
        }

        /// <summary>
        /// Встановити гучність через NGO ClientId.
        /// </summary>
        public static void SetVolume(ulong clientId, float volume)
        {
            volume = Mathf.Clamp(volume, 0.0f, MAX_VOLUME);
            playerVolumes[clientId] = volume;
            if (clientToSteam.TryGetValue(clientId, out SteamId steamId))
            {
                steamVolumes[steamId] = volume;
            }
            OnVolumeChanged?.Invoke(clientId, volume);
        }

        /// <summary>
        /// Встановити гучність через SteamId (зручно для PlayerCard).
        /// Працює навіть якщо маппінг ClientId ще не синхронізувався.
        /// </summary>
        public static void SetVolumeBySteamId(SteamId steamId, float volume)
        {
            if (steamId.Value == 0) return;

            volume = Mathf.Clamp(volume, 0.0f, MAX_VOLUME);
            steamVolumes[steamId] = volume;

            if (steamToClient.TryGetValue(steamId, out ulong clientId))
            {
                playerVolumes[clientId] = volume;
                OnVolumeChanged?.Invoke(clientId, volume);
            }
        }

        /// <summary>
        /// Отримати поточний множник гучності гравця в шкалі слайдера (0..10, де 5 = 100%).
        /// </summary>
        public static float GetVolume(ulong clientId)
        {
            return playerVolumes.TryGetValue(clientId, out float volume) ? volume : DEFAULT_VOLUME;
        }

        /// <summary>
        /// Отримати нормалізований множник гучності гравця (0.0 = mute, 1.0 = 100%, 2.0 = 200%).
        /// </summary>
        public static float GetNormalizedVolume(ulong clientId)
        {
            return GetVolume(clientId) / DEFAULT_VOLUME;
        }

        /// <summary>
        /// Отримати поточний множник гучності гравця за SteamId.
        /// </summary>
        public static float GetVolumeBySteamId(SteamId steamId)
        {
            if (steamToClient.TryGetValue(steamId, out ulong clientId) &&
                playerVolumes.TryGetValue(clientId, out float volume))
            {
                return volume;
            }

            return steamVolumes.TryGetValue(steamId, out float cachedVolume) ? cachedVolume : DEFAULT_VOLUME;
        }

        /// <summary>
        /// Перевіряє, чи зареєстрований гравець з таким SteamId.
        /// </summary>
        public static bool IsRegistered(SteamId steamId) => steamToClient.ContainsKey(steamId);

        /// <summary>
        /// Скинути всі налаштування гучності (наприклад, при виході з лобі).
        /// </summary>
        public static void ResetAll()
        {
            playerVolumes.Clear();
            steamVolumes.Clear();
            steamToClient.Clear();
            clientToSteam.Clear();
        }
    }
}
