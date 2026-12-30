using System;
using System.Collections;
using Enemy;
using Game.UI;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace Base.Bestiary
{
    /// <summary>
    /// Controls the Base Bestiary terminal UI in classic Windows 95 style matching Shop.
    /// Reads replicated team discoveries from GameManager and displays a catalog grid plus
    /// split dossier pages (left: star difficulty & traits, right: rotating 3D enemy model).
    /// </summary>
    public sealed class BestiaryTerminal : NetworkBehaviour
    {
        private static readonly Color FilledStarColor = new(0.96f, 0.72f, 0.10f, 1f);
        private static readonly Color EmptyStarColor = new(0.55f, 0.57f, 0.60f, 0.75f);

        [Header("Data & Preview")]
        [SerializeField] private BestiaryCatalog catalog;
        [SerializeField] private BestiaryModelPreview modelPreview;
        [SerializeField] private Sprite filledStarSprite;
        [SerializeField] private Sprite emptyStarSprite;

        [Header("Header & Status")]
        [SerializeField] private TMP_Text discoveryCounterText;
        [SerializeField] private TMP_Text statusBarText;

        [Header("Catalog Page")]
        [SerializeField] private GameObject catalogPage;
        [SerializeField] private BestiaryCardView[] cardViews = Array.Empty<BestiaryCardView>();

        [Header("Detail Page")]
        [SerializeField] private GameObject detailPage;
        [SerializeField] private TMP_Text detailNameText;
        [SerializeField] private TMP_Text detailClassificationText;
        [SerializeField] private TMP_Text detailDangerText;
        [SerializeField] private UnityEngine.UI.Image[] detailStarImages = Array.Empty<UnityEngine.UI.Image>();
        [SerializeField] private TMP_Text detailBehaviorText;
        [SerializeField] private TMP_Text detailStruggleText;
        [SerializeField] private TMP_Text detailCounterplayText;
        [SerializeField] private TMP_Text detailCageTraitText;
        [SerializeField] private TMP_Text detailHabitatText;
        [SerializeField] private UnityEngine.UI.RawImage detailPreviewImage;
        [SerializeField] private TMP_Text specimenCaptionText;
        [SerializeField] private UnityEngine.UI.Button backButton;
        [SerializeField] private UnityEngine.UI.Button prevButton;
        [SerializeField] private UnityEngine.UI.Button nextButton;
        [SerializeField] private UIControlSound backControlSound;
        [SerializeField] private UIControlSound prevControlSound;
        [SerializeField] private UIControlSound nextControlSound;

        private GameManager boundGameManager;
        private Coroutine bindRoutine;
        private uint currentDiscoveredMask;
        private int selectedEntryIndex = -1;

        public bool IsDetailOpen => detailPage != null && detailPage.activeSelf && selectedEntryIndex >= 0;
        public int SelectedEntryIndex => selectedEntryIndex;
        public uint CurrentDiscoveredMask => currentDiscoveredMask;

        private void Awake()
        {
            if (backButton != null) backButton.onClick.AddListener(HandleBackClicked);
            if (prevButton != null) prevButton.onClick.AddListener(HandlePrevClicked);
            if (nextButton != null) nextButton.onClick.AddListener(HandleNextClicked);

            ShowCatalog();
            RefreshFromMask(0u);
        }

        public override void OnDestroy()
        {
            if (backButton != null) backButton.onClick.RemoveListener(HandleBackClicked);
            if (prevButton != null) prevButton.onClick.RemoveListener(HandlePrevClicked);
            if (nextButton != null) nextButton.onClick.RemoveListener(HandleNextClicked);
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (GameManager.Instance != null)
            {
                BindGameManager(GameManager.Instance);
            }
            else
            {
                BindGameManager(null);
                bindRoutine = StartCoroutine(WaitForGameManagerAndBind());
            }
        }

        public override void OnNetworkDespawn()
        {
            if (bindRoutine != null)
            {
                StopCoroutine(bindRoutine);
                bindRoutine = null;
            }

            BindGameManager(null);
            if (modelPreview != null) modelPreview.Hide(detailPreviewImage);
            base.OnNetworkDespawn();
        }

        private void OnDisable()
        {
            if (modelPreview != null) modelPreview.Hide(detailPreviewImage);
        }

        private void BindGameManager(GameManager manager)
        {
            if (boundGameManager != null && boundGameManager != manager)
            {
                boundGameManager.discoveredEnemiesMask.OnValueChanged -= OnDiscoveredMaskChanged;
            }

            boundGameManager = manager;
            if (boundGameManager != null)
            {
                boundGameManager.discoveredEnemiesMask.OnValueChanged -= OnDiscoveredMaskChanged;
                boundGameManager.discoveredEnemiesMask.OnValueChanged += OnDiscoveredMaskChanged;
                RefreshFromMask(boundGameManager.discoveredEnemiesMask.Value);
            }
            else
            {
                RefreshFromMask(0u);
            }
        }

        private IEnumerator WaitForGameManagerAndBind()
        {
            while (GameManager.Instance == null)
            {
                if (!IsSpawned)
                {
                    bindRoutine = null;
                    yield break;
                }
                yield return null;
            }

            bindRoutine = null;
            if (IsSpawned) BindGameManager(GameManager.Instance);
        }

        private void OnDiscoveredMaskChanged(uint previousMask, uint newMask)
        {
            RefreshFromMask(newMask);
        }

        public void RefreshFromMask(uint discoveredMask)
        {
            currentDiscoveredMask = discoveredMask;

            int totalCount = catalog != null ? catalog.Count : BestiaryProgression.TotalEnemyCount;
            int discoveredCount = 0;

            for (int i = 0; i < cardViews.Length; i++)
            {
                BestiaryCardView card = cardViews[i];
                if (card == null) continue;

                BestiaryEntryData entry = catalog != null ? catalog.GetByIndex(i) : null;
                if (entry == null)
                {
                    card.gameObject.SetActive(false);
                    continue;
                }

                card.gameObject.SetActive(true);
                bool unlocked = BestiaryProgression.IsDiscovered(discoveredMask, entry.enemyId);
                if (unlocked) discoveredCount++;
                card.Bind(i, entry, unlocked, filledStarSprite, emptyStarSprite, HandleCardSelected);
            }

            if (discoveryCounterText != null)
            {
                discoveryCounterText.SetText("FOUND: {0} / {1}", discoveredCount, totalCount);
            }

            if (selectedEntryIndex >= 0)
            {
                BestiaryEntryData activeEntry = catalog != null ? catalog.GetByIndex(selectedEntryIndex) : null;
                if (activeEntry == null || !BestiaryProgression.IsDiscovered(discoveredMask, activeEntry.enemyId))
                {
                    ShowCatalog();
                }
                else
                {
                    RefreshDetailNavigation(discoveredCount);
                }
            }
            else
            {
                UpdateCatalogStatusBar(discoveredCount, totalCount);
            }
        }

        public void ShowCatalog()
        {
            selectedEntryIndex = -1;
            if (modelPreview != null) modelPreview.Hide(detailPreviewImage);
            if (detailPage != null) detailPage.SetActive(false);
            if (catalogPage != null) catalogPage.SetActive(true);

            int totalCount = catalog != null ? catalog.Count : BestiaryProgression.TotalEnemyCount;
            int discoveredCount = BestiaryProgression.CountDiscovered(currentDiscoveredMask);
            UpdateCatalogStatusBar(discoveredCount, totalCount);
        }

        public bool ShowEnemy(BestiaryEnemyId id)
        {
            if (catalog == null) return false;
            int index = catalog.FindIndex(id);
            return ShowEnemyByIndex(index);
        }

        public bool ShowEnemyByIndex(int index)
        {
            if (catalog == null) return false;
            BestiaryEntryData entry = catalog.GetByIndex(index);
            if (entry == null) return false;
            if (!BestiaryProgression.IsDiscovered(currentDiscoveredMask, entry.enemyId)) return false;

            selectedEntryIndex = index;
            if (catalogPage != null) catalogPage.SetActive(false);
            if (detailPage != null) detailPage.SetActive(true);

            PopulateDetailPanel(entry);
            RefreshDetailNavigation(BestiaryProgression.CountDiscovered(currentDiscoveredMask));
            return true;
        }

        public void ShowNextDiscovered()
        {
            int nextIndex = FindAdjacentDiscoveredIndex(1);
            if (nextIndex >= 0) ShowEnemyByIndex(nextIndex);
        }

        public void ShowPreviousDiscovered()
        {
            int prevIndex = FindAdjacentDiscoveredIndex(-1);
            if (prevIndex >= 0) ShowEnemyByIndex(prevIndex);
        }

        private void PopulateDetailPanel(BestiaryEntryData entry)
        {
            if (detailNameText != null) detailNameText.text = entry.displayName;
            if (detailClassificationText != null) detailClassificationText.text = entry.classification;

            int stars = Mathf.Clamp(entry.dangerStars, 1, 5);
            if (detailDangerText != null) detailDangerText.SetText("{0} / 5 STARS", stars);

            for (int i = 0; i < detailStarImages.Length; i++)
            {
                UnityEngine.UI.Image star = detailStarImages[i];
                if (star == null) continue;
                bool filled = i < stars;
                star.sprite = filled ? filledStarSprite : emptyStarSprite;
                star.color = filled ? FilledStarColor : EmptyStarColor;
            }

            if (detailBehaviorText != null) detailBehaviorText.text = entry.behavior;
            if (detailStruggleText != null) detailStruggleText.text = entry.struggle;
            if (detailCounterplayText != null) detailCounterplayText.text = entry.counterplay;
            if (detailCageTraitText != null) detailCageTraitText.text = entry.cageTrait;
            if (detailHabitatText != null) detailHabitatText.text = entry.habitat;

            if (specimenCaptionText != null)
            {
                specimenCaptionText.text = "SPECIMEN: " + entry.displayName.ToUpperInvariant() + "  |  DRAG TO ROTATE";
            }

            if (statusBarText != null)
            {
                statusBarText.text = $"File #{selectedEntryIndex + 1:00} - {entry.displayName} ({entry.roleTag}). Drag model to inspect.";
            }

            if (modelPreview != null && detailPreviewImage != null)
            {
                modelPreview.Show(entry, detailPreviewImage);
            }
        }

        private void RefreshDetailNavigation(int discoveredCount)
        {
            bool canCycle = discoveredCount > 1;
            if (prevButton != null) prevButton.interactable = canCycle;
            if (nextButton != null) nextButton.interactable = canCycle;
        }

        private void UpdateCatalogStatusBar(int discoveredCount, int totalCount)
        {
            if (statusBarText == null) return;
            if (discoveredCount <= 0)
            {
                statusBarText.text = "No entities recorded. Spot, scan, or capture monsters on missions to unlock dossiers.";
            }
            else if (discoveredCount >= totalCount)
            {
                statusBarText.text = "All entities documented. Select any dossier to review traits and specimen model.";
            }
            else
            {
                statusBarText.text = $"Select a documented entity to inspect its dossier. ({totalCount - discoveredCount} remaining)";
            }
        }

        private int FindAdjacentDiscoveredIndex(int step)
        {
            if (catalog == null || catalog.Count <= 0) return -1;
            int count = catalog.Count;
            int start = selectedEntryIndex >= 0 ? selectedEntryIndex : 0;

            for (int offset = 1; offset <= count; offset++)
            {
                int candidate = (start + step * offset % count + count) % count;
                BestiaryEntryData entry = catalog.GetByIndex(candidate);
                if (entry != null && BestiaryProgression.IsDiscovered(currentDiscoveredMask, entry.enemyId))
                {
                    return candidate;
                }
            }

            return -1;
        }

        private void HandleCardSelected(int index) => ShowEnemyByIndex(index);

        private void HandleBackClicked()
        {
            PlaySound(backControlSound);
            ShowCatalog();
        }

        private void HandlePrevClicked()
        {
            PlaySound(prevControlSound);
            ShowPreviousDiscovered();
        }

        private void HandleNextClicked()
        {
            PlaySound(nextControlSound);
            ShowNextDiscovered();
        }

        private static void PlaySound(UIControlSound sound)
        {
            if (sound != null) sound.PlayClick();
            else UIAudio.PlayClick();
        }
    }
}
