using System;
using System.Collections.Generic;
using FileSystem.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Assets.Player.UI
{
    public class SettingsMenu : MonoBehaviour
    {
        [Header("Existing settings")]
        [SerializeField] private Slider sensSlider;
        [SerializeField] private Slider masterVolumeSlider;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private InputBindings[] bindingControls = Array.Empty<InputBindings>();
        [SerializeField] private TMP_Dropdown crouchModeDropdown;

        [Header("Graphics settings")]
        [SerializeField] private TMP_Dropdown qualityDropdown;
        [SerializeField] private TMP_Dropdown resolutionDropdown;
        [SerializeField] private TMP_Dropdown windowModeDropdown;
        [SerializeField] private Toggle vSyncToggle;
        [SerializeField] private TMP_Dropdown frameRateDropdown;
        [SerializeField] private TMP_Dropdown shadowQualityDropdown;
        [SerializeField] private TMP_Dropdown upscalingModeDropdown;
        [SerializeField] private TMP_Dropdown upscalingQualityDropdown;
        [SerializeField] private Toggle filmGrainToggle;

        public UnityEngine.Events.UnityEvent OnClose;

        [Header("Categories")]
        [SerializeField] private Category[] categories = Array.Empty<Category>();
        [SerializeField] private Color categoryNormalColor = new(0.19f, 0.17f, 0.22f);
        [SerializeField] private Color categoryActiveColor = new(0.40f, 0.30f, 0.20f);
        [SerializeField] private Color categoryHoverColor = new(0.32f, 0.28f, 0.36f);
        [SerializeField] private Color categoryActiveHoverColor = new(0.49f, 0.37f, 0.25f);
        [SerializeField] private Color voiceSelectedColor = new(0.40f, 0.30f, 0.20f);
        [SerializeField] private Color voiceNormalColor = new(0.19f, 0.17f, 0.22f);

        [Serializable]
        private sealed class Category
        {
            public GameObject panel;
            public Button button;
            public Image indicator;
        }

        public void SelectCategory(int index)
        {
            if (!IsValidIndex(index, categories.Length)) return;

            // Dropdown lists live on their own canvas and must close with their page.
            qualityDropdown?.Hide();
            resolutionDropdown?.Hide();
            windowModeDropdown?.Hide();
            frameRateDropdown?.Hide();
            shadowQualityDropdown?.Hide();
            upscalingModeDropdown?.Hide();
            upscalingQualityDropdown?.Hide();
            crouchModeDropdown?.Hide();

            for (int i = 0; i < categories.Length; i++)
            {
                Category category = categories[i];
                bool selected = i == index;
                if (category.panel != null && category.panel.activeSelf != selected)
                    category.panel.SetActive(selected);
                if (category.indicator != null) category.indicator.enabled = selected;
                if (category.button == null) continue;

                ColorBlock colors = category.button.colors;
                colors.normalColor = selected ? categoryActiveColor : categoryNormalColor;
                colors.highlightedColor = selected ? categoryActiveHoverColor : categoryHoverColor;
                colors.selectedColor = colors.highlightedColor;
                category.button.colors = colors;
            }
        }

        private SettingsFile settingsFile;
        private bool isInitialized;
        private readonly List<ResolutionOption> resolutionOptions = new();
        private readonly List<UpscalingModeOption> upscalingModeOptions = new();
        [Header("Voice settings")]
        [SerializeField] private Button buttonHoldVoiceModeButton;
        [SerializeField] private Button voiceActivationModeButton;
        [SerializeField] private Image buttonHoldVoiceModeBackground;
        [SerializeField] private Image voiceActivationModeBackground;

        private static readonly int[] FrameRates = { 30, 60, 120, 144, 240, -1 };
        private static readonly string[] FrameRateLabels = { "30", "60", "120", "144", "240", "Unlimited" };
        private static readonly FullScreenMode[] FullScreenModes =
        {
            FullScreenMode.FullScreenWindow,
            FullScreenMode.Windowed,
            FullScreenMode.ExclusiveFullScreen
        };
        private static readonly string[] FullScreenModeLabels = { "Borderless", "Windowed", "Fullscreen" };
        private static readonly ShadowQuality[] ShadowQualities =
        {
            ShadowQuality.Disable,
            ShadowQuality.HardOnly,
            ShadowQuality.All
        };
        private static readonly string[] ShadowQualityLabels = { "Disabled", "Hard Only", "All" };
        private static readonly UpscalingQuality[] UpscalingQualities =
        {
            UpscalingQuality.NativeAA,
            UpscalingQuality.Quality,
            UpscalingQuality.Balanced,
            UpscalingQuality.Performance,
            UpscalingQuality.UltraPerformance
        };
        private static readonly string[] UpscalingQualityLabels =
        {
            "Native AA",
            "Quality",
            "Balanced",
            "Performance",
            "Ultra Performance"
        };

        private void Start()
        {
            Initialize();
        }

        private void Initialize()
        {
            if (isInitialized) return;

            settingsFile = (SettingsFile)GameFileHandler.Instance.SearchForFileByName("Settings");
            if (settingsFile == null)
            {
                Debug.LogError("Settings file was not found.");
                return;
            }

            BuildResolutionOptions();
            BuildUpscalingModeOptions();
            ConfigureGraphicsDropdowns();
            SetOptions(crouchModeDropdown, new[] { "Hold", "Toggle" });
            buttonHoldVoiceModeButton.onClick.AddListener(() => SetVoiceMode(VoiceMode.ButtonHold));
            voiceActivationModeButton.onClick.AddListener(() => SetVoiceMode(VoiceMode.VoiceActivation));
            isInitialized = true;
            Refresh();
        }

        private void BuildResolutionOptions()
        {
            resolutionOptions.Clear();
            foreach (Resolution resolution in Screen.resolutions)
            {
                int refreshRate = Mathf.RoundToInt((float)resolution.refreshRateRatio.value);
                int existingIndex = resolutionOptions.FindIndex(option =>
                    option.Width == resolution.width && option.Height == resolution.height);

                if (existingIndex < 0)
                {
                    resolutionOptions.Add(new ResolutionOption(resolution.width, resolution.height, refreshRate));
                }
                else if (refreshRate > resolutionOptions[existingIndex].RefreshRate)
                {
                    resolutionOptions[existingIndex] = new ResolutionOption(
                        resolution.width, resolution.height, refreshRate);
                }
            }

            if (resolutionOptions.Count == 0)
                resolutionOptions.Add(new ResolutionOption(Screen.width, Screen.height, 60));
        }

        private void BuildUpscalingModeOptions()
        {
            upscalingModeOptions.Clear();
            upscalingModeOptions.Add(new UpscalingModeOption(UpscalingMode.Off, "Off"));
            upscalingModeOptions.Add(new UpscalingModeOption(UpscalingMode.Auto, "Auto"));

            if (UpscalingController.IsDlssSupported())
                upscalingModeOptions.Add(new UpscalingModeOption(UpscalingMode.DLSS, "NVIDIA DLSS"));

            if (UpscalingController.IsFsrSupported())
                upscalingModeOptions.Add(new UpscalingModeOption(UpscalingMode.FSR, UpscalingController.GetFsrDisplayLabel()));

            if (UpscalingController.IsStpSupported())
                upscalingModeOptions.Add(new UpscalingModeOption(UpscalingMode.STP, "Unity STP"));
        }

        private void ConfigureGraphicsDropdowns()
        {
            SetOptions(qualityDropdown, QualitySettings.names);
            SetOptions(resolutionDropdown, GetResolutionLabels());
            SetOptions(windowModeDropdown, FullScreenModeLabels);
            SetOptions(frameRateDropdown, FrameRateLabels);
            SetOptions(shadowQualityDropdown, ShadowQualityLabels);
            SetOptions(upscalingModeDropdown, GetUpscalingModeLabels());
            SetOptions(upscalingQualityDropdown, UpscalingQualityLabels);
        }

        private static void SetOptions(TMP_Dropdown dropdown, IReadOnlyList<string> options)
        {
            if (dropdown == null) return;

            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string>(options));
        }

        private string[] GetResolutionLabels()
        {
            string[] labels = new string[resolutionOptions.Count];
            for (int i = 0; i < resolutionOptions.Count; i++)
                labels[i] = resolutionOptions[i].Width + " x " + resolutionOptions[i].Height;
            return labels;
        }

        private string[] GetUpscalingModeLabels()
        {
            string[] labels = new string[upscalingModeOptions.Count];
            for (int i = 0; i < upscalingModeOptions.Count; i++)
                labels[i] = upscalingModeOptions[i].Label;
            return labels;
        }

        private void OnEnable()
        {
            SelectCategory(0);
            if (isInitialized) Refresh();
        }

        private void OnDisable()
        {
            if (!isInitialized) return;

            settingsFile.Load();
            RevertInputBindings();
        }

        private void Refresh()
        {
            sensSlider.value = settingsFile.save.sensValue;

            float masterVolume = Mathf.Clamp01(settingsFile.save.masterVolume);
            settingsFile.save.masterVolume = masterVolume;
            masterVolumeSlider.value = masterVolume;
            AudioListener.volume = masterVolume;

            SelectGraphicsValues();
            RefreshVoiceModeControls();
            crouchModeDropdown?.SetValueWithoutNotify((int)settingsFile.save.crouchMode);
        }

        public void UpdateCrouchMode(int value)
        {
            if (settingsFile == null || value < 0 || value > 1) return;
            settingsFile.save.crouchMode = (CrouchMode)value;
        }

        private void SetVoiceMode(VoiceMode voiceMode)
        {
            if (settingsFile == null) return;

            settingsFile.save.voiceMode = voiceMode;
            RefreshVoiceModeControls();
        }

        private void RefreshVoiceModeControls()
        {
            if (settingsFile == null || buttonHoldVoiceModeBackground == null ||
                voiceActivationModeBackground == null) return;

            bool isButtonHold = settingsFile.save.voiceMode == VoiceMode.ButtonHold;
            buttonHoldVoiceModeBackground.color = isButtonHold
                ? voiceSelectedColor
                : voiceNormalColor;
            voiceActivationModeBackground.color = isButtonHold
                ? voiceNormalColor
                : voiceSelectedColor;
        }

        private void SelectGraphicsValues()
        {
            if (qualityDropdown != null)
            {
                int quality = settingsFile.save.qualityLevel >= 0 &&
                              settingsFile.save.qualityLevel < qualityDropdown.options.Count
                    ? settingsFile.save.qualityLevel
                    : QualitySettings.GetQualityLevel();
                qualityDropdown.SetValueWithoutNotify(quality);
            }

            resolutionDropdown?.SetValueWithoutNotify(
                FindResolutionIndex(settingsFile.save.resolutionWidth, settingsFile.save.resolutionHeight));
            windowModeDropdown?.SetValueWithoutNotify(
                FindIndex(FullScreenModes, (FullScreenMode)settingsFile.save.fullScreenMode));
            vSyncToggle?.SetIsOnWithoutNotify(settingsFile.save.vSync);
            frameRateDropdown?.SetValueWithoutNotify(FindIndex(FrameRates, settingsFile.save.frameRate));
            shadowQualityDropdown?.SetValueWithoutNotify(
                FindIndex(ShadowQualities, (ShadowQuality)settingsFile.save.shadowQuality));
            int upscalingModeIndex = FindUpscalingModeIndex(settingsFile.save.upscalingMode);
            upscalingModeDropdown?.SetValueWithoutNotify(upscalingModeIndex);
            upscalingQualityDropdown?.SetValueWithoutNotify(
                FindIndex(UpscalingQualities, settingsFile.save.upscalingQuality));
            RefreshUpscalingQualityInteractable(settingsFile.save.upscalingMode);
            filmGrainToggle?.SetIsOnWithoutNotify(settingsFile.save.filmGrain);
        }

        public void UpdateMouseSensitivity()
        {
            settingsFile.save.sensValue = sensSlider.value;
        }

        public void UpdateMasterVolume()
        {
            settingsFile.save.masterVolume = Mathf.Clamp01(masterVolumeSlider.value);
            AudioListener.volume = settingsFile.save.masterVolume;
        }

        public void UpdateQuality(int value)
        {
            if (settingsFile == null) return;
            settingsFile.save.qualityLevel = Mathf.Clamp(value, 0, QualitySettings.names.Length - 1);
        }

        public void UpdateResolution(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, resolutionOptions.Count)) return;

            ResolutionOption resolution = resolutionOptions[value];
            settingsFile.save.resolutionWidth = resolution.Width;
            settingsFile.save.resolutionHeight = resolution.Height;
            settingsFile.save.refreshRate = resolution.RefreshRate;
        }

        public void UpdateWindowMode(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, FullScreenModes.Length)) return;

            settingsFile.save.fullScreenMode = (int)FullScreenModes[value];
        }

        public void UpdateVSync(bool value)
        {
            if (settingsFile == null) return;
            settingsFile.save.vSync = value;
        }

        public void UpdateFilmGrain(bool value)
        {
            if (settingsFile == null) return;
            settingsFile.save.filmGrain = value;
        }

        public void UpdateFrameRate(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, FrameRates.Length)) return;

            settingsFile.save.frameRate = FrameRates[value];
        }

        public void UpdateShadowQuality(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, ShadowQualities.Length)) return;

            settingsFile.save.shadowQuality = (int)ShadowQualities[value];
        }

        public void UpdateUpscalingMode(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, upscalingModeOptions.Count)) return;

            UpscalingMode mode = upscalingModeOptions[value].Mode;
            settingsFile.save.upscalingMode = mode;
            RefreshUpscalingQualityInteractable(mode);
        }

        public void UpdateUpscalingQuality(int value)
        {
            if (settingsFile == null) return;
            if (!IsValidIndex(value, UpscalingQualities.Length)) return;

            settingsFile.save.upscalingQuality = UpscalingQualities[value];
        }

        private void RefreshUpscalingQualityInteractable(UpscalingMode mode)
        {
            if (upscalingQualityDropdown == null) return;

            bool enabled = mode != UpscalingMode.Off;
            if (!enabled)
                upscalingQualityDropdown.Hide();
            upscalingQualityDropdown.interactable = enabled;
        }

        public void RestoreDefaults()
        {
            Initialize();
            if (!isInitialized) return;
            foreach (InputBindings binding in bindingControls) binding.CancelPendingRebind();
            settingsFile.save = new SettingsSave
            {
                qualityLevel = Mathf.Max(0, QualitySettings.names.Length - 1),
                resolutionWidth = Screen.currentResolution.width,
                resolutionHeight = Screen.currentResolution.height,
                refreshRate = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value)
            };
            inputActions?.RemoveAllBindingOverrides();
            foreach (InputBindings binding in bindingControls) binding.RefreshText();
            Refresh();
        }

        public void ApplySettings()
        {
            if (settingsFile == null)
            {
                Debug.LogError("Cannot apply settings because the settings file is not initialized.");
                return;
            }

            settingsFile.save.sensValue = sensSlider != null
                ? sensSlider.value
                : settingsFile.save.sensValue;
            settingsFile.save.masterVolume = masterVolumeSlider != null
                ? Mathf.Clamp01(masterVolumeSlider.value)
                : settingsFile.save.masterVolume;

            SyncGraphicsSettingsFromControls();
            if (crouchModeDropdown != null)
                settingsFile.save.crouchMode = (CrouchMode)Mathf.Clamp(crouchModeDropdown.value, 0, 1);
            settingsFile.ApplyRuntimeSettings();

            if (!settingsFile.Save())
                Debug.LogError("Failed to save settings.");
        }

        private void SyncGraphicsSettingsFromControls()
        {
            if (qualityDropdown != null && IsValidIndex(qualityDropdown.value, qualityDropdown.options.Count))
                settingsFile.save.qualityLevel = qualityDropdown.value;

            if (resolutionDropdown != null && IsValidIndex(resolutionDropdown.value, resolutionOptions.Count))
            {
                ResolutionOption resolution = resolutionOptions[resolutionDropdown.value];
                settingsFile.save.resolutionWidth = resolution.Width;
                settingsFile.save.resolutionHeight = resolution.Height;
                settingsFile.save.refreshRate = resolution.RefreshRate;
            }

            if (windowModeDropdown != null && IsValidIndex(windowModeDropdown.value, FullScreenModes.Length))
                settingsFile.save.fullScreenMode = (int)FullScreenModes[windowModeDropdown.value];

            if (vSyncToggle != null)
                settingsFile.save.vSync = vSyncToggle.isOn;

            if (frameRateDropdown != null && IsValidIndex(frameRateDropdown.value, FrameRates.Length))
                settingsFile.save.frameRate = FrameRates[frameRateDropdown.value];

            if (shadowQualityDropdown != null && IsValidIndex(shadowQualityDropdown.value, ShadowQualities.Length))
                settingsFile.save.shadowQuality = (int)ShadowQualities[shadowQualityDropdown.value];

            if (upscalingModeDropdown != null && IsValidIndex(upscalingModeDropdown.value, upscalingModeOptions.Count))
                settingsFile.save.upscalingMode = upscalingModeOptions[upscalingModeDropdown.value].Mode;

            if (upscalingQualityDropdown != null && IsValidIndex(upscalingQualityDropdown.value, UpscalingQualities.Length))
                settingsFile.save.upscalingQuality = UpscalingQualities[upscalingQualityDropdown.value];

            if (filmGrainToggle != null)
                settingsFile.save.filmGrain = filmGrainToggle.isOn;
        }

        public void Close()
        {
            OnClose?.Invoke();
        }

        private void RevertInputBindings()
        {
            if (inputActions == null) return;

            if (!string.IsNullOrEmpty(settingsFile.save.rebinds))
                inputActions.LoadBindingOverridesFromJson(settingsFile.save.rebinds);
            else
                inputActions.RemoveAllBindingOverrides();
        }

        private int FindResolutionIndex(int width, int height)
        {
            for (int i = 0; i < resolutionOptions.Count; i++)
            {
                if (resolutionOptions[i].Width == width && resolutionOptions[i].Height == height)
                    return i;
            }

            for (int i = 0; i < resolutionOptions.Count; i++)
            {
                if (resolutionOptions[i].Width == Screen.width && resolutionOptions[i].Height == Screen.height)
                    return i;
            }

            return 0;
        }

        private int FindUpscalingModeIndex(UpscalingMode mode)
        {
            for (int i = 0; i < upscalingModeOptions.Count; i++)
            {
                if (upscalingModeOptions[i].Mode == mode)
                    return i;
            }

            // Fall back to Auto if a saved mode is unsupported on this GPU.
            for (int i = 0; i < upscalingModeOptions.Count; i++)
            {
                if (upscalingModeOptions[i].Mode == UpscalingMode.Auto)
                    return i;
            }

            return 0;
        }

        private static int FindIndex<T>(IReadOnlyList<T> values, T value)
        {
            for (int i = 0; i < values.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(values[i], value)) return i;
            }

            return 0;
        }

        private static bool IsValidIndex(int index, int count)
        {
            return index >= 0 && index < count;
        }

        private readonly struct ResolutionOption
        {
            public ResolutionOption(int width, int height, int refreshRate)
            {
                Width = width;
                Height = height;
                RefreshRate = refreshRate;
            }

            public int Width { get; }
            public int Height { get; }
            public int RefreshRate { get; }
        }

        private readonly struct UpscalingModeOption
        {
            public UpscalingModeOption(UpscalingMode mode, string label)
            {
                Mode = mode;
                Label = label;
            }

            public UpscalingMode Mode { get; }
            public string Label { get; }
        }
    }
}
