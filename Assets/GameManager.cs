using Base.Shop;
using Enemy;
using FileSystem.Scripts;
using Game;
using Player;
using Player.Movement;
using Portals;
using Steam;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public class GameManager : NetworkBehaviour
{
    public Vector3 spawnPoint = new(0f, -48f, 0f);
    public float baseRadius = 20f;
    public int defaultMissionTime = 720;
    public int maxTimeSpread = 240;

    public NetworkVariable<int> teamRating = new(3, writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<int> lossRating = new(0, writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<int> teamMoney = new(300, writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<bool> hasStartedMission = new(false, writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<bool> campaignCompleted = new(false, writePerm: NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<uint> discoveredEnemiesMask = new(0u,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<bool> endReturnLocked = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<bool> isResolvingMission = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<bool> hasSelectedMission = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> missionTotalEnemies = new(0,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> missionCapturedEnemies = new(0,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> missionDurationSeconds = new(720,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> missionAlivePlayers = new(0,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public readonly NetworkVariable<int> missionTotalPlayers = new(0,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);


    private readonly NetworkVariable<double> missionDeadline = new(0d);
    public int MissionSecondsRemaining => IsSpawned && hasStartedMission.Value
        ? (int)System.Math.Max(0d, System.Math.Ceiling(missionDeadline.Value - NetworkManager.ServerTime.Time))
        : 0;

    public Scene missionScene;
    public string missionName = string.Empty;
    // Pre-rolled danger tier per enemy, set when the team selects a mission.
    public FixedList32Bytes<int> dangerLevels;

    public List<Enemy.Enemy> activeEnemies = new();

    public SaveFile currentSave;

    public static GameManager Instance = null;

    private EnemySpawner spawner;
    private Coroutine stopMissionRoutine;
    private Coroutine spawnMissionEnemiesRoutine;
    private Coroutine environmentGiRoutine;
    private readonly Dictionary<ulong, Coroutine> lobbyRespawnRoutines = new();
    private const float LobbyRespawnDelay = 5f;
    private readonly List<Enemy.Enemy> missionTargets = new();
    private readonly List<NetworkObject> itemCleanupBuffer = new();
    private int capturedTargetCount;
    private bool missionEnemiesReady;
    private PortalManager subscribedPortalManager;
    private Scene activeProbeScene;
    private Scene cachedLobbyScene;
    private Camera trackedPlayerCamera;
    private float authoredPlayerFarClipPlane = 2000f;
    private bool playerCameraClampedToBase;
    private bool playerCameraCustomCullingActive;
    private static readonly List<Terrain> ActiveTerrainsBuffer = new();
    private readonly List<Terrain> suppressedFoliageTerrains = new();

    // Lobby base occupies Y in [-50.1, -39.8] (3D diagonal ~37.6m), while all additive
    // mission geometry and upper portal objects sit at Y >= -7.0.
    private const float BaseCeilingCullPlaneY = -25f;
    private const float BaseFarClipPlane = 42f;

    public bool IsResolvingMission => stopMissionRoutine != null || isResolvingMission.Value;
    public bool HasSelectedMission => IsSpawned ? hasSelectedMission.Value : !string.IsNullOrEmpty(missionName);
    public static event System.Action FinalTargetsCaptured;
    public EnemySpawner MissionSpawner => spawner;

    #region Unity Lifecycle

    private void Awake()
    {
        SetupSingleton();
        DontDestroyOnLoad(gameObject);

        spawner = GetComponent<EnemySpawner>();
        RefreshCachedLobbyScene();
        ConfigureProbeStreaming();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnAnySceneLoaded;
        SceneManager.sceneUnloaded += OnAnySceneUnloaded;
        RefreshCachedLobbyScene();
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnAnySceneLoaded;
        SceneManager.sceneUnloaded -= OnAnySceneUnloaded;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        CancelMissionStartupRoutines();
        RestoreSuppressedTerrains();
        RestoreTrackedPlayerCamera();
    }

    public override void OnDestroy()
    {
        RestoreSuppressedTerrains();
        RestoreTrackedPlayerCamera();
        base.OnDestroy();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        SetupInputHandlers();
        EnsurePortalSubscription();
        ConfigureProbeStreaming();
        if (IsServer)
        {
            isResolvingMission.Value = stopMissionRoutine != null;
            hasSelectedMission.Value = !string.IsNullOrEmpty(missionName);
            NetworkManager.OnClientConnectedCallback += OnClientConnected;
            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
            RefreshSquadCountsServer();
            if (NetworkManager.SceneManager != null)
            {
                NetworkManager.SceneManager.OnLoadEventCompleted += OnMissionTransitionCompleted;
                NetworkManager.SceneManager.OnUnloadEventCompleted += OnMissionTransitionCompleted;
            }
        }
        if (IsClient && !IsServer && NetworkManager.SceneManager != null)
        {
            NetworkManager.SceneManager.OnLoadComplete += OnClientSceneLoaded;
            NetworkManager.SceneManager.OnUnloadComplete += OnClientSceneUnloaded;
        }
        // Initial synchronization via ReadField does not fire OnValueChanged in Netcode.
        // Explicitly trigger OnValueChanged on spawn so UI and listeners receive synced values.
        teamMoney.OnValueChanged?.Invoke(teamMoney.Value, teamMoney.Value);
        teamRating.OnValueChanged?.Invoke(teamRating.Value, teamRating.Value);
        campaignCompleted.OnValueChanged?.Invoke(campaignCompleted.Value, campaignCompleted.Value);
        discoveredEnemiesMask.OnValueChanged?.Invoke(discoveredEnemiesMask.Value, discoveredEnemiesMask.Value);
    }

    public override void OnNetworkDespawn()
    {
        CleanupInputHandlers();
        ClearPortalSubscription();
        if (NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= OnClientConnected;
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        }
        if (stopMissionRoutine != null) StopCoroutine(stopMissionRoutine);
        stopMissionRoutine = null;
        CancelMissionStartupRoutines();
        missionName = string.Empty;
        CancelAllLobbyRespawns();
        ClearMissionTargets();
        if (NetworkManager != null && NetworkManager.SceneManager != null)
        {
            NetworkManager.SceneManager.OnLoadComplete -= OnSceneLoaded;
            NetworkManager.SceneManager.OnLoadComplete -= OnClientSceneLoaded;
            NetworkManager.SceneManager.OnUnloadComplete -= OnClientSceneUnloaded;
            NetworkManager.SceneManager.OnLoadEventCompleted -= OnMissionTransitionCompleted;
            NetworkManager.SceneManager.OnUnloadEventCompleted -= OnMissionTransitionCompleted;
        }
        missionSceneTransitionInProgress = false;
        currentSceneName = null;
        base.OnNetworkDespawn();
    }

    #endregion

    #region Initialization

    private void SetupSingleton()
    {
        if (Instance == null)
            Instance = this;
        else
        {
            Destroy(gameObject);
            return;
        }
    }

    private void SetupInputHandlers()
    {
        hasStartedMission.OnValueChanged += OnMissionStatusChanged;
    }

    private void CleanupInputHandlers()
    {
        hasStartedMission.OnValueChanged -= OnMissionStatusChanged;
    }
    #endregion

    private void OnMissionStatusChanged(bool oldValue, bool newValue)
    {
        if (newValue)
        {
            Debug.Log("---MissionManager: Start Mission.");
            StartMission();
        }
        else
        {
            Debug.Log($"---MissionManager: End Mission, Rating before: {teamRating.Value}.");
            StopMission();
        }
    }

    private void OnClientConnected(ulong clientId)
    {
        RefreshSquadCountsServer();
    }

    private void OnClientDisconnected(ulong clientId)
    {
        CancelLobbyRespawn(clientId);
        RefreshSquadCountsServer(clientId);
        if (hasStartedMission.Value) CheckForTeamWipeServer(clientId);
    }

    private void RefreshSquadCountsServer(ulong? departingClientId = null)
    {
        if (!IsSpawned || !IsServer || NetworkManager == null || NetworkManager.ShutdownInProgress) return;
        int total = 0;
        int alive = 0;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.ClientId == departingClientId) continue;
            total++;
            if (client.PlayerObject != null &&
                client.PlayerObject.TryGetComponent<Human>(out var human) &&
                !human.isDead.Value)
            {
                alive++;
            }
        }
        missionTotalPlayers.Value = total;
        missionAlivePlayers.Value = alive;
    }

    public void CheckForTeamWipeServer(ulong? departingClientId = null)
    {
        if (!IsSpawned || !IsServer || NetworkManager.ShutdownInProgress || IsResolvingMission || !hasStartedMission.Value) return;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.ClientId != departingClientId && client.PlayerObject != null &&
                client.PlayerObject.TryGetComponent<Human>(out var human) && !human.isDead.Value) return;
        }
        BeginStopMission(false, true);
    }

    #region MissionRpc

    public void SetSelectedMissionServer(string selectedName, FixedList32Bytes<int> selectedDangerLevels)
    {
        if (!IsServer) return;
        missionName = selectedName ?? string.Empty;
        dangerLevels = selectedDangerLevels;
        if (IsSpawned) hasSelectedMission.Value = !string.IsNullOrEmpty(missionName);
    }

    public void ClearSelectedMissionServer()
    {
        if (!IsServer) return;
        missionName = string.Empty;
        if (IsSpawned) hasSelectedMission.Value = false;
    }

    public void StartMissionServer()
    {
        if (!IsServer || hasStartedMission.Value || IsResolvingMission) return;
        if (string.IsNullOrEmpty(missionName)) return;
        if (CampaignProgression.RequiresFinalMission(teamRating.Value, campaignCompleted.Value) &&
            missionName != CampaignProgression.FinalMissionName) return;
        if (!TryLoadWorld(missionName)) return;

        ClearMissionTargets();
        endReturnLocked.Value = missionName == CampaignProgression.FinalMissionName;

        //Spawn Monsters

        CancelAllLobbyRespawns();
        RevivePlayers();
        RefreshSquadCountsServer();

        //Stop Lobby Connections
        if (SteamManager.Instance.CurrentLobby != null)
            SteamManager.Instance.CurrentLobby.Value.SetJoinable(false);

        int duration = Random.Range(defaultMissionTime - maxTimeSpread, defaultMissionTime + maxTimeSpread);
        missionDurationSeconds.Value = Mathf.Max(60, duration);
        missionTotalEnemies.Value = dangerLevels.Length;
        missionCapturedEnemies.Value = 0;
        missionDeadline.Value = NetworkManager.ServerTime.Time + duration;

        hasStartedMission.Value = true;
    }

    public void StopMissionServer()
    {
        if (hasStartedMission.Value) BeginStopMission(false);
    }

    private void BeginStopMission(bool timeExpired, bool teamWiped = false)
    {
        if (!IsServer || !hasStartedMission.Value || stopMissionRoutine != null) return;
        CancelSpawnMissionEnemiesRoutine();
        if (IsSpawned) isResolvingMission.Value = true;
        stopMissionRoutine = StartCoroutine(StopMissionClock(timeExpired, teamWiped));
    }

    private IEnumerator StopMissionClock(bool timeExpired, bool teamWiped)
    {
        bool returnedToBase = !teamWiped && HasLivingPlayerAtBase();
        bool missionSuccessful = missionEnemiesReady && missionTargets.Count == dangerLevels.Length &&
            CampaignProgression.IsMissionSuccessful(dangerLevels.Length, capturedTargetCount, returnedToBase);
        bool completedFinalMission = missionSuccessful && missionName == CampaignProgression.FinalMissionName;
        int tempRating = CampaignProgression.CalculateRating(teamRating.Value, missionSuccessful, !returnedToBase);

        endReturnLocked.Value = false;
        KillEnemies();


        //stop the mission (turn off the portals)
        ClearSelectedMissionServer();
        missionTotalEnemies.Value = 0;
        missionCapturedEnemies.Value = 0;
        hasStartedMission.Value = false;
        yield return new WaitForSeconds(4f);


        teamRating.Value = tempRating;

        //kill players out of base
        KillOutOfRangePlayers(timeExpired);

        DestroyOutOfRangeItems();
        PreserveItemsBroughtToBase();

        //unload world
        yield return UnloadWorld();


        //revive
        RevivePlayers();

        Shop.Instance?.EnsureFreeLeafBlowerServer();

        if (completedFinalMission) campaignCompleted.Value = true;
        if (currentSave != null) BroadcastAutosaveResultRpc(currentSave.Save());
        ClearMissionTargets();

        //Resume Lobby Connections
        if (SteamManager.Instance.CurrentLobby != null)
            SteamManager.Instance.CurrentLobby.Value.SetJoinable(true);

        stopMissionRoutine = null;
        if (IsSpawned) isResolvingMission.Value = false;
    }

    #endregion

    private void RevivePlayers()
    {
        foreach (var player in NetworkManager.Singleton.ConnectedClientsList)
        {
            RevivePlayer(player);
        }
    }

    private void RevivePlayer(NetworkClient player)
    {
        if (player == null || player.PlayerObject == null) return;

        Debug.Log($"---Mission: Reviving player: {player.ClientId}");
        if (player.PlayerObject.TryGetComponent<Human>(out var human))
        {
            if (human.isDead.Value)
            {
                human.isDead.Value = false;
                human.Teleport(spawnPoint);
            }
            human.entityHealth.Value = human.dangerLevel;
        }
        RefreshSquadCountsServer();
    }

    public void HandlePlayerDeathServer(Human human)
    {
        if (!IsSpawned || !IsServer || NetworkManager.ShutdownInProgress || human == null || !human.IsSpawned) return;
        RefreshSquadCountsServer();
        if (!hasStartedMission.Value)
        {
            if (IsResolvingMission) return;
            ScheduleLobbyRespawnServer(human.OwnerClientId);
        }
        else
        {
            CheckForTeamWipeServer();
        }
    }

    private void ScheduleLobbyRespawnServer(ulong clientId)
    {
        CancelLobbyRespawn(clientId);
        lobbyRespawnRoutines[clientId] = StartCoroutine(LobbyRespawnRoutine(clientId));
    }

    private IEnumerator LobbyRespawnRoutine(ulong clientId)
    {
        yield return new WaitForSeconds(LobbyRespawnDelay);
        lobbyRespawnRoutines.Remove(clientId);
        if (!IsSpawned || !IsServer || NetworkManager == null || NetworkManager.ShutdownInProgress ||
            hasStartedMission.Value || IsResolvingMission)
        {
            yield break;
        }
        if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client))
        {
            RevivePlayer(client);
        }
    }

    private void CancelLobbyRespawn(ulong clientId)
    {
        if (lobbyRespawnRoutines.TryGetValue(clientId, out Coroutine routine))
        {
            if (routine != null) StopCoroutine(routine);
            lobbyRespawnRoutines.Remove(clientId);
        }
    }

    private void CancelAllLobbyRespawns()
    {
        foreach (var routine in lobbyRespawnRoutines.Values)
        {
            if (routine != null) StopCoroutine(routine);
        }
        lobbyRespawnRoutines.Clear();
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void BroadcastAutosaveResultRpc(bool succeeded)
    {
        SaveGameButton.NotifySaveCompleted(succeeded);
    }
    public void RegisterMissionEnemy(Enemy.Enemy enemy)
    {
        if (!IsServer || enemy == null || missionTargets.Contains(enemy)) return;
        activeEnemies.Add(enemy);
        missionTargets.Add(enemy);
        enemy.CapturedServer += OnMissionTargetCaptured;
        enemy.isDead.OnValueChanged += OnMissionTargetDeathChanged;
    }

    private void OnMissionTargetCaptured(Entity target, NetworkObject cage)
    {
        if (IsServer && target is Enemy.Enemy capturedEnemy)
        {
            DiscoverEnemyServer(capturedEnemy.BestiaryId);
        }

        if (!IsServer || !hasStartedMission.Value || IsResolvingMission) return;
        target.CapturedServer -= OnMissionTargetCaptured;
        capturedTargetCount++;
        missionCapturedEnemies.Value = capturedTargetCount;
        if (missionName == CampaignProgression.FinalMissionName && missionEnemiesReady &&
            capturedTargetCount == dangerLevels.Length)
            NotifyFinalCaptureClientRpc();
    }

    public bool IsEnemyDiscovered(BestiaryEnemyId id) =>
        BestiaryProgression.IsDiscovered(discoveredEnemiesMask.Value, id);

    public int DiscoveredEnemyCount =>
        BestiaryProgression.CountDiscovered(discoveredEnemiesMask.Value);

    public void DiscoverEnemyServer(BestiaryEnemyId id)
    {
        if (!IsServer || !IsSpawned || id == BestiaryEnemyId.None) return;
        uint updated = BestiaryProgression.AddDiscovered(discoveredEnemiesMask.Value, id);
        if (updated != discoveredEnemiesMask.Value)
        {
            discoveredEnemiesMask.Value = updated;
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void ReportEnemyEncounteredServerRpc(NetworkObjectReference enemyRef, RpcParams rpcParams = default)
    {
        if (!IsServer || !IsSpawned || NetworkManager == null) return;

        ulong senderId = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.TryGetValue(senderId, out NetworkClient client) ||
            client.PlayerObject == null ||
            !client.PlayerObject.TryGetComponent<Human>(out Human human) ||
            human.isDead.Value)
        {
            return;
        }

        if (!enemyRef.TryGet(out NetworkObject enemyNetObj) || enemyNetObj == null || !enemyNetObj.IsSpawned)
            return;
        if (!enemyNetObj.TryGetComponent<Enemy.Enemy>(out Enemy.Enemy enemy) || !enemy.CanBeDiscoveredBySight)
            return;

        BestiaryEnemyId id = enemy.BestiaryId;
        if (id == BestiaryEnemyId.None || IsEnemyDiscovered(id)) return;

        const float maxServerVerifyDistance = 28f;
        if ((enemy.transform.position - human.transform.position).sqrMagnitude >
            maxServerVerifyDistance * maxServerVerifyDistance)
        {
            return;
        }

        DiscoverEnemyServer(id);
    }

    [ClientRpc]
    private void NotifyFinalCaptureClientRpc()
    {
        if (IsClient) FinalTargetsCaptured?.Invoke();
    }

    private void OnMissionTargetDeathChanged(bool previous, bool current)
    {
        if (current) TryUnlockEndReturn();
    }

    private void TryUnlockEndReturn()
    {
        if (!IsServer || !endReturnLocked.Value || !hasStartedMission.Value || IsResolvingMission ||
            !missionEnemiesReady || missionTargets.Count == 0 || missionTargets.Count != dangerLevels.Length) return;

        foreach (Enemy.Enemy target in missionTargets)
        {
            if (target != null && !target.isDead.Value) return;
        }
        endReturnLocked.Value = false;
    }

    private void ClearMissionTargets()
    {
        foreach (Enemy.Enemy target in missionTargets)
        {
            if (target == null) continue;
            target.CapturedServer -= OnMissionTargetCaptured;
            target.isDead.OnValueChanged -= OnMissionTargetDeathChanged;
        }
        missionTargets.Clear();
        capturedTargetCount = 0;
        missionEnemiesReady = false;
        if (IsSpawned && IsServer)
        {
            missionCapturedEnemies.Value = 0;
        }
    }

    private bool HasLivingPlayerAtBase()
    {
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.PlayerObject != null && client.PlayerObject.TryGetComponent<Human>(out var human) &&
                !human.isDead.Value && IsWithinBaseRange(human.transform.position)) return true;
        }
        return false;
    }

    private void StartMission()
    {
        //Open Portal
        PortalManager.Instance.isForward = true;
        PortalManager.Instance.ChangeState(true);
    }

    private void StopMission()
    {
        //Close portal
        PortalManager.Instance.ChangeState(false);
    }

    #region World Manager

    private string currentSceneName;
    private bool missionSceneTransitionInProgress;

    private bool TryLoadWorld(string sceneToLoad)
    {
        if (currentSceneName != null || NetworkManager.SceneManager == null) return false;
        var status = NetworkManager.SceneManager.LoadScene(sceneToLoad, LoadSceneMode.Additive);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogWarning($"Could not start mission scene {sceneToLoad}: {status}.");
            return false;
        }

        currentSceneName = sceneToLoad;
        missionSceneTransitionInProgress = true;
        NetworkManager.SceneManager.OnLoadComplete += OnSceneLoaded;
        return true;
    }

    private void OnMissionTransitionCompleted(string sceneName, LoadSceneMode mode,
        List<ulong> completed, List<ulong> timedOut)
    {
        if (sceneName == currentSceneName)
            missionSceneTransitionInProgress = false;
    }

    private void OnSceneLoaded(ulong conn, string sceneName, LoadSceneMode mode)
    {
        if (!IsServer || conn != NetworkManager.ServerClientId || sceneName != currentSceneName ||
            mode != LoadSceneMode.Additive) return;
        Scene loadedScene = SceneManager.GetSceneByName(sceneName);
        if (!loadedScene.IsValid() || !loadedScene.isLoaded) return;
        NetworkManager.Singleton.SceneManager.OnLoadComplete -= OnSceneLoaded;
        if (!hasStartedMission.Value || IsResolvingMission) return;
        if (loadedScene.IsValid())
        {
            missionScene = loadedScene;

            // Must set active scene BEFORE spawning enemies so that
            // NavMesh.SamplePosition queries the mission scene's NavMesh,
            // not the still-active Lobby scene.
            SceneManager.SetActiveScene(loadedScene);
            UpdateLocalSceneRpc(sceneName);
        }

        CancelSpawnMissionEnemiesRoutine();
        spawnMissionEnemiesRoutine = StartCoroutine(SpawnMissionEnemiesStaggeredRoutine(
            sceneName,
            sceneName == CampaignProgression.FinalMissionName));
    }

    private IEnumerator SpawnMissionEnemiesStaggeredRoutine(string sceneName, bool finalMission)
    {
        // Let scene activation settle before running NavMesh queries and instantiating monsters.
        yield return null;

        if (!IsServer || !hasStartedMission.Value || IsResolvingMission ||
            !missionScene.IsValid() || !missionScene.isLoaded)
        {
            spawnMissionEnemiesRoutine = null;
            yield break;
        }

        if (SceneManager.GetActiveScene() != missionScene)
        {
            SceneManager.SetActiveScene(missionScene);
        }

        if (!spawner.TryPrepareSpawnPlan(dangerLevels, finalMission, sceneName,
            out GameObject[] prefabs, out Vector3[] positions))
        {
            spawnMissionEnemiesRoutine = null;
            Debug.LogError("Mission target setup failed; returning to the base without awarding progress.");
            BeginStopMission(false);
            yield break;
        }

        for (int i = 0; i < prefabs.Length; i++)
        {
            if (!IsServer || !hasStartedMission.Value || IsResolvingMission ||
                !missionScene.IsValid() || !missionScene.isLoaded)
            {
                spawnMissionEnemiesRoutine = null;
                yield break;
            }

            spawner.SpawnPreparedEnemy(prefabs[i], positions[i]);
            if (i + 1 < prefabs.Length)
            {
                yield return null;
            }
        }

        missionEnemiesReady = true;
        spawnMissionEnemiesRoutine = null;
        TryUnlockEndReturn();
    }

    private void CancelSpawnMissionEnemiesRoutine()
    {
        if (spawnMissionEnemiesRoutine != null)
        {
            StopCoroutine(spawnMissionEnemiesRoutine);
            spawnMissionEnemiesRoutine = null;
        }
    }

    private void CancelMissionStartupRoutines()
    {
        CancelSpawnMissionEnemiesRoutine();
        if (environmentGiRoutine != null)
        {
            StopCoroutine(environmentGiRoutine);
            environmentGiRoutine = null;
        }
    }

    private void ScheduleEnvironmentGiUpdate()
    {
        if (!isActiveAndEnabled) return;
        if (environmentGiRoutine != null) return;
        environmentGiRoutine = StartCoroutine(DeferredEnvironmentGiUpdateRoutine());
    }

    private IEnumerator DeferredEnvironmentGiUpdateRoutine()
    {
        yield return null;
        environmentGiRoutine = null;
        DynamicGI.UpdateEnvironment();
    }

    private void ApplyMissionSceneActive(Scene loadedScene)
    {
        if (!loadedScene.IsValid() || !loadedScene.isLoaded) return;
        missionScene = loadedScene;
        if (SceneManager.GetActiveScene() != loadedScene)
        {
            SceneManager.SetActiveScene(loadedScene);
        }
        EnsurePortalSubscription();
        SyncLocalPlayerProbeScene();
        ScheduleEnvironmentGiUpdate();
    }

    private void RestoreLobbySceneActive()
    {
        missionScene = default;
        Scene lobbyScene = SceneManager.GetSceneByName("Lobby");
        if (lobbyScene.IsValid() && lobbyScene.isLoaded)
        {
            if (SceneManager.GetActiveScene() != lobbyScene)
            {
                SceneManager.SetActiveScene(lobbyScene);
            }
            SetActiveProbeScene(lobbyScene);
        }
        ScheduleEnvironmentGiUpdate();
    }

    private void EnsurePortalSubscription()
    {
        PortalManager portalManager = PortalManager.Instance;
        if (portalManager == null || subscribedPortalManager == portalManager) return;

        ClearPortalSubscription();
        subscribedPortalManager = portalManager;
        subscribedPortalManager.OnTeleport += OnLocalPortalTeleport;
    }

    private void ClearPortalSubscription()
    {
        if (subscribedPortalManager != null)
        {
            subscribedPortalManager.OnTeleport -= OnLocalPortalTeleport;
            subscribedPortalManager = null;
        }
    }

    private void OnLocalPortalTeleport(Human human, bool isForward)
    {
        if (human == null || !human.IsOwner) return;
        // isForward == false means the player just entered the mission; true means returned to Lobby.
        Scene targetScene = isForward ? SceneManager.GetSceneByName("Lobby") : missionScene;
        SetActiveProbeScene(targetScene);
    }

    private void SyncLocalPlayerProbeScene()
    {
        RefreshCachedLobbyScene();
        Camera playerCam = PlayerMovement.Instance != null ? PlayerMovement.Instance.playerCamera : null;
        bool inLobby = playerCam != null
            ? playerCam.transform.position.y < BaseCeilingCullPlaneY - 1f
            : (PortalManager.Instance == null || PortalManager.Instance.isForward);
        Scene targetScene = inLobby ? cachedLobbyScene : missionScene;
        SetActiveProbeScene(targetScene);
    }

    private void OnAnySceneLoaded(Scene scene, LoadSceneMode mode)
    {
        RefreshCachedLobbyScene();
    }

    private void OnAnySceneUnloaded(Scene scene)
    {
        RefreshCachedLobbyScene();
    }

    private void RefreshCachedLobbyScene()
    {
        cachedLobbyScene = SceneManager.GetSceneByName("Lobby");
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (Instance != this || cam == null) return;

        Camera playerCam = PlayerMovement.Instance != null ? PlayerMovement.Instance.playerCamera : null;
        if (playerCam == null)
        {
            if (trackedPlayerCamera != null) RestoreTrackedPlayerCamera();
            return;
        }

        if (trackedPlayerCamera != playerCam)
        {
            RestoreTrackedPlayerCamera();
            trackedPlayerCamera = playerCam;
            authoredPlayerFarClipPlane = playerCam.farClipPlane;
        }

        if (cam != trackedPlayerCamera) return;

        bool lobbyLoaded = cachedLobbyScene.IsValid() && cachedLobbyScene.isLoaded;
        Vector3 camPos = cam.transform.position;
        bool inUndergroundBase = lobbyLoaded && camPos.y < BaseCeilingCullPlaneY - 1f;

        if (lobbyLoaded && missionScene.IsValid() && missionScene.isLoaded)
        {
            SetActiveProbeScene(inUndergroundBase ? cachedLobbyScene : missionScene);
        }

        if (!inUndergroundBase)
        {
            if (playerCameraClampedToBase)
            {
                cam.farClipPlane = authoredPlayerFarClipPlane;
                playerCameraClampedToBase = false;
            }
            if (playerCameraCustomCullingActive)
            {
                cam.ResetCullingMatrix();
                playerCameraCustomCullingActive = false;
            }
            return;
        }

        // Prevent the underground Base camera from culling or rendering the additive mission
        // scene ~48m overhead (renderers, punctual shadow maps and legacy Terrain grass).
        if (!playerCameraClampedToBase || !Mathf.Approximately(cam.farClipPlane, BaseFarClipPlane))
        {
            cam.farClipPlane = BaseFarClipPlane;
            playerCameraClampedToBase = true;
        }

        cam.ResetCullingMatrix();
        playerCameraCustomCullingActive = false;

        Transform camTransform = cam.transform;
        float halfHeight = BaseFarClipPlane * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float halfWidth = halfHeight * cam.aspect;
        Vector3 forward = camTransform.forward;
        Vector3 right = camTransform.right;
        Vector3 up = camTransform.up;
        float maxFrustumY = camPos.y + forward.y * BaseFarClipPlane +
                            Mathf.Abs(right.y) * halfWidth + Mathf.Abs(up.y) * halfHeight;

        if (maxFrustumY > BaseCeilingCullPlaneY)
        {
            float distanceToCeilingPlane = BaseCeilingCullPlaneY - camPos.y;
            Vector4 ceilingPlane = new(0f, -1f, 0f, BaseCeilingCullPlaneY);
            float scale = (2f * cam.nearClipPlane) / distanceToCeilingPlane;
            Matrix4x4 cullingMatrix = cam.cullingMatrix;
            cullingMatrix.SetRow(2, cullingMatrix.GetRow(3) - scale * ceilingPlane);
            cam.cullingMatrix = cullingMatrix;
            playerCameraCustomCullingActive = true;
        }

        RestoreSuppressedTerrains();
        ActiveTerrainsBuffer.Clear();
        Terrain.GetActiveTerrains(ActiveTerrainsBuffer);
        for (int i = 0; i < ActiveTerrainsBuffer.Count; i++)
        {
            Terrain terrain = ActiveTerrainsBuffer[i];
            if (terrain != null && terrain.drawTreesAndFoliage && camPos.y < terrain.transform.position.y - 10f)
            {
                terrain.drawTreesAndFoliage = false;
                suppressedFoliageTerrains.Add(terrain);
            }
        }
    }

    private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (Instance != this || cam != trackedPlayerCamera) return;

        if (playerCameraCustomCullingActive && cam != null)
        {
            cam.ResetCullingMatrix();
            playerCameraCustomCullingActive = false;
        }
        RestoreSuppressedTerrains();
    }

    private void RestoreSuppressedTerrains()
    {
        for (int i = 0; i < suppressedFoliageTerrains.Count; i++)
        {
            Terrain terrain = suppressedFoliageTerrains[i];
            if (terrain != null) terrain.drawTreesAndFoliage = true;
        }
        suppressedFoliageTerrains.Clear();
    }

    private void RestoreTrackedPlayerCamera()
    {
        if (trackedPlayerCamera != null)
        {
            if (playerCameraClampedToBase)
            {
                trackedPlayerCamera.farClipPlane = authoredPlayerFarClipPlane;
            }
            if (playerCameraCustomCullingActive)
            {
                trackedPlayerCamera.ResetCullingMatrix();
            }
        }
        trackedPlayerCamera = null;
        playerCameraClampedToBase = false;
        playerCameraCustomCullingActive = false;
    }

    private static void ConfigureProbeStreaming()
    {
        ProbeReferenceVolume prv = ProbeReferenceVolume.instance;
        if (!prv.isInitialized) return;

        // Avoid Editor's default loadMaxCellsPerFrame=true, which QuickSorts and loads
        // all cells in a single frame on camera rotation or portal APV switches.
        prv.EnableMaxCellStreaming(false);
        prv.SetNumberOfCellsLoadedPerFrame(1);
    }

    private void SetActiveProbeScene(Scene targetScene)
    {
        if (!targetScene.IsValid() || !targetScene.isLoaded || activeProbeScene == targetScene) return;
        if (!ProbeReferenceVolume.instance.isInitialized) return;

        ConfigureProbeStreaming();
        activeProbeScene = targetScene;
        ProbeReferenceVolume.instance.SetActiveScene(targetScene);
    }

    private void OnClientSceneLoaded(ulong clientId, string sceneName, LoadSceneMode mode)
    {
        if (!IsClient || IsServer || clientId != NetworkManager.LocalClientId ||
            mode != LoadSceneMode.Additive || sceneName == "Lobby") return;
        ApplyMissionSceneActive(SceneManager.GetSceneByName(sceneName));
    }

    private void OnClientSceneUnloaded(ulong clientId, string sceneName)
    {
        if (!IsClient || IsServer || clientId != NetworkManager.LocalClientId) return;
        if ((missionScene.IsValid() && missionScene.name == sceneName) || sceneName != "Lobby")
        {
            RestoreLobbySceneActive();
        }
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
    private void UpdateLocalSceneRpc(string sceneName)
    {
        Scene loadedScene = SceneManager.GetSceneByName(sceneName);
        if (loadedScene.IsValid() && loadedScene.isLoaded)
        {
            ApplyMissionSceneActive(loadedScene);
        }
    }

    private void KillEnemies()
    {
        foreach (var enemy in activeEnemies)
        {
            if (enemy != null && enemy.IsSpawned) enemy.isDead.Value = true;
        }
    }

    private void KillOutOfRangePlayers(bool timeExpired)
    {
        foreach (var player in NetworkManager.Singleton.ConnectedClientsList)
        {
            if (player.PlayerObject == null || !player.PlayerObject.TryGetComponent<Human>(out var human) ||
                human.isDead.Value) continue;

            float distanceToSpawn = Vector3.Distance(human.transform.position, spawnPoint);
            if (distanceToSpawn > baseRadius) human.KillForMissionEnd(timeExpired);
        }
        RefreshSquadCountsServer();
    }
    private void DestroyOutOfRangeItems()
    {
        itemCleanupBuffer.Clear();
        foreach (var item in NetworkItemsHandler.Instance.activeSaveables)
        {
            if (item != null && !IsWithinBaseRange(item.transform.position))
            {
                itemCleanupBuffer.Add(item);
            }
        }

        for (int i = 0; i < itemCleanupBuffer.Count; i++)
        {
            itemCleanupBuffer[i].Despawn(true);
        }
        itemCleanupBuffer.Clear();
    }

    private void PreserveItemsBroughtToBase()
    {
        if (missionScene.IsValid() == false) return;

        Scene baseScene = SceneManager.GetSceneByName("Lobby");
        if (baseScene.IsValid() == false)
        {
            Debug.LogError("---MissionManager: Cannot preserve mission items because the base scene is not loaded.");
            return;
        }

        itemCleanupBuffer.Clear();
        foreach (var item in NetworkItemsHandler.Instance.activeSaveables)
        {
            if (item != null
                && item.IsSpawned
                && item.InScenePlaced
                && item.gameObject.scene == missionScene
                && IsWithinBaseRange(item.transform.position))
            {
                itemCleanupBuffer.Add(item);
            }
        }

        for (int i = 0; i < itemCleanupBuffer.Count; i++)
        {
            var item = itemCleanupBuffer[i];
            NetworkObject parentNetworkObject = item.transform.parent?.GetComponentInParent<NetworkObject>();
            NetworkObjectReference parentReference = parentNetworkObject != null
                ? new NetworkObjectReference(parentNetworkObject)
                : default;

            item.TryRemoveParent();
            item.DestroyWithScene = false;
            SceneManager.MoveGameObjectToScene(item.gameObject, baseScene);

            if (parentNetworkObject != null)
            {
                item.TrySetParent(parentNetworkObject);
            }

            PreserveItemClientRpc(new NetworkObjectReference(item), parentReference);
        }
        itemCleanupBuffer.Clear();
    }

    [ClientRpc]
    private void PreserveItemClientRpc(NetworkObjectReference itemReference, NetworkObjectReference parentReference)
    {
        if (IsServer || !itemReference.TryGet(out NetworkObject item)) return;

        NetworkObject parentNetworkObject = null;
        if (parentReference.TryGet(out var resolvedParent))
        {
            parentNetworkObject = resolvedParent;
        }

        item.TryRemoveParent();
        item.DestroyWithScene = false;

        Scene baseScene = SceneManager.GetSceneByName("Lobby");
        if (baseScene.IsValid())
        {
            SceneManager.MoveGameObjectToScene(item.gameObject, baseScene);
        }

        if (parentNetworkObject != null)
        {
            item.TrySetParent(parentNetworkObject);
        }
    }

    public bool IsWithinBaseRange(Vector3 position)
    {
        Vector3 offset = position - spawnPoint;
        return offset.sqrMagnitude <= baseRadius * baseRadius;
    }

    private IEnumerator UnloadWorld()
    {
        if (currentSceneName == null)
        {
            Debug.LogError("---MissionManager: Trying to stop non-existing mission.");
            yield break;
        }

        foreach (var enemy in activeEnemies)
        {
            if (enemy == null) continue;
            if (enemy.IsSpawned) enemy.NetworkObject.Despawn(true);
            else Destroy(enemy.gameObject);
        }
        activeEnemies.Clear();

        // A wipe can arrive while another peer is still synchronizing the additive load.
        while (missionSceneTransitionInProgress) yield return null;
        Scene sceneToUnload = SceneManager.GetSceneByName(currentSceneName);
        if (sceneToUnload.IsValid() && sceneToUnload.isLoaded)
        {
            var status = NetworkManager.SceneManager.UnloadScene(sceneToUnload);
            if (status == SceneEventProgressStatus.Started)
            {
                missionSceneTransitionInProgress = true;
                while (missionSceneTransitionInProgress) yield return null;
            }
            else
                Debug.LogError($"Could not unload mission scene {currentSceneName}: {status}.");
        }
        currentSceneName = null;
        RestoreLobbySceneActive();
    }

    #endregion

    private void Update()
    {
        if (IsServer && hasStartedMission.Value && NetworkManager.ServerTime.Time >= missionDeadline.Value)
        {
            BeginStopMission(true);
        }
    }

    private void OnDrawGizmosSelected()
    {
        Color transparentColor = Color.blueViolet;
        transparentColor.a = 0.15f;
        Gizmos.color = transparentColor;
        Gizmos.DrawSphere(spawnPoint, baseRadius);

        Color wireColor = Color.blueViolet;
        wireColor.a = 0.7f;
        Gizmos.color = wireColor;
        Gizmos.DrawWireSphere(spawnPoint, baseRadius);
    }
}
