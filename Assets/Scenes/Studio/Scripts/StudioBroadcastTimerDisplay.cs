using TMPro;
using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Retro studio control-room master countdown display showing time until the next ON AIR
    /// broadcast (or remaining live broadcast duration during ON AIR). Reads the server-synced
    /// deadline from <see cref="StudioBroadcastController"/> with zero per-frame allocations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioBroadcastTimerDisplay : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private enum DisplayMode
        {
            None,
            Standby,
            Countdown,
            Warning,
            OnAir
        }

        [Header("References")]
        [SerializeField] private StudioBroadcastController broadcastController;
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private TMP_Text timerLabel;
        [SerializeField] private Renderer statusLedRenderer;

        [Header("Thresholds & Text")]
        [SerializeField, Min(1f)] private float warningThresholdSeconds = 10f;
        [SerializeField] private string standbyText = "STANDBY";
        [SerializeField] private string nextOnAirText = "NEXT ON AIR";
        [SerializeField] private string warningText = "ON AIR SOON";
        [SerializeField] private string liveOnAirText = "LIVE // ON AIR";

        [Header("LED Colors")]
        [SerializeField] private Color standbyColor = new(0.65f, 0.72f, 0.78f, 1f);
        [SerializeField] private Color countdownColor = new(1.0f, 0.76f, 0.28f, 1f);
        [SerializeField] private Color warningColor = new(1.0f, 0.36f, 0.10f, 1f);
        [SerializeField] private Color onAirColor = new(1.0f, 0.14f, 0.10f, 1f);

        [SerializeField, ColorUsage(false, true)] private Color ledStandbyEmission = new(0.45f, 0.55f, 0.65f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color ledCountdownEmission = new(1.9f, 1.15f, 0.25f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color ledWarningEmission = new(3.2f, 0.65f, 0.12f, 1f);
        [SerializeField, ColorUsage(false, true)] private Color ledOnAirEmission = new(4.0f, 0.22f, 0.14f, 1f);

        private MaterialPropertyBlock propertyBlock;
        private DisplayMode lastMode = DisplayMode.None;
        private int lastShownSecond = int.MinValue;

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();
            ApplyStaticDisplay(DisplayMode.Standby, -1);
        }

        private void Update()
        {
            if (broadcastController == null || !broadcastController.IsSpawned || !broadcastController.HasMissionStarted)
            {
                ApplyStaticDisplay(DisplayMode.Standby, -1);
                ApplyLedVisual(DisplayMode.Standby, 1f);
                return;
            }

            bool isOnAir = broadcastController.IsOnAir;
            float remaining = broadcastController.PhaseSecondsRemaining;
            int ceilSeconds = Mathf.CeilToInt(remaining);

            DisplayMode mode;
            if (isOnAir)
            {
                mode = DisplayMode.OnAir;
            }
            else if (remaining <= warningThresholdSeconds)
            {
                mode = DisplayMode.Warning;
            }
            else
            {
                mode = DisplayMode.Countdown;
            }

            ApplyStaticDisplay(mode, ceilSeconds);

            float pulse = 1f;
            if (mode == DisplayMode.OnAir)
            {
                pulse = 0.72f + 0.36f * (0.5f + 0.5f * Mathf.Sin(Time.time * 4.5f));
            }
            else if (mode == DisplayMode.Warning)
            {
                pulse = 0.45f + 0.65f * (0.5f + 0.5f * Mathf.Sin(Time.time * 8.5f));
            }

            ApplyLedVisual(mode, pulse);
        }

        private void ApplyStaticDisplay(DisplayMode mode, int seconds)
        {
            if (mode == lastMode && seconds == lastShownSecond) return;

            bool modeChanged = mode != lastMode;
            lastMode = mode;
            lastShownSecond = seconds;

            if (modeChanged && statusLabel != null)
            {
                switch (mode)
                {
                    case DisplayMode.Standby:
                        statusLabel.text = standbyText;
                        statusLabel.color = standbyColor;
                        break;
                    case DisplayMode.Countdown:
                        statusLabel.text = nextOnAirText;
                        statusLabel.color = countdownColor;
                        break;
                    case DisplayMode.Warning:
                        statusLabel.text = warningText;
                        statusLabel.color = warningColor;
                        break;
                    case DisplayMode.OnAir:
                        statusLabel.text = liveOnAirText;
                        statusLabel.color = onAirColor;
                        break;
                }
            }

            if (timerLabel != null)
            {
                if (seconds < 0)
                {
                    timerLabel.text = "--:--";
                    timerLabel.color = standbyColor;
                }
                else
                {
                    int mins = seconds / 60;
                    int secs = seconds % 60;
                    timerLabel.SetText("{0:00}:{1:00}", mins, secs);
                    timerLabel.color = mode switch
                    {
                        DisplayMode.OnAir => onAirColor,
                        DisplayMode.Warning => warningColor,
                        _ => countdownColor
                    };
                }
            }
        }

        private void ApplyLedVisual(DisplayMode mode, float pulse)
        {
            if (statusLedRenderer == null) return;

            Color baseCol = mode switch
            {
                DisplayMode.OnAir => onAirColor,
                DisplayMode.Warning => warningColor,
                DisplayMode.Countdown => countdownColor,
                _ => standbyColor
            };

            Color emCol = mode switch
            {
                DisplayMode.OnAir => ledOnAirEmission,
                DisplayMode.Warning => ledWarningEmission,
                DisplayMode.Countdown => ledCountdownEmission,
                _ => ledStandbyEmission
            };

            statusLedRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, baseCol);
            propertyBlock.SetColor(EmissionColorId, emCol * pulse);
            statusLedRenderer.SetPropertyBlock(propertyBlock);
        }
    }
}
