using System;
using System.Text;
using Steamworks;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Player
{
    /// <summary>
    /// Replicates each player's server-assigned suit color slot and display name,
    /// applies the matching shared suit material, and drives the overhead nameplate.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerAppearance : NetworkBehaviour
    {
        [Serializable]
        public struct PlayerColorOption
        {
            public Material suitMaterial;
            public Color nameplateColor;
        }

        private const int MaxDisplayNameCharacters = 24;

        private static readonly PlayerColorAllocator ServerAllocator = new();

        [Header("Team Suit Variants")]
        [SerializeField] private PlayerColorOption[] colorOptions = Array.Empty<PlayerColorOption>();
        [SerializeField] private Renderer[] suitRenderers = Array.Empty<Renderer>();

        [Header("Overhead Nameplate")]
        [SerializeField] private PlayerNameplate nameplate;
        [SerializeField] private Human human;

        private CaptureTransformationController captureTransformation;

        private readonly NetworkVariable<byte> colorIndex = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> displayName = new(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public byte ColorIndex => colorIndex.Value;
        public string DisplayName => displayName.Value.ToString();
        public Color CurrentNameplateColor => GetColorOption(colorIndex.Value).nameplateColor;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetServerAllocator()
        {
            ServerAllocator.Reset();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                if (NetworkManager != null)
                {
                    ServerAllocator.PruneDisconnected(NetworkManager.ConnectedClientsIds);
                }

                int slotCount = colorOptions != null && colorOptions.Length > 0 ? colorOptions.Length : 1;
                byte assignedSlot = ServerAllocator.Acquire(OwnerClientId, slotCount);
                colorIndex.Value = assignedSlot;

                string initialName = IsOwner ? ResolveLocalSteamName() : string.Empty;
                if (string.IsNullOrEmpty(initialName))
                {
                    initialName = BuildFallbackName(assignedSlot);
                }

                displayName.Value = ToFixedName(initialName);
            }

            colorIndex.OnValueChanged += HandleColorIndexChanged;
            displayName.OnValueChanged += HandleDisplayNameChanged;
            if (human != null)
            {
                human.isDead.OnValueChanged += HandleDeathStateChanged;
                captureTransformation = human.CaptureTransformation;
                if (captureTransformation != null)
                {
                    captureTransformation.MaterialsRestored += HandleCaptureMaterialsRestored;
                }
            }

            ApplyColor(colorIndex.Value);
            RefreshNameplate();

            if (IsOwner && !IsServer)
            {
                string localSteamName = ResolveLocalSteamName();
                if (!string.IsNullOrEmpty(localSteamName))
                {
                    SubmitDisplayNameServerRpc(ToFixedName(localSteamName));
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            colorIndex.OnValueChanged -= HandleColorIndexChanged;
            displayName.OnValueChanged -= HandleDisplayNameChanged;
            if (human != null)
            {
                human.isDead.OnValueChanged -= HandleDeathStateChanged;
            }

            if (captureTransformation != null)
            {
                captureTransformation.MaterialsRestored -= HandleCaptureMaterialsRestored;
                captureTransformation = null;
            }

            if (IsServer)
            {
                ServerAllocator.Release(OwnerClientId);
            }

            nameplate?.SetAllowedVisible(false);
            base.OnNetworkDespawn();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SubmitDisplayNameServerRpc(FixedString64Bytes requestedName, RpcParams rpcParams = default)
        {
            if (!IsSpawned || rpcParams.Receive.SenderClientId != OwnerClientId) return;

            string sanitized = SanitizeDisplayName(requestedName.ToString());
            if (string.IsNullOrEmpty(sanitized)) return;

            displayName.Value = ToFixedName(sanitized);
        }

        private void HandleColorIndexChanged(byte previous, byte current)
        {
            ApplyColor(current);
            RefreshNameplate();
        }

        private void HandleDisplayNameChanged(FixedString64Bytes previous, FixedString64Bytes current)
        {
            RefreshNameplate();
        }

        private void HandleDeathStateChanged(bool previous, bool isDead)
        {
            RefreshNameplate();
        }

        private void HandleCaptureMaterialsRestored()
        {
            if (!IsSpawned) return;
            ApplyColor(colorIndex.Value);
        }

        private void ApplyColor(byte slot)
        {
            PlayerColorOption option = GetColorOption(slot);
            bool canApplySuitMaterials = captureTransformation == null || !captureTransformation.IsReplacingMaterials;
            if (canApplySuitMaterials && option.suitMaterial != null && suitRenderers != null)
            {
                for (int i = 0; i < suitRenderers.Length; i++)
                {
                    if (suitRenderers[i] != null)
                    {
                        suitRenderers[i].sharedMaterial = option.suitMaterial;
                    }
                }
            }

            if (nameplate != null)
            {
                nameplate.SetColor(option.nameplateColor);
            }
        }

        private void RefreshNameplate()
        {
            if (nameplate == null) return;

            string currentName = displayName.Value.ToString();
            if (string.IsNullOrEmpty(currentName))
            {
                currentName = BuildFallbackName(colorIndex.Value);
            }

            nameplate.SetText(currentName);
            nameplate.SetColor(GetColorOption(colorIndex.Value).nameplateColor);

            bool isDead = human != null && human.isDead.Value;
            bool shouldShow = IsSpawned && !IsOwner && !isDead;
            nameplate.SetAllowedVisible(shouldShow);
        }

        private PlayerColorOption GetColorOption(byte slot)
        {
            if (colorOptions == null || colorOptions.Length == 0)
            {
                return new PlayerColorOption
                {
                    suitMaterial = null,
                    nameplateColor = Color.white
                };
            }

            int clampedIndex = slot % colorOptions.Length;
            PlayerColorOption option = colorOptions[clampedIndex];
            if (option.nameplateColor.a <= 0.01f)
            {
                option.nameplateColor = Color.white;
            }

            return option;
        }

        private static string ResolveLocalSteamName()
        {
            if (!SteamClient.IsValid) return string.Empty;

            try
            {
                return SanitizeDisplayName(SteamClient.Name);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string BuildFallbackName(byte slot)
        {
            return $"Player {slot + 1}";
        }

        private static FixedString64Bytes ToFixedName(string value)
        {
            FixedString64Bytes fixedName = default;
            if (string.IsNullOrEmpty(value)) return fixedName;

            // Append char-by-char so multi-byte UTF-8 nicknames never overflow FixedString64Bytes.
            for (int i = 0; i < value.Length; i++)
            {
                if (fixedName.Append(value[i]) != FormatError.None)
                {
                    break;
                }
            }

            return fixedName;
        }

        public static string SanitizeDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            StringBuilder sb = new(Mathf.Min(raw.Length, MaxDisplayNameCharacters));
            bool lastWasSpace = true;

            for (int i = 0; i < raw.Length && sb.Length < MaxDisplayNameCharacters; i++)
            {
                char c = raw[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!lastWasSpace)
                    {
                        sb.Append(' ');
                        lastWasSpace = true;
                    }
                    continue;
                }

                if (char.IsControl(c)) continue;

                sb.Append(c);
                lastWasSpace = false;
            }

            return sb.ToString().TrimEnd();
        }
    }
}
