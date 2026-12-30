using Player.Network;
using Steam;
using Steamworks;
using Steamworks.Data;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Player.UI
{
    public class PlayerCard : MonoBehaviour
    {
        public TMP_Text playerName;
        public RawImage playerImage;
        [System.NonSerialized] public SteamPlayer linkedPlayer;
        [System.NonSerialized] public Lobby currentLobby;

        [SerializeField] private Slider volumeSlider;
        [SerializeField] private GameObject volumeSliderContainer;
        [SerializeField] private GameObject kickButton;

        [HideInInspector] public bool isFoundInLobby;

        private void OnEnable()
        {
            VoiceVolumeManager.OnVolumeChanged += OnVolumeChangedExternally;
            VoiceVolumeManager.OnPlayerRegistered += OnPlayerRegistered;
            InitializeSlider();
            UpdateKickButtonVisibility();
        }

        private void OnDisable()
        {
            VoiceVolumeManager.OnVolumeChanged -= OnVolumeChangedExternally;
            VoiceVolumeManager.OnPlayerRegistered -= OnPlayerRegistered;
        }

        private void OnDestroy()
        {
            if (playerImage != null && playerImage.texture != null)
            {
                Destroy(playerImage.texture);
                playerImage.texture = null;
            }
        }

        public void Setup(SteamPlayer player, Lobby? lobby = null)
        {
            linkedPlayer = player;
            if (lobby.HasValue)
            {
                currentLobby = lobby.Value;
            }
            if (playerName != null)
            {
                playerName.text = player.playerName;
            }
            if (playerImage != null && player.playerImage.HasValue)
            {
                if (playerImage.texture == null)
                {
                    var img = player.playerImage.Value;
                    playerImage.texture = ImageFromBytes((int)img.Width, (int)img.Height, img.Data);
                }
            }
            InitializeSlider();
            UpdateKickButtonVisibility();
        }

        private void UpdateKickButtonVisibility()
        {
            if (kickButton == null) return;
            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;
            bool isLocalPlayer = linkedPlayer != null && SteamClient.IsValid && linkedPlayer.playerSteamId == SteamClient.SteamId;
            bool ownsLobby = !SteamClient.IsValid ||
                (SteamManager.Instance != null && SteamManager.Instance.CurrentLobby.HasValue &&
                 SteamManager.Instance.CurrentLobby.Value.IsOwnedBy(SteamClient.SteamId));
            kickButton.SetActive(linkedPlayer != null && isHost && ownsLobby && !isLocalPlayer);
        }

        private void InitializeSlider()
        {
            if (volumeSlider == null || linkedPlayer == null) return;

            bool isLocalPlayer = SteamClient.IsValid && linkedPlayer.playerSteamId == SteamClient.SteamId;

            // Слайдер власного гравця прихований — немає сенсу регулювати власний голос
            if (volumeSliderContainer != null)
                volumeSliderContainer.SetActive(!isLocalPlayer);

            if (isLocalPlayer) return;

            volumeSlider.minValue = 0f;
            volumeSlider.maxValue = VoiceVolumeManager.MAX_VOLUME;
            volumeSlider.SetValueWithoutNotify(VoiceVolumeManager.GetVolumeBySteamId(linkedPlayer.playerSteamId));
        }

        private void OnPlayerRegistered(ulong clientId, SteamId steamId)
        {
            if (linkedPlayer == null || volumeSlider == null || linkedPlayer.playerSteamId != steamId) return;

            float current = VoiceVolumeManager.GetVolumeBySteamId(steamId);
            if (!Mathf.Approximately(volumeSlider.value, current))
                volumeSlider.SetValueWithoutNotify(current);
        }

        /// <summary>
        /// Викликається з UnityEvent слайдера при зміні значення користувачем.
        /// </summary>
        public void OnVolumeSliderChanged(float value)
        {
            if (linkedPlayer == null) return;
            VoiceVolumeManager.SetVolumeBySteamId(linkedPlayer.playerSteamId, value);
        }

        /// <summary>
        /// Оновлює слайдер, якщо гучність змінилась ззовні (наприклад, після реєстрації VoiceChat).
        /// </summary>
        private void OnVolumeChangedExternally(ulong clientId, float volume)
        {
            // Якщо нас не стосується ця подія — ігноруємо
            if (linkedPlayer == null || volumeSlider == null) return;
            if (!VoiceVolumeManager.IsRegistered(linkedPlayer.playerSteamId)) return;

            // Оновлюємо слайдер тільки якщо значення відрізняється (щоб не зациклитись)
            float current = VoiceVolumeManager.GetVolumeBySteamId(linkedPlayer.playerSteamId);
            if (!Mathf.Approximately(volumeSlider.value, current))
                volumeSlider.SetValueWithoutNotify(current);
        }

        public void KickButton()
        {
            if (linkedPlayer == null || SteamManager.Instance == null) return;
            if (SteamClient.IsValid && linkedPlayer.playerSteamId == SteamClient.SteamId) return;
            if (SteamManager.Instance.TryKickPlayer(linkedPlayer.playerSteamId))
            {
                Debug.Log($"[PlayerCard] Kicked player: {linkedPlayer.playerName} ({linkedPlayer.playerSteamId})");
            }
        }

        public static Texture2D ImageFromBytes(int width, int height, byte[] data)
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.LoadRawTextureData(data);
            texture.Apply();
            return texture;
        }
    }
}
