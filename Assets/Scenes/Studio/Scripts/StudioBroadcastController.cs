using System.Collections.Generic;
using Enemy;
using Unity.Netcode;
using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Server-authoritative controller for the Studio's ON AIR broadcast cycle:
    /// toggles ON AIR signs, winches alternating groups of hanging corridor walls,
    /// drives periodic stage speaker lures, and exposes the Director's Control Room cut button.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class StudioBroadcastController : NetworkBehaviour
    {
        public static StudioBroadcastController ActiveInstance { get; private set; }

        [Header("Cycle Timings (seconds)")]
        [SerializeField] private Vector2 initialDelayRange = new(24f, 38f);
        [SerializeField] private Vector2 offAirDurationRange = new(40f, 58f);
        [SerializeField] private Vector2 onAirDurationRange = new(22f, 30f);

        [Header("Scene References")]
        [SerializeField] private StudioOnAirSign[] onAirSigns;
        [SerializeField] private StudioHangingWall[] hangingWalls;
        [SerializeField] private Transform[] stageLureSpeakers;
        [SerializeField] private StudioBroadcastLighting broadcastLighting;

        [Header("ON AIR Enemy Lure")]
        [SerializeField, Min(1f)] private float broadcastLureInterval = 6.5f;
        [SerializeField, Min(5f)] private float broadcastLureRadius = 40f;
        [SerializeField] private LayerMask entityLayer = 1 << 7;

        [Header("Audio Sources & Clips (assign clips when ready)")]
        [Tooltip("Primary 3D AudioSource for ON AIR jingle / cut cue (fallback when broadcastPaAudioSources is empty).")]
        [SerializeField] private AudioSource broadcastAudioSource;
        [Tooltip("Distributed 3D ceiling PA AudioSources across Studio wings so broadcast audio is spatialized everywhere.")]
        [SerializeField] private AudioSource[] broadcastPaAudioSources;
        [Tooltip("Optional AudioClip played when ON AIR starts.")]
        [SerializeField] private AudioClip onAirStartJingleClip;
        [Tooltip("Optional AudioClip played when ON AIR ends or is cut by the Control Room button.")]
        [SerializeField] private AudioClip onAirStopClip;
        [Tooltip("Optional looping AudioClip (studio laugh track / ambient broadcast hiss) during ON AIR.")]
        [SerializeField] private AudioClip onAirLoopClip;
        [Tooltip("Optional spatial AudioSources paired with stageLureSpeakers for laugh/applause bursts.")]
        [SerializeField] private AudioSource[] stageSpeakerAudioSources;
        [Tooltip("Optional Clips (laugh track, applause, kids jingle) played on stage speakers during ON AIR lures.")]
        [SerializeField] private AudioClip[] stageLureClips;

        private readonly NetworkVariable<bool> isOnAirNet = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> activeWallGroupNet = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<double> phaseEndServerTimeNet = new(
            0d,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public bool IsOnAir => IsSpawned && isOnAirNet.Value;
        public int ActiveWallGroup => activeWallGroupNet.Value;

        public bool HasMissionStarted
        {
            get
            {
                GameManager gm = GameManager.Instance;
                return gm == null || !gm.IsSpawned || gm.hasStartedMission.Value;
            }
        }

        public float PhaseSecondsRemaining
        {
            get
            {
                if (!IsSpawned || NetworkManager == null) return 0f;
                double endTime = phaseEndServerTimeNet.Value;
                if (endTime <= 0d) return 0f;
                return Mathf.Max(0f, (float)(endTime - NetworkManager.ServerTime.Time));
            }
        }

        private float phaseTimerRemaining;
        private bool deadlineSyncedAfterMissionStart;
        private float nextBroadcastLureTime;
        private Collider[] overlapBuffer = new Collider[32];
        private readonly HashSet<Enemy.Enemy> luredEnemiesBuffer = new();

        private void OnEnable()
        {
            ActiveInstance = this;
        }

        private void OnDisable()
        {
            if (ActiveInstance == this) ActiveInstance = null;
            StopBroadcastLoop();
        }

        public override void OnNetworkSpawn()
        {
            ActiveInstance = this;
            isOnAirNet.OnValueChanged += OnBroadcastStateChanged;
            activeWallGroupNet.OnValueChanged += OnWallGroupChanged;

            if (IsServer)
            {
                isOnAirNet.Value = false;
                activeWallGroupNet.Value = 0;
                phaseTimerRemaining = Random.Range(initialDelayRange.x, initialDelayRange.y);
                deadlineSyncedAfterMissionStart = false;
                phaseEndServerTimeNet.Value = HasMissionStarted
                    ? NetworkManager.ServerTime.Time + phaseTimerRemaining
                    : 0d;
                if (HasMissionStarted)
                {
                    deadlineSyncedAfterMissionStart = true;
                }
            }

            ApplyPresentation(isOnAirNet.Value, activeWallGroupNet.Value, instant: true);
        }

        public override void OnNetworkDespawn()
        {
            isOnAirNet.OnValueChanged -= OnBroadcastStateChanged;
            activeWallGroupNet.OnValueChanged -= OnWallGroupChanged;
            if (ActiveInstance == this) ActiveInstance = null;
            StopBroadcastLoop();
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;

            GameManager gm = GameManager.Instance;
            if (gm != null && gm.IsSpawned && !gm.hasStartedMission.Value) return;

            if (!deadlineSyncedAfterMissionStart)
            {
                deadlineSyncedAfterMissionStart = true;
                SyncPhaseDeadlineServer();
            }

            phaseTimerRemaining -= Time.deltaTime;
            if (phaseTimerRemaining <= 0f)
            {
                if (isOnAirNet.Value)
                {
                    StopOnAirServer();
                }
                else
                {
                    StartOnAirServer();
                }
                return;
            }

            if (isOnAirNet.Value && Time.time >= nextBroadcastLureTime)
            {
                nextBroadcastLureTime = Time.time + broadcastLureInterval;
                TriggerStageSpeakerLureServer();
            }
        }

        /// <summary>
        /// Connected to the Director's Control Room Button (<c>Base.Interactables.Button.onInteract</c>).
        /// Toggles the ON AIR broadcast immediately: stops an active broadcast (raising walls and
        /// silencing lures), or starts ON AIR right away when currently off-air.
        /// </summary>
        public void OnControlRoomButtonPressedServer()
        {
            if (!IsServer || !IsSpawned) return;

            if (isOnAirNet.Value)
            {
                StopOnAirServer();
            }
            else
            {
                StartOnAirServer();
            }
        }

        private void StartOnAirServer()
        {
            deadlineSyncedAfterMissionStart = true;
            activeWallGroupNet.Value = (activeWallGroupNet.Value + 1) % 2;
            isOnAirNet.Value = true;
            phaseTimerRemaining = Random.Range(onAirDurationRange.x, onAirDurationRange.y);
            SyncPhaseDeadlineServer();
            nextBroadcastLureTime = Time.time + 2.0f;
            PlayBroadcastTransitionClientRpc(true);
        }

        private void StopOnAirServer()
        {
            deadlineSyncedAfterMissionStart = true;
            isOnAirNet.Value = false;
            phaseTimerRemaining = Random.Range(offAirDurationRange.x, offAirDurationRange.y);
            SyncPhaseDeadlineServer();
            PlayBroadcastTransitionClientRpc(false);
        }

        private void SyncPhaseDeadlineServer()
        {
            if (!IsServer || NetworkManager == null) return;
            phaseEndServerTimeNet.Value = NetworkManager.ServerTime.Time + Mathf.Max(0f, phaseTimerRemaining);
        }

        private void TriggerStageSpeakerLureServer()
        {
            if (stageLureSpeakers == null || stageLureSpeakers.Length == 0) return;

            int speakerIndex = Random.Range(0, stageLureSpeakers.Length);
            Transform speaker = stageLureSpeakers[speakerIndex];
            if (speaker == null) return;

            Vector3 lurePos = speaker.position;
            LureEnemiesNearPositionServer(lurePos, broadcastLureRadius);

            int clipIndex = (stageLureClips != null && stageLureClips.Length > 0)
                ? Random.Range(0, stageLureClips.Length)
                : -1;
            if (clipIndex >= 0)
            {
                PlayStageSpeakerClipClientRpc(speakerIndex, clipIndex);
            }
        }

        public void LureEnemiesNearPositionServer(Vector3 position, float radius)
        {
            if (!IsServer) return;

            int count = Physics.OverlapSphereNonAlloc(position, radius, overlapBuffer, entityLayer);
            while (count == overlapBuffer.Length)
            {
                System.Array.Resize(ref overlapBuffer, overlapBuffer.Length * 2);
                count = Physics.OverlapSphereNonAlloc(position, radius, overlapBuffer, entityLayer);
            }

            luredEnemiesBuffer.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider col = overlapBuffer[i];
                overlapBuffer[i] = null;
                if (col == null) continue;

                Enemy.Enemy enemy = col.GetComponentInParent<Enemy.Enemy>();
                if (enemy != null && enemy.IsSpawned && !enemy.isDead.Value &&
                    !enemy.IsBeingCaptured && luredEnemiesBuffer.Add(enemy))
                {
                    enemy.Lure(position);
                }
            }
        }

        private void OnBroadcastStateChanged(bool previous, bool current)
        {
            ApplyPresentation(current, activeWallGroupNet.Value, instant: false);
        }

        private void OnWallGroupChanged(int previous, int current)
        {
            if (isOnAirNet.Value)
            {
                ApplyPresentation(true, current, instant: false);
            }
        }

        private void ApplyPresentation(bool onAir, int wallGroup, bool instant)
        {
            if (onAirSigns != null)
            {
                for (int i = 0; i < onAirSigns.Length; i++)
                {
                    if (onAirSigns[i] != null)
                    {
                        onAirSigns[i].SetOnAir(onAir);
                    }
                }
            }

            if (hangingWalls != null)
            {
                for (int i = 0; i < hangingWalls.Length; i++)
                {
                    StudioHangingWall wall = hangingWalls[i];
                    if (wall == null) continue;
                    bool shouldLower = onAir && wall.WallGroup == wallGroup;
                    wall.SetLowered(shouldLower, instant);
                }
            }

            if (broadcastLighting != null)
            {
                broadcastLighting.SetOnAir(onAir, instant);
            }

            if (onAir)
            {
                StartBroadcastLoop();
            }
            else
            {
                StopBroadcastLoop();
            }
        }

        private void StartBroadcastLoop()
        {
            if (onAirLoopClip == null) return;

            if (broadcastPaAudioSources != null && broadcastPaAudioSources.Length > 0)
            {
                for (int i = 0; i < broadcastPaAudioSources.Length; i++)
                {
                    StartLoopOnSource(broadcastPaAudioSources[i]);
                }
                return;
            }

            StartLoopOnSource(broadcastAudioSource);
        }

        private void StartLoopOnSource(AudioSource src)
        {
            if (src == null) return;
            if (src.isPlaying && src.clip == onAirLoopClip) return;
            src.clip = onAirLoopClip;
            src.loop = true;
            src.Play();
        }

        private void StopBroadcastLoop()
        {
            if (broadcastPaAudioSources != null && broadcastPaAudioSources.Length > 0)
            {
                for (int i = 0; i < broadcastPaAudioSources.Length; i++)
                {
                    StopLoopOnSource(broadcastPaAudioSources[i]);
                }
            }

            StopLoopOnSource(broadcastAudioSource);
        }

        private void StopLoopOnSource(AudioSource src)
        {
            if (src != null && src.isPlaying && src.clip == onAirLoopClip)
            {
                src.Stop();
            }
        }

        private void PlayBroadcastOneShot(AudioClip clip)
        {
            if (clip == null) return;

            if (broadcastPaAudioSources != null && broadcastPaAudioSources.Length > 0)
            {
                for (int i = 0; i < broadcastPaAudioSources.Length; i++)
                {
                    if (broadcastPaAudioSources[i] != null)
                    {
                        broadcastPaAudioSources[i].PlayOneShot(clip);
                    }
                }
                return;
            }

            if (broadcastAudioSource != null)
            {
                broadcastAudioSource.PlayOneShot(clip);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayBroadcastTransitionClientRpc(bool startedOnAir)
        {
            PlayBroadcastOneShot(startedOnAir ? onAirStartJingleClip : onAirStopClip);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayStageSpeakerClipClientRpc(int speakerIndex, int clipIndex)
        {
            if (stageSpeakerAudioSources == null || speakerIndex < 0 || speakerIndex >= stageSpeakerAudioSources.Length) return;
            if (stageLureClips == null || clipIndex < 0 || clipIndex >= stageLureClips.Length) return;

            AudioSource src = stageSpeakerAudioSources[speakerIndex];
            AudioClip clip = stageLureClips[clipIndex];
            if (src != null && clip != null)
            {
                src.PlayOneShot(clip);
            }
        }
    }
}
