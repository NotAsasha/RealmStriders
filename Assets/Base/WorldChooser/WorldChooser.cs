using Enemy;
using Game;
using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Base.WorldChooser
{
    public struct MissionData : INetworkSerializable, System.IEquatable<MissionData>
    {
        public FixedString64Bytes missionName;
        // Pre-rolled danger tiers (1-5), bounded by the fixed list's payload capacity.
        public FixedList32Bytes<int> dangerLevels;

        public int EnemiesCount => dangerLevels.Length;

        public float AverageDanger
        {
            get
            {
                if (dangerLevels.Length == 0) return 0f;
                float sum = 0f;
                for (int i = 0; i < dangerLevels.Length; i++) sum += dangerLevels[i];
                return sum / dangerLevels.Length;
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref missionName);

            // FixedList32Bytes<int> has no built-in SerializeValue overload — serialize manually.
            int length = dangerLevels.Length;
            serializer.SerializeValue(ref length);
            if (serializer.IsReader)
            {
                dangerLevels = new FixedList32Bytes<int>();
                for (int i = 0; i < length; i++)
                {
                    int val = 0;
                    serializer.SerializeValue(ref val);
                    dangerLevels.Add(val);
                }
            }
            else
            {
                for (int i = 0; i < length; i++)
                {
                    int val = dangerLevels[i];
                    serializer.SerializeValue(ref val);
                }
            }
        }

        public bool Equals(MissionData other)
        {
            if (!missionName.Equals(other.missionName)) return false;
            if (dangerLevels.Length != other.dangerLevels.Length) return false;
            for (int i = 0; i < dangerLevels.Length; i++)
                if (dangerLevels[i] != other.dangerLevels[i]) return false;
            return true;
        }
    }

    public class WorldChooser : NetworkBehaviour
    {
        [Header("Settings")]
        [SerializeField] private int missionNumber = 3;
        [SerializeField] private string[] availableWorlds;

        [Header("UI References")]
        [SerializeField] private Transform cardParent;
        [SerializeField] private GameObject cardPrefab;
        [SerializeField] private TMP_Text currentMissionText;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Color noMissionColor = Color.red;
        [SerializeField] private Color selectedMissionColor = Color.green;

        [Header("Active Mission UI")]
        [SerializeField] private TMP_Text currentRealmLabel;
        [SerializeField] private TMP_Text sectionHeaderLabel;
        [SerializeField] private GameObject activeMissionPanel;
        [SerializeField] private GameObject resolvingPanel;
        [SerializeField] private TMP_Text activeEnemiesValueText;
        [SerializeField] private TMP_Text activeCapturedSubtext;
        [SerializeField] private TMP_Text activeDangerValueText;
        [SerializeField] private TMP_Text activeDangerSubtext;
        [SerializeField] private TMP_Text activeSquadValueText;
        [SerializeField] private TMP_Text activeSquadSubtext;
        [SerializeField] private TMP_Text portalTimerText;
        [SerializeField] private UnityEngine.UI.Image[] portalTimeScaleSegments;

        private const int CriticalThresholdSeconds = 60;
        private const int WarningThresholdSeconds = 120;
        private static readonly Color StatusSafeColor = new(0.031f, 0.278f, 0.180f, 1f);
        private static readonly Color StatusWarnColor = new(0.620f, 0.322f, 0.0f, 1f);
        private static readonly Color StatusDangerColor = new(0.600f, 0.078f, 0.039f, 1f);
        private static readonly Color StatusDangerPulseColor = new(0.840f, 0.141f, 0.094f, 1f);

        private int displayedMissionSeconds = int.MinValue;

        private NetworkList<MissionData> availableMissions;
        private readonly List<WorldCard> visibleCards = new();
        private readonly NetworkVariable<int> selectedMissionIndex = new(-1,
            NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> selectedMissionName = new(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public bool CanSelectMission =>
            GameManager.Instance != null &&
            GameManager.Instance.IsSpawned &&
            !GameManager.Instance.hasStartedMission.Value &&
            !GameManager.Instance.IsResolvingMission;

        private void Awake()
        {
            availableMissions = new NetworkList<MissionData>();
            if (audioSource == null) TryGetComponent(out audioSource);
        }

        public override void OnNetworkSpawn()
        {
            availableMissions.OnListChanged += OnMissionsListChanged;
            selectedMissionName.OnValueChanged += OnSelectedMissionChanged;
            selectedMissionIndex.OnValueChanged += OnSelectedIndexChanged;

            if (GameManager.Instance != null)
            {
                GameManager.Instance.hasStartedMission.OnValueChanged += ReactToMissionState;
                GameManager.Instance.isResolvingMission.OnValueChanged += OnMissionResolvingChanged;
                GameManager.Instance.missionTotalEnemies.OnValueChanged += OnMissionTelemetryChanged;
                GameManager.Instance.missionCapturedEnemies.OnValueChanged += OnMissionTelemetryChanged;
                GameManager.Instance.missionAlivePlayers.OnValueChanged += OnMissionTelemetryChanged;
                GameManager.Instance.missionTotalPlayers.OnValueChanged += OnMissionTelemetryChanged;
            }

            if (IsServer && GameManager.Instance != null)
            {
                GameManager.Instance.teamRating.OnValueChanged += OnRatingChanged;
                GameManager.Instance.campaignCompleted.OnValueChanged += OnCompletionChanged;
                GenerateMissions(missionNumber);
            }

            RefreshMissionModeUI();
        }

        public override void OnNetworkDespawn()
        {
            availableMissions.OnListChanged -= OnMissionsListChanged;
            selectedMissionName.OnValueChanged -= OnSelectedMissionChanged;
            selectedMissionIndex.OnValueChanged -= OnSelectedIndexChanged;

            if (GameManager.Instance != null)
            {
                GameManager.Instance.hasStartedMission.OnValueChanged -= ReactToMissionState;
                GameManager.Instance.isResolvingMission.OnValueChanged -= OnMissionResolvingChanged;
                GameManager.Instance.missionTotalEnemies.OnValueChanged -= OnMissionTelemetryChanged;
                GameManager.Instance.missionCapturedEnemies.OnValueChanged -= OnMissionTelemetryChanged;
                GameManager.Instance.missionAlivePlayers.OnValueChanged -= OnMissionTelemetryChanged;
                GameManager.Instance.missionTotalPlayers.OnValueChanged -= OnMissionTelemetryChanged;
                GameManager.Instance.teamRating.OnValueChanged -= OnRatingChanged;
                GameManager.Instance.campaignCompleted.OnValueChanged -= OnCompletionChanged;
            }
        }

        private void OnMissionsListChanged(NetworkListEvent<MissionData> changeEvent)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null || (!gm.hasStartedMission.Value && !gm.IsResolvingMission))
            {
                RebuildCardsUI();
            }
        }

        private void OnRatingChanged(int previous, int current) => GenerateMissions(missionNumber);
        private void OnCompletionChanged(bool previous, bool current) => GenerateMissions(missionNumber);
        private void OnMissionTelemetryChanged(int previous, int current) => RefreshActiveMissionStats();

        private void Update()
        {
            if (activeMissionPanel == null || !activeMissionPanel.activeSelf) return;
            RefreshActiveMissionTimer(force: false);
        }

        private void OnSelectedIndexChanged(int previous, int current)
        {
            foreach (WorldCard card in visibleCards) card.RefreshSelection(current);
        }

        private void OnSelectedMissionChanged(FixedString64Bytes previousValue, FixedString64Bytes newValue)
        {
            UpdateSelectedMissionUI(newValue);
            if (audioSource != null && !newValue.IsEmpty)
            {
                audioSource.Play();
            }
        }

        private void ReactToMissionState(bool oldState, bool isStarted)
        {
            if (IsServer && oldState && !isStarted)
            {
                selectedMissionIndex.Value = -1;
                selectedMissionName.Value = default;
                GameManager.Instance?.ClearSelectedMissionServer();
                availableMissions.Clear();

                if (GameManager.Instance != null && !GameManager.Instance.IsResolvingMission)
                {
                    GenerateMissions(missionNumber);
                }
            }

            RefreshMissionModeUI();
        }

        private void OnMissionResolvingChanged(bool oldState, bool isResolving)
        {
            if (IsServer && oldState && !isResolving && GameManager.Instance != null &&
                !GameManager.Instance.hasStartedMission.Value)
            {
                GenerateMissions(missionNumber);
            }

            RefreshMissionModeUI();
        }

        private void RefreshMissionModeUI()
        {
            GameManager gm = GameManager.Instance;
            bool isStarted = gm != null && gm.hasStartedMission.Value;
            bool isResolving = !isStarted && gm != null && gm.IsResolvingMission;
            bool canChoose = !isStarted && !isResolving;

            if (cardParent != null) cardParent.gameObject.SetActive(canChoose);
            if (activeMissionPanel != null) activeMissionPanel.SetActive(isStarted);
            if (resolvingPanel != null) resolvingPanel.SetActive(isResolving);

            if (currentRealmLabel != null)
            {
                currentRealmLabel.text = isStarted
                    ? "Active realm"
                    : isResolving
                        ? "Portal status"
                        : "Selected realm";
            }

            if (sectionHeaderLabel != null)
            {
                sectionHeaderLabel.text = isStarted
                    ? "Info:"
                    : isResolving
                        ? "Closing previous realm... Please wait"
                        : "Available realms";
            }

            displayedMissionSeconds = int.MinValue;

            if (isStarted)
            {
                RefreshActiveMissionStats();
                RefreshActiveMissionTimer(force: true);
            }

            UpdateSelectedMissionUI(selectedMissionName.Value);

            if (canChoose)
            {
                RebuildCardsUI();
            }
            else
            {
                ClearUI();
            }
        }

        private void RefreshActiveMissionStats()
        {
            GameManager gm = GameManager.Instance;
            int totalEnemies = gm != null ? gm.missionTotalEnemies.Value : 0;
            int captured = gm != null ? gm.missionCapturedEnemies.Value : 0;
            float avgDanger = 0f;

            int idx = selectedMissionIndex.Value;
            if (availableMissions != null && idx >= 0 && idx < availableMissions.Count)
            {
                MissionData selected = availableMissions[idx];
                if (totalEnemies <= 0) totalEnemies = selected.EnemiesCount;
                avgDanger = selected.AverageDanger;
            }

            captured = Mathf.Clamp(captured, 0, Mathf.Max(0, totalEnemies));

            if (activeEnemiesValueText != null)
            {
                activeEnemiesValueText.SetText("{0}", totalEnemies);
            }

            if (activeCapturedSubtext != null)
            {
                activeCapturedSubtext.SetText("CAPTURED: {0} / {1}", (float)captured, (float)totalEnemies);
            }

            if (activeDangerValueText != null)
            {
                activeDangerValueText.SetText("{0:1}", avgDanger);
            }

            if (activeDangerSubtext != null)
            {
                activeDangerSubtext.text = avgDanger switch
                {
                    < 1.5f => "DANGER: LOW",
                    < 2.5f => "DANGER: AVARAGE",
                    < 3.5f => "DANGER: HIGH",
                    _ => "DANGER: EXTREME"
                };
            }

            int totalPlayers = gm != null ? Mathf.Max(0, gm.missionTotalPlayers.Value) : 0;
            int alivePlayers = gm != null ? Mathf.Clamp(gm.missionAlivePlayers.Value, 0, totalPlayers) : 0;

            if (activeSquadValueText != null)
            {
                activeSquadValueText.SetText("{0} / {1}", (float)alivePlayers, (float)totalPlayers);
                if (totalPlayers > 0 && alivePlayers == totalPlayers)
                {
                    activeSquadValueText.color = StatusSafeColor;
                }
                else if (alivePlayers == 0 || (totalPlayers > 1 && alivePlayers == 1))
                {
                    activeSquadValueText.color = StatusDangerColor;
                }
                else
                {
                    activeSquadValueText.color = StatusWarnColor;
                }
            }

            if (activeSquadSubtext != null)
            {
                if (totalPlayers == 0 || alivePlayers == totalPlayers)
                {
                    activeSquadSubtext.text = "ALL ALIVE, so far";
                }
                else if (alivePlayers == 0)
                {
                    activeSquadSubtext.text = "TEAM DIED, sad";
                }
                else
                {
                    activeSquadSubtext.SetText("{0} DEAD", totalPlayers - alivePlayers);
                }
            }
        }

        private void RefreshActiveMissionTimer(bool force)
        {
            GameManager gm = GameManager.Instance;
            bool missionActive = gm != null && gm.IsSpawned && gm.hasStartedMission.Value;
            int remaining = missionActive ? Mathf.Max(0, gm.MissionSecondsRemaining) : 0;
            int duration = gm != null ? Mathf.Max(60, gm.missionDurationSeconds.Value) : 720;
            if (remaining > duration) duration = remaining;

            float instability = 0f;
            if (missionActive && duration > 0)
            {
                float fracRemaining = Mathf.Clamp01((float)remaining / duration);
                instability = 1f - fracRemaining;
                if (remaining <= CriticalThresholdSeconds)
                {
                    float critBoost = Mathf.Lerp(0.84f, 1.0f, 1f - Mathf.Clamp01((float)remaining / CriticalThresholdSeconds));
                    instability = Mathf.Max(instability, critBoost);
                }
            }

            bool isCritical = missionActive && remaining <= CriticalThresholdSeconds;
            bool isWarning = missionActive && !isCritical && remaining <= WarningThresholdSeconds;
            float critPulse = 0.72f + 0.28f * Mathf.Sin(Time.time * 12f);

            if (portalTimeScaleSegments != null && portalTimeScaleSegments.Length > 0)
            {
                int count = portalTimeScaleSegments.Length;
                for (int i = 0; i < count; i++)
                {
                    UnityEngine.UI.Image seg = portalTimeScaleSegments[i];
                    if (seg == null) continue;

                    float segT = count > 1 ? (float)i / (count - 1) : 0f;
                    Color baseCol = Player.Equipment.Dosimeter.Dosimeter.EvaluateScaleColor(segT);
                    bool reached = missionActive && segT <= instability + 0.03f;
                    float brightness = reached ? 1.0f : 0.24f;
                    if (reached && segT >= 0.78f && instability >= 0.80f)
                    {
                        brightness *= critPulse;
                    }
                    seg.color = new Color(baseCol.r * brightness, baseCol.g * brightness, baseCol.b * brightness, 1f);
                }
            }

            if (portalTimerText != null)
            {
                if (force || remaining != displayedMissionSeconds)
                {
                    int mins = remaining / 60;
                    int secs = remaining % 60;
                    portalTimerText.SetText("{0:00}:{1:00}", (float)mins, (float)secs);
                }

                if (isCritical)
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 11f);
                    portalTimerText.color = Color.Lerp(StatusDangerColor, StatusDangerPulseColor, pulse);
                }
                else if (isWarning)
                {
                    portalTimerText.color = StatusWarnColor;
                }
                else
                {
                    portalTimerText.color = StatusSafeColor;
                }
            }

            displayedMissionSeconds = remaining;
        }

        private void UpdateSelectedMissionUI(FixedString64Bytes missionName)
        {
            if (currentMissionText == null) return;

            GameManager gm = GameManager.Instance;
            if (gm != null && !gm.hasStartedMission.Value && gm.IsResolvingMission)
            {
                currentMissionText.text = "CLOSING...";
                currentMissionText.color = StatusWarnColor;
                return;
            }

            if (missionName.IsEmpty)
            {
                currentMissionText.text = "NONE";
                currentMissionText.color = noMissionColor;
            }
            else
            {
                currentMissionText.text = missionName.ToString();
                currentMissionText.color = selectedMissionColor;
            }
        }

        private void RebuildCardsUI()
        {
            ClearUI();

            for (int i = 0; i < availableMissions.Count; i++)
            {
                var mission = availableMissions[i];
                var cardObj = Instantiate(cardPrefab, cardParent);
                if (cardObj.TryGetComponent<WorldCard>(out var card))
                {
                    card.Setup(this, i, mission.missionName, mission.EnemiesCount, mission.AverageDanger);
                    card.RefreshSelection(selectedMissionIndex.Value);
                    visibleCards.Add(card);
                }
            }
        }

        private void ClearUI()
        {
            visibleCards.Clear();
            for (int i = cardParent.childCount - 1; i >= 0; i--)
            {
                Destroy(cardParent.GetChild(i).gameObject);
            }
        }

        private void GenerateMissions(int capacity)
        {
            var manager = GameManager.Instance;
            if (!IsServer || manager == null || manager.hasStartedMission.Value || manager.IsResolvingMission) return;
            bool finalMission = CampaignProgression.RequiresFinalMission(manager.teamRating.Value,
                manager.campaignCompleted.Value);
            if (!finalMission && (availableWorlds == null || availableWorlds.Length == 0))
            {
                Debug.LogError("[WorldChooser] availableWorlds is empty!");
                return;
            }

            selectedMissionIndex.Value = -1;
            selectedMissionName.Value = default;
            manager.ClearSelectedMissionServer();
            availableMissions.Clear();

            int currentRating = manager.teamRating.Value;
            if (finalMission) capacity = 1;

            for (int i = 0; i < capacity; i++)
            {
                var missionName = new FixedString64Bytes(finalMission
                    ? CampaignProgression.FinalMissionName
                    : availableWorlds[Random.Range(0, availableWorlds.Length)]);

                int difficultyStep = Mathf.Max(1, currentRating + i - 1);
                var dangerLevels = manager.MissionSpawner.CreateMissionDangers(difficultyStep, finalMission, missionName.ToString());
                if (dangerLevels.Length == 0) continue;

                availableMissions.Add(new MissionData
                {
                    missionName = missionName,
                    dangerLevels = dangerLevels,
                });
            }
        }

        // Client sends only the mission index — the server looks up dangerLevels from
        // its own authoritative availableMissions list, avoiding ILPP serialization issues
        // with FixedList32Bytes<int> as an RPC parameter.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void SetMissionServerRpc(int missionIndex)
        {
            if (!IsServer || GameManager.Instance == null || GameManager.Instance.hasStartedMission.Value ||
                GameManager.Instance.IsResolvingMission) return;

            if (missionIndex < 0 || missionIndex >= availableMissions.Count)
            {
                Debug.LogWarning($"[WorldChooser] Mission index '{missionIndex}' is not valid.");
                return;
            }

            var mission = availableMissions[missionIndex];
            GameManager.Instance.SetSelectedMissionServer(mission.missionName.ToString(), mission.dangerLevels);
            selectedMissionName.Value = mission.missionName;
            selectedMissionIndex.Value = missionIndex;
        }
    }
}
