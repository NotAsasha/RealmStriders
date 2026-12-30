using System;
using Game.UI;
using TMPro;
using UnityEngine;

namespace Base.Bestiary
{
    /// <summary>
    /// Controls a single Win95 catalog card in the Bestiary grid (discovered vs locked "???").
    /// </summary>
    public sealed class BestiaryCardView : MonoBehaviour
    {
        private static readonly Color DiscoveredCardBg = new(0.961f, 0.961f, 0.961f, 1f);
        private static readonly Color UndiscoveredCardBg = new(0.675f, 0.690f, 0.710f, 1f);
        private static readonly Color DiscoveredTitleColor = new(0f, 0f, 0f, 1f);
        private static readonly Color UndiscoveredTitleColor = new(0.18f, 0.20f, 0.23f, 1f);
        private static readonly Color DiscoveredRoleColor = new(0.24f, 0.27f, 0.31f, 1f);
        private static readonly Color UndiscoveredRoleColor = new(0.25f, 0.28f, 0.32f, 1f);
        private static readonly Color DiscoveredBadgeBg = new(0.753f, 0.765f, 0.780f, 1f);
        private static readonly Color UndiscoveredBadgeBg = new(0.610f, 0.624f, 0.645f, 1f);
        private static readonly Color FilledStarColor = new(0.96f, 0.72f, 0.10f, 1f);
        private static readonly Color EmptyStarColor = new(0.48f, 0.50f, 0.54f, 0.85f);
        private static readonly Color LockedStarColor = new(0.32f, 0.34f, 0.38f, 0.70f);

        [SerializeField] private UnityEngine.UI.Button cardButton;
        [SerializeField] private UnityEngine.UI.Image cardBackground;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text roleText;
        [SerializeField] private UnityEngine.UI.Image[] starImages = Array.Empty<UnityEngine.UI.Image>();
        [SerializeField] private UnityEngine.UI.Image actionBadgeBackground;
        [SerializeField] private TMP_Text actionBadgeText;
        [SerializeField] private UIControlSound controlSound;

        private int entryIndex = -1;
        private bool isDiscovered;
        private Action<int> clickHandler;

        private void Awake()
        {
            if (cardButton != null)
            {
                cardButton.onClick.AddListener(HandleClicked);
            }
        }

        private void OnDestroy()
        {
            if (cardButton != null)
            {
                cardButton.onClick.RemoveListener(HandleClicked);
            }
        }

        public void Bind(
            int index,
            BestiaryEntryData entry,
            bool discovered,
            Sprite filledStar,
            Sprite emptyStar,
            Action<int> onClicked)
        {
            entryIndex = index;
            isDiscovered = discovered;
            clickHandler = onClicked;

            if (cardButton != null)
            {
                cardButton.interactable = discovered && entry != null;
            }

            if (cardBackground != null)
            {
                cardBackground.color = discovered ? DiscoveredCardBg : UndiscoveredCardBg;
            }

            if (nameText != null)
            {
                nameText.text = discovered && entry != null ? entry.displayName : "???";
                nameText.color = discovered ? DiscoveredTitleColor : UndiscoveredTitleColor;
            }

            if (roleText != null)
            {
                roleText.text = discovered && entry != null ? entry.roleTag : "UNDISCOVERED";
                roleText.color = discovered ? DiscoveredRoleColor : UndiscoveredRoleColor;
            }

            if (actionBadgeBackground != null)
            {
                actionBadgeBackground.color = discovered ? DiscoveredBadgeBg : UndiscoveredBadgeBg;
            }

            if (actionBadgeText != null)
            {
                actionBadgeText.text = discovered ? "OPEN" : "LOCKED";
                actionBadgeText.color = discovered ? DiscoveredTitleColor : UndiscoveredTitleColor;
            }

            int danger = discovered && entry != null ? Mathf.Clamp(entry.dangerStars, 0, starImages.Length) : 0;
            for (int i = 0; i < starImages.Length; i++)
            {
                UnityEngine.UI.Image star = starImages[i];
                if (star == null) continue;

                bool filled = discovered && i < danger;
                star.sprite = filled ? filledStar : emptyStar;
                star.color = !discovered
                    ? LockedStarColor
                    : (filled ? FilledStarColor : EmptyStarColor);
            }
        }

        private void HandleClicked()
        {
            if (!isDiscovered || entryIndex < 0) return;
            if (controlSound != null) controlSound.PlayClick();
            else UIAudio.PlayClick();
            clickHandler?.Invoke(entryIndex);
        }
    }
}
