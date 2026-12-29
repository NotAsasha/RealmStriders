using Enemy;
using Game.Studio;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Assets.Player.UI
{
    /// <summary>
    /// Subtle diegetic 1990s camcorder viewfinder overlay rendered inside InGameGUI:
    /// displays thin viewfinder corner brackets, a pulsing REC dot, archival tape timecode,
    /// and reacts with stepped analog jitter/corruption when enemies are close or ON AIR triggers.
    /// Zero per-frame heap allocations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RetroCamcorderHUD : MonoBehaviour
    {
        [Header("Scene / Player References")]
        [SerializeField] private NetworkObject ownerNetworkObject;
        [SerializeField] private Camera playerCamera;

        [Header("Viewfinder Elements")]
        [SerializeField] private RectTransform[] cornerBrackets;
        [SerializeField] private Image recDotImage;
        [SerializeField] private TMP_Text recLabelText;
        [SerializeField] private TMP_Text alertTagText;
        [SerializeField] private TMP_Text modeMetaText;
        [SerializeField] private TMP_Text timecodeText;

        [Header("Styling")]
        [SerializeField] private Color normalHudColor = new(0.93f, 0.92f, 0.86f, 0.72f);
        [SerializeField] private Color normalBracketColor = new(0.93f, 0.92f, 0.86f, 0.24f);
        [SerializeField] private Color alertCrimsonColor = new(1.0f, 0.20f, 0.14f, 0.92f);
        [SerializeField] private Color recDotColor = new(1.0f, 0.16f, 0.12f, 0.92f);
        [SerializeField] private string normalMetaLabel = "SP   CH-03   OCT 1994";
        [SerializeField] private string glitchMetaLabel = "LP   ERR-##   --/--/--";
        [SerializeField] private string onAirTagLabel = "LIVE // ON AIR";
        [SerializeField] private string trackingErrTagLabel = "TRACKING ERR";
        [SerializeField] private string deathSignalLossLabel = "NO SIGNAL // TAPE FAULT";

        [Header("Reaction Tuning")]
        [SerializeField, Min(0.05f)] private float dreadScanInterval = 0.12f;
        [SerializeField, Min(2f)] private float dreadStartDistance = 17f;
        [SerializeField, Min(0.5f)] private float dreadMaxDistance = 3.5f;
        [SerializeField, Range(0f, 12f)] private float maxBracketJitterPx = 4.5f;

        private Vector2[] baseBracketPositions;
        private Graphic[][] bracketGraphics;
        private float nextDreadEvalTime;
        private float smoothedDread;
        private float elapsedTapeSeconds;
        private int lastTimecodeFrame = -1;
        private int lastSteppedTick = -1;
        private bool wasGlitchMode;
        private string lastAlertTag;

        private void Awake()
        {
            CacheBrackets();
            // Start each tape at a believable archival offset (e.g. 00:04:12:00 .. 00:19:48:00)
            elapsedTapeSeconds = Random.Range(240f, 1188f);
            if (modeMetaText != null)
            {
                modeMetaText.text = normalMetaLabel;
                modeMetaText.color = new Color(normalHudColor.r, normalHudColor.g, normalHudColor.b, 0.56f);
            }
            if (alertTagText != null)
            {
                alertTagText.gameObject.SetActive(false);
            }
        }

        private void Start()
        {
            if (ownerNetworkObject != null && ownerNetworkObject.IsSpawned && !ownerNetworkObject.IsOwner)
            {
                gameObject.SetActive(false);
            }
        }

        private void CacheBrackets()
        {
            if (cornerBrackets == null || cornerBrackets.Length == 0) return;

            baseBracketPositions = new Vector2[cornerBrackets.Length];
            bracketGraphics = new Graphic[cornerBrackets.Length][];
            for (int i = 0; i < cornerBrackets.Length; i++)
            {
                if (cornerBrackets[i] == null) continue;
                baseBracketPositions[i] = cornerBrackets[i].anchoredPosition;
                bracketGraphics[i] = cornerBrackets[i].GetComponentsInChildren<Graphic>(true);
            }
        }

        private void Update()
        {
            if (ownerNetworkObject != null && ownerNetworkObject.IsSpawned && !ownerNetworkObject.IsOwner)
            {
                gameObject.SetActive(false);
                return;
            }

            float dt = Time.unscaledDeltaTime;
            elapsedTapeSeconds += dt;

            // Evaluate enemy proximity dread periodically (zero allocations)
            if (Time.unscaledTime >= nextDreadEvalTime)
            {
                nextDreadEvalTime = Time.unscaledTime + dreadScanInterval;
                float rawDread = 0f;
                if (playerCamera != null)
                {
                    Transform camTr = playerCamera.transform;
                    rawDread = EnemyProximityRegistry.EvaluateDread(
                        camTr.position,
                        camTr.forward,
                        dreadStartDistance,
                        dreadMaxDistance,
                        chaseBoost: 0.30f);
                }
                smoothedDread = Mathf.MoveTowards(smoothedDread, rawDread, (rawDread > smoothedDread ? 4.5f : 1.8f) * dreadScanInterval);
            }

            bool isOnAir = StudioBroadcastController.ActiveInstance != null && StudioBroadcastController.ActiveInstance.IsOnAir;
            float deathMosh = GrungeHorrorCameraFeature.CurrentDeathDatamosh;
            float alertTension = Mathf.Max(Mathf.Max(smoothedDread, isOnAir ? 0.55f : 0f), deathMosh);

            UpdateRecIndicator(isOnAir || deathMosh > 0.05f, alertTension);
            UpdateTimecode(alertTension);
            UpdateModeAndAlertTags(isOnAir, smoothedDread, deathMosh);
            UpdateBracketTremor(alertTension, isOnAir || deathMosh > 0.05f);
        }

        private void UpdateRecIndicator(bool isOnAir, float tension)
        {
            float blinkRate = isOnAir ? 2.6f : Mathf.Lerp(0.9f, 3.2f, tension);
            bool dotVisible = Mathf.Repeat(Time.unscaledTime * blinkRate, 1f) < (isOnAir ? 0.65f : 0.55f);

            if (recDotImage != null)
            {
                Color c = recDotColor;
                c.a = dotVisible ? (isOnAir ? 1f : 0.88f) : 0.14f;
                recDotImage.color = c;
            }

            if (recLabelText != null)
            {
                recLabelText.color = Color.Lerp(normalHudColor, alertCrimsonColor, isOnAir ? 0.85f : tension * 0.7f);
            }
        }

        private void UpdateTimecode(float tension)
        {
            if (timecodeText == null) return;

            // Classic 24fps archival tape counter, zero string allocations via SetText
            int totalFrames = Mathf.FloorToInt(elapsedTapeSeconds * 24f);
            if (totalFrames == lastTimecodeFrame) return;
            lastTimecodeFrame = totalFrames;

            int frames = totalFrames % 24;
            int totalSeconds = totalFrames / 24;
            int secs = totalSeconds % 60;
            int mins = (totalSeconds / 60) % 60;
            int hours = (totalSeconds / 3600) % 24;

            if (tension > 0.72f && (totalFrames & 3) == 0)
            {
                // Brief corrupted digit frames at extreme enemy proximity
                timecodeText.SetText("{0:00}:{1:00}:--:{2:00}", hours, mins, frames);
            }
            else
            {
                timecodeText.SetText("{0:00}:{1:00}:{2:00}:{3:00}", hours, mins, secs, frames);
            }

            timecodeText.color = Color.Lerp(normalHudColor, alertCrimsonColor, tension * 0.55f);
        }

        private void UpdateModeAndAlertTags(bool isOnAir, float dread, float deathMosh)
        {
            if (modeMetaText != null)
            {
                bool glitch = deathMosh > 0.05f || (dread > 0.52f && Mathf.Repeat(Time.unscaledTime * 7.5f, 1f) < 0.42f);
                if (glitch != wasGlitchMode)
                {
                    wasGlitchMode = glitch;
                    modeMetaText.text = glitch ? glitchMetaLabel : normalMetaLabel;
                }
            }

            if (alertTagText != null)
            {
                string desiredTag = null;
                if (deathMosh > 0.05f) desiredTag = deathSignalLossLabel;
                else if (isOnAir) desiredTag = onAirTagLabel;
                else if (dread > 0.55f) desiredTag = trackingErrTagLabel;

                bool show = desiredTag != null;
                if (alertTagText.gameObject.activeSelf != show)
                    alertTagText.gameObject.SetActive(show);

                if (show)
                {
                    if (desiredTag != lastAlertTag)
                    {
                        lastAlertTag = desiredTag;
                        alertTagText.text = desiredTag;
                    }
                    float flash = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * (isOnAir ? 5.2f : 9.0f));
                    Color c = alertCrimsonColor;
                    c.a = flash;
                    alertTagText.color = c;
                }
            }
        }

        private void UpdateBracketTremor(float tension, bool isOnAir)
        {
            if (cornerBrackets == null || baseBracketPositions == null) return;

            int steppedTick = Mathf.FloorToInt(Time.unscaledTime * 12f);
            if (steppedTick == lastSteppedTick) return;
            lastSteppedTick = steppedTick;

            float jitterAmp = tension > 0.18f ? maxBracketJitterPx * ((tension - 0.18f) / 0.82f) : 0f;
            Color targetCol = Color.Lerp(normalBracketColor, new Color(1.0f, 0.25f, 0.18f, 0.52f), isOnAir ? 0.85f : tension * 0.75f);

            for (int i = 0; i < cornerBrackets.Length; i++)
            {
                RectTransform rt = cornerBrackets[i];
                if (rt == null) continue;

                if (jitterAmp > 0.01f)
                {
                    float h1 = Mathf.Sin(steppedTick * 12.9898f + i * 78.233f) * 43758.5453f;
                    float h2 = Mathf.Sin(steppedTick * 39.3468f + i * 11.135f) * 24634.6345f;
                    float ox = ((h1 - Mathf.Floor(h1)) - 0.5f) * 2f * jitterAmp;
                    float oy = ((h2 - Mathf.Floor(h2)) - 0.5f) * 2f * jitterAmp;
                    rt.anchoredPosition = baseBracketPositions[i] + new Vector2(ox, oy);
                }
                else if (rt.anchoredPosition != baseBracketPositions[i])
                {
                    rt.anchoredPosition = baseBracketPositions[i];
                }

                if (bracketGraphics != null && bracketGraphics[i] != null)
                {
                    Graphic[] list = bracketGraphics[i];
                    for (int g = 0; g < list.Length; g++)
                    {
                        if (list[g] != null) list[g].color = targetCol;
                    }
                }
            }
        }
    }
}
