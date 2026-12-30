using System.Collections.Generic;
using Player;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;

namespace Game.Field
{
    /// <summary>
    /// Server-authoritative patrolling UFO hazard for the Field realm.
    /// Continuously sweeps the meadow with a volumetric searchlight beam; when a living player
    /// enters the beam footprint, the UFO snaps through 3 harsh discrete charge stages over
    /// ~1.75 seconds (abrupt light cuts, stepped mechanical animations, sharp relay/alarm audio)
    /// and executes a lethal discharge if the player fails to escape the beam in time.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class FieldUfoPatrol : NetworkBehaviour
    {
        public enum UfoState : byte
        {
            Scanning = 0,
            Charging = 1,
            Firing = 2,
            Cooldown = 3
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        private static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int BottomFadeStartId = Shader.PropertyToID("_BottomFadeStart");
        private static readonly int LengthFalloffId = Shader.PropertyToID("_LengthFalloff");
        private static readonly int TintId = Shader.PropertyToID("_Tint");

        [Header("Scene / Terrain Bounds")]
        [SerializeField] private Terrain fieldTerrain;
        [SerializeField, Min(10f)] private float hoverHeightAboveGround = 46f;
        [SerializeField, Min(10f)] private float patrolMinRadiusFromOrigin = 38f;
        [SerializeField, Min(40f)] private float patrolMaxRadiusFromOrigin = 152f;
        [SerializeField, Min(20f)] private float minWaypointTravelDistance = 75f;
        [SerializeField] private Vector2 windmillAvoidCenterXZ = new(119.8f, 30.6f);
        [SerializeField, Min(0f)] private float windmillAvoidRadius = 24f;
        [SerializeField] private float minPlayerYForField = -20f;

        [Header("Patrol & Lethal Beam Timing")]
        [SerializeField, Min(1f)] private float patrolSpeed = 7.0f;
        [SerializeField, Min(0.5f)] private float chargeTrackSpeed = 3.0f;
        [SerializeField, Min(1f)] private float cooldownSpeed = 10.5f;
        [SerializeField, Min(2f)] private float scanBeamRadius = 13.0f;
        [SerializeField, Min(2f)] private float escapeBeamRadius = 14.2f;
        [SerializeField, Min(2f)] private float killBeamRadius = 13.5f;
        [SerializeField, Range(1.5f, 6.0f)] private float chargeDuration = 3.25f;
        [SerializeField, Min(0.2f)] private float fireDuration = 0.65f;
        [SerializeField, Min(0.5f)] private float cooldownDuration = 2.4f;
        [SerializeField, Min(0.1f)] private float reLockGraceSeconds = 0.9f;
        [SerializeField, Min(0.02f)] private float serverScanInterval = 0.05f;

        [Header("Visual Rig References")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Transform emitterPlate;
        [SerializeField] private Renderer emitterRenderer;
        [SerializeField] private Renderer[] rimStrobeRenderers;
        [SerializeField] private Transform beamAnchor;
        [SerializeField] private Transform outerBeamTransform;
        [SerializeField] private Renderer outerBeamRenderer;
        [SerializeField] private Transform innerCoreTransform;
        [SerializeField] private Renderer innerCoreRenderer;
        [SerializeField] private Transform groundRingTransform;
        [SerializeField] private Renderer groundRingRenderer;
        [SerializeField] private Light beamSpotLight;
        [SerializeField] private ParticleSystem beamSparksParticles;
        [SerializeField] private Renderer beamSparksRenderer;

        [Header("3D Steam Audio References")]
        [SerializeField] private AudioSource humAudioSource;
        [SerializeField] private AudioSource beamAudioSource;
        [SerializeField] private AudioClip humLoopClip;
        [SerializeField] private AudioClip lockSnapClip;
        [SerializeField] private AudioClip chargeStepClip;
        [SerializeField] private AudioClip fireBlastClip;
        [SerializeField] private AudioClip abortSnapClip;

        // Replicated authoritative state
        private readonly NetworkVariable<byte> stateNet = new(
            (byte)UfoState.Scanning,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<byte> chargeStageNet = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> groundYNet = new(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        // Server simulation state
        private Vector3 currentWaypoint;
        private bool hasWaypoint;
        private Human lockedTarget;
        private float stateTimer;
        private float nextScanTime;
        private float reLockAllowedTime;
        private readonly List<Human> killCandidates = new(8);

        // Local stepped animation & presentation state (zero per-frame allocs)
        private MaterialPropertyBlock propBlock;
        private Vector3 baseVisualLocalPos;
        private Vector3 baseEmitterLocalPos;
        private float steppedYawDeg;
        private Vector3 snappedTiltEuler;
        private int lastAnimTick = int.MinValue;
        private int lastStrobeTick = int.MinValue;
        private UfoState lastAppliedState = (UfoState)255;
        private byte lastAppliedStage = 255;
        private float localFireElapsed;
        private float localCooldownElapsed;
        private float nextAudioGateCheckTime;
        private bool audioMutedForLobby;
        private Vector3 lastWorldPos;
        private Transform cachedFallbackListener;

        private void Awake()
        {
            propBlock = new MaterialPropertyBlock();
            if (visualRoot != null) baseVisualLocalPos = visualRoot.localPosition;
            if (emitterPlate != null) baseEmitterLocalPos = emitterPlate.localPosition;
            lastWorldPos = transform.position;
        }

        public override void OnNetworkSpawn()
        {
            stateNet.OnValueChanged += OnStateChanged;
            chargeStageNet.OnValueChanged += OnChargeStageChanged;

            if (IsServer)
            {
                stateNet.Value = (byte)UfoState.Scanning;
                chargeStageNet.Value = 0;
                float startGroundY = SampleGroundHeight(transform.position.x, transform.position.z);
                groundYNet.Value = startGroundY;
                transform.position = new Vector3(transform.position.x, startGroundY + hoverHeightAboveGround, transform.position.z);
                PickNewPatrolWaypointServer();
            }

            lastWorldPos = transform.position;
            lastAppliedState = (UfoState)255;
            lastAppliedStage = 255;
            ApplySharpVisualState((UfoState)stateNet.Value, chargeStageNet.Value, force: true);
            UpdateHumAudio((UfoState)stateNet.Value, chargeStageNet.Value, force: true);
        }

        public override void OnNetworkDespawn()
        {
            stateNet.OnValueChanged -= OnStateChanged;
            chargeStageNet.OnValueChanged -= OnChargeStageChanged;
            StopAllAudio();
        }

        private void OnDisable()
        {
            StopAllAudio();
        }

        private void Update()
        {
            if (IsSpawned && IsServer)
            {
                TickServer();
            }

            UpdateAudioLobbyGate();

            UfoState state = IsSpawned ? (UfoState)stateNet.Value : UfoState.Scanning;
            byte stage = IsSpawned ? chargeStageNet.Value : (byte)0;

            if (state == UfoState.Firing) localFireElapsed += Time.deltaTime;
            else localFireElapsed = 0f;

            if (state == UfoState.Cooldown) localCooldownElapsed += Time.deltaTime;
            else localCooldownElapsed = 0f;

            UpdateBeamGeometryToGround(state, stage);
            UpdateSharpSteppedVisuals(state, stage);
            UpdateHumAudio(state, stage, force: false);
        }

        // ──────────────────────────────────────────────────────────────────────
        //  Server Patrol & Beam State Machine
        // ──────────────────────────────────────────────────────────────────────

        private void TickServer()
        {
            UfoState state = (UfoState)stateNet.Value;
            float dt = Time.deltaTime;

            switch (state)
            {
                case UfoState.Scanning:
                    MoveTowardWaypointServer(patrolSpeed, dt);
                    if (Time.time >= nextScanTime)
                    {
                        nextScanTime = Time.time + serverScanInterval;
                        if (Time.time >= reLockAllowedTime)
                        {
                            Human spotted = FindNearestLivingHumanInRadiusServer(scanBeamRadius);
                            if (spotted != null)
                            {
                                BeginChargeServer(spotted);
                            }
                        }
                    }
                    break;

                case UfoState.Charging:
                    TickChargingServer(dt);
                    break;

                case UfoState.Firing:
                    stateTimer += dt;
                    if (stateTimer >= fireDuration)
                    {
                        EnterCooldownServer();
                    }
                    break;

                case UfoState.Cooldown:
                    MoveTowardWaypointServer(cooldownSpeed, dt);
                    stateTimer += dt;
                    if (stateTimer >= cooldownDuration)
                    {
                        stateTimer = 0f;
                        chargeStageNet.Value = 0;
                        stateNet.Value = (byte)UfoState.Scanning;
                        PlayPowerOnSnapClientRpc();
                    }
                    break;
            }
        }

        private void BeginChargeServer(Human target)
        {
            lockedTarget = target;
            stateTimer = 0f;
            chargeStageNet.Value = 0;
            stateNet.Value = (byte)UfoState.Charging;
            PlayLockSnapClientRpc();
        }

        private void TickChargingServer(float dt)
        {
            // Verify locked target is still alive, inside Field, and within escape radius
            if (!IsValidLivingFieldHuman(lockedTarget) || !IsWithinHorizontalRadius(lockedTarget.transform.position, escapeBeamRadius))
            {
                Human replacement = FindNearestLivingHumanInRadiusServer(scanBeamRadius);
                if (replacement == null)
                {
                    // Escaped! Snap abruptly back to scanning with brief grace window.
                    lockedTarget = null;
                    stateTimer = 0f;
                    chargeStageNet.Value = 0;
                    reLockAllowedTime = Time.time + reLockGraceSeconds;
                    stateNet.Value = (byte)UfoState.Scanning;
                    PlayAbortSnapClientRpc();
                    return;
                }
                lockedTarget = replacement;
            }

            // Track target XZ steadily while respecting patrol bounds
            Vector3 targetPos = lockedTarget.transform.position;
            Vector3 cur = transform.position;
            Vector2 targetXZ = new(targetPos.x, targetPos.z);
            Vector2 curXZ = new(cur.x, cur.z);
            Vector2 nextXZ = Vector2.MoveTowards(curXZ, targetXZ, chargeTrackSpeed * dt);

            float groundY = SampleGroundHeight(nextXZ.x, nextXZ.y);
            groundYNet.Value = groundY;
            transform.position = new Vector3(nextXZ.x, groundY + hoverHeightAboveGround, nextXZ.y);

            stateTimer += dt;
            float norm = Mathf.Clamp01(stateTimer / Mathf.Max(chargeDuration, 0.5f));
            byte newStage = norm >= 0.68f ? (byte)2 : (norm >= 0.34f ? (byte)1 : (byte)0);
            if (newStage != chargeStageNet.Value)
            {
                chargeStageNet.Value = newStage;
                PlayChargeStageSnapClientRpc(newStage);
            }

            if (stateTimer >= chargeDuration)
            {
                ExecuteLethalDischargeServer();
            }
        }

        private void ExecuteLethalDischargeServer()
        {
            stateTimer = 0f;
            stateNet.Value = (byte)UfoState.Firing;
            PlayFireBlastClientRpc();

            // Kill every living player caught inside the lethal kill radius
            killCandidates.Clear();
            IReadOnlyList<Entity> allEntities = Entity.SpawnedEntities;
            for (int i = 0; i < allEntities.Count; i++)
            {
                if (allEntities[i] is Human h && IsValidLivingFieldHuman(h) &&
                    IsWithinHorizontalRadius(h.transform.position, killBeamRadius))
                {
                    killCandidates.Add(h);
                }
            }

            for (int i = 0; i < killCandidates.Count; i++)
            {
                killCandidates[i].AddHealth(-9999f);
            }
            killCandidates.Clear();
            lockedTarget = null;
        }

        private void EnterCooldownServer()
        {
            stateTimer = 0f;
            chargeStageNet.Value = 0;
            lockedTarget = null;
            PickNewPatrolWaypointServer();
            stateNet.Value = (byte)UfoState.Cooldown;
        }

        private void MoveTowardWaypointServer(float speed, float dt)
        {
            if (!hasWaypoint)
            {
                PickNewPatrolWaypointServer();
            }

            Vector3 cur = transform.position;
            Vector2 curXZ = new(cur.x, cur.z);
            Vector2 wpXZ = new(currentWaypoint.x, currentWaypoint.z);
            Vector2 nextXZ = Vector2.MoveTowards(curXZ, wpXZ, speed * dt);

            float groundY = SampleGroundHeight(nextXZ.x, nextXZ.y);
            groundYNet.Value = groundY;
            transform.position = new Vector3(nextXZ.x, groundY + hoverHeightAboveGround, nextXZ.y);

            if ((nextXZ - wpXZ).sqrMagnitude <= 4.0f)
            {
                PickNewPatrolWaypointServer();
            }
        }

        private void PickNewPatrolWaypointServer()
        {
            Vector2 curXZ = new(transform.position.x, transform.position.z);
            Vector2 best = new(0f, patrolMinRadiusFromOrigin + 30f);

            for (int attempt = 0; attempt < 24; attempt++)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                float radius = Random.Range(patrolMinRadiusFromOrigin, patrolMaxRadiusFromOrigin);
                Vector2 candidate = new(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);

                if (Vector2.Distance(candidate, curXZ) < minWaypointTravelDistance) continue;
                if (Vector2.Distance(candidate, windmillAvoidCenterXZ) < windmillAvoidRadius) continue;

                best = candidate;
                break;
            }

            float y = SampleGroundHeight(best.x, best.y) + hoverHeightAboveGround;
            currentWaypoint = new Vector3(best.x, y, best.y);
            hasWaypoint = true;
        }

        private Human FindNearestLivingHumanInRadiusServer(float radius)
        {
            Human best = null;
            float bestDistSq = radius * radius;
            Vector3 pos = transform.position;

            IReadOnlyList<Entity> allEntities = Entity.SpawnedEntities;
            for (int i = 0; i < allEntities.Count; i++)
            {
                if (allEntities[i] is not Human human || !IsValidLivingFieldHuman(human)) continue;

                Vector3 hp = human.transform.position;
                float dx = hp.x - pos.x;
                float dz = hp.z - pos.z;
                float distSq = dx * dx + dz * dz;
                if (distSq <= bestDistSq)
                {
                    bestDistSq = distSq;
                    best = human;
                }
            }

            return best;
        }

        private bool IsValidLivingFieldHuman(Human h)
        {
            return h != null
                && h.IsSpawned
                && !h.isDead.Value
                && !h.IsBeingCaptured
                && !h.IsEffectActive(EffectType.Invincible)
                && h.transform.position.y >= minPlayerYForField;
        }

        private bool IsWithinHorizontalRadius(Vector3 targetPos, float radius)
        {
            Vector3 pos = transform.position;
            float dx = targetPos.x - pos.x;
            float dz = targetPos.z - pos.z;
            return (dx * dx + dz * dz) <= radius * radius;
        }

        private float SampleGroundHeight(float x, float z)
        {
            if (fieldTerrain != null)
            {
                return fieldTerrain.SampleHeight(new Vector3(x, 0f, z)) + fieldTerrain.transform.position.y;
            }

            if (Physics.Raycast(new Vector3(x, 120f, z), Vector3.down, out RaycastHit hit, 180f, 1, QueryTriggerInteraction.Ignore))
            {
                return hit.point.y;
            }

            return 0f;
        }

        // ──────────────────────────────────────────────────────────────────────
        //  Sharp, Stepped Visuals, Lights & Animations (NO smooth fades!)
        // ──────────────────────────────────────────────────────────────────────

        private void OnStateChanged(byte prev, byte current)
        {
            UfoState nextState = (UfoState)current;
            if (nextState == UfoState.Firing) localFireElapsed = 0f;
            if (nextState == UfoState.Cooldown) localCooldownElapsed = 0f;
            ApplySharpVisualState(nextState, chargeStageNet.Value, force: true);
            UpdateHumAudio(nextState, chargeStageNet.Value, force: true);
        }

        private void OnChargeStageChanged(byte prev, byte current)
        {
            ApplySharpVisualState((UfoState)stateNet.Value, current, force: true);
            UpdateHumAudio((UfoState)stateNet.Value, current, force: true);
        }

        private void UpdateBeamGeometryToGround(UfoState state, byte stage)
        {
            float groundY = IsSpawned ? groundYNet.Value : SampleGroundHeight(transform.position.x, transform.position.z);
            float anchorY = beamAnchor != null ? beamAnchor.position.y : transform.position.y - 2.43f;
            float beamHeight = Mathf.Clamp(anchorY - groundY + 0.8f, 4f, 100f);

            // Discrete width multiplier per state/stage (hard snap, zero lerp!)
            float outerRadiusScale = 1.0f;
            float coreRadiusScale = 0.0f;
            float ringRadius = scanBeamRadius;

            switch (state)
            {
                case UfoState.Scanning:
                    outerRadiusScale = 1.0f;
                    coreRadiusScale = 0f;
                    ringRadius = scanBeamRadius;
                    break;
                case UfoState.Charging:
                    if (stage == 0) { outerRadiusScale = 0.80f; coreRadiusScale = 0.48f; ringRadius = scanBeamRadius * 0.82f; }
                    else if (stage == 1) { outerRadiusScale = 0.64f; coreRadiusScale = 0.92f; ringRadius = scanBeamRadius * 0.64f; }
                    else { outerRadiusScale = 0.52f; coreRadiusScale = 1.38f; ringRadius = scanBeamRadius * 0.50f; }
                    break;
                case UfoState.Firing:
                    outerRadiusScale = 1.18f;
                    coreRadiusScale = 2.85f;
                    ringRadius = killBeamRadius;
                    break;
                case UfoState.Cooldown:
                    outerRadiusScale = 0f;
                    coreRadiusScale = 0f;
                    ringRadius = 0f;
                    break;
            }

            if (outerBeamTransform != null)
            {
                bool showOuter = state != UfoState.Cooldown;
                if (outerBeamTransform.gameObject.activeSelf != showOuter)
                    outerBeamTransform.gameObject.SetActive(showOuter);
                if (showOuter)
                {
                    outerBeamTransform.localScale = new Vector3(outerRadiusScale, beamHeight, outerRadiusScale);
                }
            }

            if (innerCoreTransform != null)
            {
                bool showCore = state == UfoState.Charging || state == UfoState.Firing;
                if (innerCoreTransform.gameObject.activeSelf != showCore)
                    innerCoreTransform.gameObject.SetActive(showCore);
                if (showCore)
                {
                    innerCoreTransform.localScale = new Vector3(coreRadiusScale, beamHeight, coreRadiusScale);
                }
            }

            if (groundRingTransform != null)
            {
                bool showRing = state != UfoState.Cooldown;
                if (groundRingTransform.gameObject.activeSelf != showRing)
                    groundRingTransform.gameObject.SetActive(showRing);
                if (showRing)
                {
                    groundRingTransform.position = new Vector3(transform.position.x, groundY + 0.18f, transform.position.z);
                    float diameter = ringRadius * 2f;
                    groundRingTransform.localScale = new Vector3(diameter, 1f, diameter);
                }
            }

            if (beamSpotLight != null)
            {
                beamSpotLight.range = beamHeight + 24f;
            }
        }

        private void UpdateSharpSteppedVisuals(UfoState state, byte stage)
        {
            float t = Time.time;

            // 1) Quantized clock rates for sharp, abrupt mechanical animations & strobes
            int animHz = state switch
            {
                UfoState.Scanning => 4,
                UfoState.Charging => stage == 0 ? 8 : (stage == 1 ? 12 : 16),
                UfoState.Firing => 18,
                _ => 3
            };
            int animTick = Mathf.FloorToInt(t * animHz);

            if (animTick != lastAnimTick || state != lastAppliedState || stage != lastAppliedStage)
            {
                lastAnimTick = animTick;
                ApplySharpMechanicalPose(state, stage, animTick);
            }

            int strobeHz = state switch
            {
                UfoState.Scanning => 4,
                UfoState.Charging => stage == 0 ? 8 : (stage == 1 ? 12 : 16),
                UfoState.Firing => 18,
                _ => 6
            };
            int strobeTick = Mathf.FloorToInt(t * strobeHz);

            if (strobeTick != lastStrobeTick || state != lastAppliedState || stage != lastAppliedStage)
            {
                lastStrobeTick = strobeTick;
                ApplySharpVisualState(state, stage, force: false, strobeTick);
            }
        }

        private void ApplySharpMechanicalPose(UfoState state, byte stage, int tick)
        {
            // Compute flight velocity direction for snapped mechanical banking
            Vector3 delta = transform.position - lastWorldPos;
            lastWorldPos = transform.position;
            Vector3 flatVel = new(delta.x, 0f, delta.z);

            float stepAngle = state switch
            {
                UfoState.Scanning => 7.5f,
                UfoState.Charging => stage == 0 ? 15f : (stage == 1 ? 22.5f : 30f),
                UfoState.Firing => 45f,
                _ => 0f
            };
            steppedYawDeg = (steppedYawDeg + stepAngle) % 360f;

            Vector3 joltOffset = Vector3.zero;
            float emitterDrop = 0f;

            switch (state)
            {
                case UfoState.Scanning:
                    // Crisp quantized banking toward travel heading (snaps in 4° steps, never soft sway)
                    if (flatVel.sqrMagnitude > 0.0001f)
                    {
                        Vector3 dir = flatVel.normalized;
                        snappedTiltEuler = new Vector3(Mathf.Round(dir.z * 6f), 0f, Mathf.Round(-dir.x * 6f));
                    }
                    else
                    {
                        snappedTiltEuler = Vector3.zero;
                    }
                    emitterDrop = 0f;
                    break;

                case UfoState.Charging:
                    snappedTiltEuler = Vector3.zero;
                    if (stage == 0)
                    {
                        emitterDrop = -0.75f;
                        joltOffset = ((tick & 1) == 0) ? new Vector3(0.14f, -0.10f, -0.10f) : Vector3.zero;
                    }
                    else if (stage == 1)
                    {
                        emitterDrop = -1.55f;
                        float jx = (((tick * 7) & 3) - 1.5f) * 0.26f;
                        float jz = (((tick * 11) & 3) - 1.5f) * 0.26f;
                        joltOffset = new Vector3(jx, ((tick & 1) == 0) ? -0.22f : 0.10f, jz);
                    }
                    else
                    {
                        emitterDrop = -2.20f;
                        float jx = (((tick * 13) & 3) - 1.5f) * 0.44f;
                        float jz = (((tick * 17) & 3) - 1.5f) * 0.44f;
                        joltOffset = new Vector3(jx, ((tick & 1) == 0) ? -0.34f : 0.28f, jz);
                    }
                    break;

                case UfoState.Firing:
                    // Sharp 3-notch upward recoil kick after firing!
                    snappedTiltEuler = ((tick & 1) == 0) ? new Vector3(4f, 0f, -4f) : new Vector3(-3f, 0f, 3f);
                    float recoilY = localFireElapsed < 0.14f ? 2.40f
                                  : localFireElapsed < 0.34f ? 1.25f
                                  : localFireElapsed < 0.50f ? 0.38f
                                  : 0f;
                    joltOffset = new Vector3(0f, recoilY, 0f);
                    emitterDrop = -2.45f;
                    break;

                case UfoState.Cooldown:
                    // Dead crooked hover with 2 sharp restart twitches right before coming back online
                    bool twitch = localCooldownElapsed > cooldownDuration - 0.55f && ((tick & 1) == 0);
                    snappedTiltEuler = twitch ? new Vector3(-4f, 0f, 6f) : new Vector3(8f, 0f, -7f);
                    joltOffset = twitch ? new Vector3(0f, -0.25f, 0f) : Vector3.zero;
                    emitterDrop = 0f;
                    break;
            }

            if (visualRoot != null)
            {
                visualRoot.localPosition = baseVisualLocalPos + joltOffset;
                visualRoot.localRotation = Quaternion.Euler(snappedTiltEuler.x, steppedYawDeg, snappedTiltEuler.z);
            }

            if (emitterPlate != null)
            {
                emitterPlate.localPosition = baseEmitterLocalPos + new Vector3(0f, emitterDrop, 0f);
            }

            if (groundRingTransform != null && groundRingTransform.gameObject.activeSelf)
            {
                groundRingTransform.rotation = Quaternion.Euler(0f, steppedYawDeg * 2f, 0f);
            }
        }

        private void ApplySharpVisualState(UfoState state, byte stage, bool force, int strobeTick = 0)
        {
            lastAppliedState = state;
            lastAppliedStage = stage;

            // Default palette values (every state hard-cuts, zero smooth lerps!)
            Color spotColor = new(0.22f, 1.0f, 0.84f, 1f);
            float spotIntensity = 720f;
            float spotAngle = 40f;
            bool spotEnabled = true;

            Color outerCore = new(0.25f, 1.35f, 1.08f, 1f);
            Color outerSkirt = new(0.06f, 0.58f, 0.48f, 1f);
            float outerIntensity = 0.88f;

            Color innerCore = new(2.4f, 1.1f, 0.10f, 1f);
            Color innerSkirt = new(1.2f, 0.35f, 0.04f, 1f);
            float innerIntensity = 1.6f;

            Color emitterBase = new(0.10f, 0.45f, 0.38f, 1f);
            Color emitterEmission = new(0.45f, 2.6f, 2.1f, 1f);

            Color ringColor = new(0.20f, 1.8f, 1.45f, 0.65f);
            Color sparkTint = new(0.35f, 2.2f, 1.8f, 1.4f);
            float sparkSpeed = 3.2f;
            float sparkRate = 18f;

            switch (state)
            {
                case UfoState.Scanning:
                {
                    // Sporadic hard single-tick voltage dip like an old high-voltage arc searchlight
                    bool voltageDip = (strobeTick % 17) == 0;
                    spotEnabled = true;
                    spotColor = new Color(0.20f, 1.0f, 0.82f, 1f);
                    spotIntensity = voltageDip ? 650f : 1900f;
                    spotAngle = 42f;
                    outerIntensity = voltageDip ? 0.38f : 0.96f;
                    emitterEmission = voltageDip ? new Color(0.15f, 0.9f, 0.7f, 1f) : new Color(0.45f, 2.6f, 2.1f, 1f);
                    break;
                }

                case UfoState.Charging:
                {
                    bool highPhase = (strobeTick & 1) == 0;
                    if (stage == 0)
                    {
                        spotColor = new Color(1.0f, 0.48f, 0.05f, 1f);
                        spotIntensity = highPhase ? 4200f : 2800f;
                        spotAngle = 34f;

                        outerCore = new Color(2.2f, 0.92f, 0.08f, 1f);
                        outerSkirt = new Color(1.1f, 0.32f, 0.02f, 1f);
                        outerIntensity = 1.30f;

                        innerCore = new Color(3.6f, 1.65f, 0.22f, 1f);
                        innerSkirt = new Color(1.8f, 0.55f, 0.06f, 1f);
                        innerIntensity = 1.75f;

                        emitterBase = new Color(0.65f, 0.25f, 0.02f, 1f);
                        emitterEmission = new Color(3.8f, 1.45f, 0.12f, 1f);
                        ringColor = highPhase ? new Color(2.8f, 1.1f, 0.08f, 0.9f) : new Color(1.1f, 0.35f, 0.03f, 0.55f);
                        sparkTint = new Color(2.8f, 1.2f, 0.18f, 1.8f);
                        sparkSpeed = 10f;
                        sparkRate = 55f;
                    }
                    else if (stage == 1)
                    {
                        spotColor = new Color(1.0f, 0.16f, 0.03f, 1f);
                        spotIntensity = highPhase ? 7800f : 3000f;
                        spotAngle = 27f;

                        outerCore = new Color(3.4f, 0.28f, 0.05f, 1f);
                        outerSkirt = new Color(1.8f, 0.07f, 0.02f, 1f);
                        outerIntensity = highPhase ? 1.90f : 1.20f;

                        innerCore = new Color(5.2f, 0.72f, 0.18f, 1f);
                        innerSkirt = new Color(2.8f, 0.16f, 0.04f, 1f);
                        innerIntensity = highPhase ? 2.5f : 1.45f;

                        emitterBase = new Color(0.85f, 0.08f, 0.03f, 1f);
                        emitterEmission = highPhase ? new Color(5.5f, 0.55f, 0.10f, 1f) : new Color(2.0f, 0.15f, 0.04f, 1f);
                        ringColor = highPhase ? new Color(4.2f, 0.32f, 0.08f, 1.0f) : new Color(0.9f, 0.06f, 0.02f, 0.4f);
                        sparkTint = new Color(3.8f, 0.45f, 0.14f, 2.0f);
                        sparkSpeed = 17f;
                        sparkRate = 90f;
                    }
                    else
                    {
                        // Stage 2: brutal high-voltage crimson/white strobe imminent discharge!
                        spotColor = highPhase ? new Color(1.0f, 0.82f, 0.78f, 1f) : new Color(1.0f, 0.06f, 0.04f, 1f);
                        spotIntensity = highPhase ? 13500f : 2200f;
                        spotAngle = 22f;

                        outerCore = highPhase ? new Color(6.0f, 1.8f, 1.4f, 1f) : new Color(4.0f, 0.12f, 0.08f, 1f);
                        outerSkirt = new Color(2.4f, 0.06f, 0.04f, 1f);
                        outerIntensity = highPhase ? 2.7f : 1.40f;

                        innerCore = highPhase ? new Color(8.5f, 4.2f, 3.6f, 1f) : new Color(4.8f, 0.20f, 0.12f, 1f);
                        innerSkirt = new Color(3.5f, 0.15f, 0.10f, 1f);
                        innerIntensity = highPhase ? 3.5f : 1.7f;

                        emitterBase = new Color(1.0f, 0.2f, 0.18f, 1f);
                        emitterEmission = highPhase ? new Color(9.0f, 3.2f, 2.6f, 1f) : new Color(3.2f, 0.12f, 0.08f, 1f);
                        ringColor = highPhase ? new Color(6.5f, 2.2f, 1.8f, 1.0f) : new Color(2.4f, 0.08f, 0.06f, 0.7f);
                        sparkTint = new Color(5.5f, 1.2f, 0.9f, 2.4f);
                        sparkSpeed = 26f;
                        sparkRate = 135f;
                    }
                    break;
                }

                case UfoState.Firing:
                {
                    bool flashPeak = (strobeTick & 1) == 0;
                    spotEnabled = true;
                    spotColor = flashPeak ? new Color(1.0f, 0.94f, 0.90f, 1f) : new Color(1.0f, 0.12f, 0.08f, 1f);
                    spotIntensity = flashPeak ? 24000f : 10500f;
                    spotAngle = 40f;

                    outerCore = flashPeak ? new Color(8.5f, 3.2f, 2.8f, 1f) : new Color(5.5f, 0.25f, 0.15f, 1f);
                    outerSkirt = new Color(3.2f, 0.10f, 0.08f, 1f);
                    outerIntensity = 3.4f;

                    innerCore = new Color(12.0f, 6.5f, 5.5f, 1f);
                    innerSkirt = new Color(6.0f, 0.45f, 0.30f, 1f);
                    innerIntensity = 4.2f;

                    emitterBase = Color.white;
                    emitterEmission = new Color(12.0f, 4.5f, 3.8f, 1f);
                    ringColor = new Color(9.0f, 3.5f, 2.8f, 1.0f);
                    sparkTint = new Color(8.0f, 3.0f, 2.2f, 2.5f);
                    sparkSpeed = 36f;
                    sparkRate = 180f;
                    break;
                }

                case UfoState.Cooldown:
                {
                    // Hard blackout with 2 harsh sputter flashes right before re-ignition
                    bool sputter = localCooldownElapsed > cooldownDuration - 0.55f && (strobeTick % 3) == 0;
                    spotEnabled = sputter;
                    spotColor = new Color(0.25f, 1.0f, 0.85f, 1f);
                    spotIntensity = sputter ? 1200f : 0f;
                    spotAngle = 40f;
                    emitterBase = new Color(0.03f, 0.04f, 0.05f, 1f);
                    emitterEmission = sputter ? new Color(0.4f, 1.8f, 1.5f, 1f) : Color.black;
                    sparkRate = 0f;
                    break;
                }
            }

            if (beamSpotLight != null)
            {
                beamSpotLight.enabled = spotEnabled;
                beamSpotLight.color = spotColor;
                beamSpotLight.intensity = spotIntensity;
                beamSpotLight.spotAngle = spotAngle;
            }

            if (outerBeamRenderer != null && outerBeamRenderer.gameObject.activeSelf)
            {
                outerBeamRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(CoreColorId, outerCore);
                propBlock.SetColor(OuterColorId, outerSkirt);
                propBlock.SetFloat(IntensityId, outerIntensity);
                propBlock.SetFloat(BottomFadeStartId, 0.84f);
                propBlock.SetFloat(LengthFalloffId, 0.55f);
                outerBeamRenderer.SetPropertyBlock(propBlock);
            }

            if (innerCoreRenderer != null && innerCoreRenderer.gameObject.activeSelf)
            {
                innerCoreRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(CoreColorId, innerCore);
                propBlock.SetColor(OuterColorId, innerSkirt);
                propBlock.SetFloat(IntensityId, innerIntensity);
                propBlock.SetFloat(BottomFadeStartId, 0.94f);
                propBlock.SetFloat(LengthFalloffId, 0.25f);
                innerCoreRenderer.SetPropertyBlock(propBlock);
            }

            if (emitterRenderer != null)
            {
                emitterRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(BaseColorId, emitterBase);
                propBlock.SetColor(EmissionColorId, emitterEmission);
                emitterRenderer.SetPropertyBlock(propBlock);
            }

            if (groundRingRenderer != null && groundRingRenderer.gameObject.activeSelf)
            {
                groundRingRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(BaseColorId, ringColor);
                groundRingRenderer.SetPropertyBlock(propBlock);
            }

            ApplyRimStrobes(state, stage, strobeTick);
            ApplySparksState(state, sparkTint, sparkSpeed, sparkRate, force);
        }

        private void ApplyRimStrobes(UfoState state, byte stage, int tick)
        {
            if (rimStrobeRenderers == null || rimStrobeRenderers.Length == 0) return;

            int count = rimStrobeRenderers.Length;
            Color offBase = new(0.05f, 0.06f, 0.07f, 1f);
            Color offEmiss = Color.black;

            for (int i = 0; i < count; i++)
            {
                Renderer r = rimStrobeRenderers[i];
                if (r == null) continue;

                bool lit = false;
                Color onBase = Color.white;
                Color onEmiss = Color.white;

                switch (state)
                {
                    case UfoState.Scanning:
                        // Crisp 2-opposite-beacon chase in cold moonlit ice-cyan matching Field's blue night palette
                        int activeA = tick % count;
                        int activeB = (activeA + count / 2) % count;
                        lit = (i == activeA || i == activeB);
                        onBase = new Color(0.70f, 0.88f, 1.0f, 1f);
                        onEmiss = new Color(0.80f, 2.1f, 3.4f, 1f);
                        break;

                    case UfoState.Charging:
                        if (stage == 0)
                        {
                            lit = ((i + tick) & 1) == 0;
                            onBase = new Color(1.0f, 0.65f, 0.15f, 1f);
                            onEmiss = new Color(4.5f, 1.9f, 0.15f, 1f);
                        }
                        else if (stage == 1)
                        {
                            lit = ((i + tick) & 1) == 0;
                            onBase = new Color(1.0f, 0.25f, 0.08f, 1f);
                            onEmiss = new Color(6.0f, 0.65f, 0.12f, 1f);
                        }
                        else
                        {
                            // All 8 strobing hard in unison!
                            lit = (tick & 1) == 0;
                            onBase = new Color(1.0f, 0.85f, 0.80f, 1f);
                            onEmiss = new Color(8.5f, 2.2f, 1.8f, 1f);
                        }
                        break;

                    case UfoState.Firing:
                        lit = true;
                        onBase = Color.white;
                        onEmiss = new Color(10.0f, 4.0f, 3.5f, 1f);
                        break;

                    case UfoState.Cooldown:
                        lit = localCooldownElapsed > cooldownDuration - 0.55f && ((tick + i) % 5) == 0;
                        onBase = new Color(0.62f, 0.84f, 1.0f, 1f);
                        onEmiss = new Color(0.55f, 1.4f, 2.2f, 1f);
                        break;
                }

                r.GetPropertyBlock(propBlock);
                propBlock.SetColor(BaseColorId, lit ? onBase : offBase);
                propBlock.SetColor(EmissionColorId, lit ? onEmiss : offEmiss);
                r.SetPropertyBlock(propBlock);
            }
        }

        private void ApplySparksState(UfoState state, Color tint, float speed, float rate, bool force)
        {
            if (beamSparksParticles != null)
            {
                var emission = beamSparksParticles.emission;
                emission.rateOverTime = rate;

                var main = beamSparksParticles.main;
                main.startSpeed = speed;

                if (state == UfoState.Cooldown)
                {
                    if (beamSparksParticles.isPlaying) beamSparksParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                else if (!beamSparksParticles.isPlaying)
                {
                    beamSparksParticles.Play();
                }
            }

            if (beamSparksRenderer != null && state != UfoState.Cooldown)
            {
                beamSparksRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(TintId, tint);
                beamSparksRenderer.SetPropertyBlock(propBlock);
            }
        }

        // ──────────────────────────────────────────────────────────────────────
        //  Sharp 3D Steam Audio & Lobby Isolation
        // ──────────────────────────────────────────────────────────────────────

        private void UpdateHumAudio(UfoState state, byte stage, bool force)
        {
            if (humAudioSource == null || humLoopClip == null) return;

            if (state == UfoState.Cooldown)
            {
                if (humAudioSource.isPlaying) humAudioSource.Stop();
                return;
            }

            if (humAudioSource.clip != humLoopClip)
            {
                humAudioSource.clip = humLoopClip;
                humAudioSource.loop = true;
            }

            if (!humAudioSource.isPlaying)
            {
                humAudioSource.Play();
            }

            // Instant hard-cut pitch & volume steps (never smoothed!)
            float pitch = state switch
            {
                UfoState.Scanning => 0.62f,
                UfoState.Charging => stage == 0 ? 1.15f : (stage == 1 ? 1.50f : 1.92f),
                UfoState.Firing => 2.25f,
                _ => 0.62f
            };
            float vol = state switch
            {
                UfoState.Scanning => 0.55f,
                UfoState.Charging => stage == 0 ? 0.78f : (stage == 1 ? 0.90f : 1.0f),
                UfoState.Firing => 1.0f,
                _ => 0f
            };

            humAudioSource.pitch = pitch;
            humAudioSource.volume = vol;
        }

        private void PlayBeamOneShot(AudioClip clip, float pitch, float volumeScale = 1f)
        {
            if (beamAudioSource == null || clip == null || audioMutedForLobby) return;
            beamAudioSource.pitch = pitch;
            beamAudioSource.PlayOneShot(clip, volumeScale);
        }

        private void StopAllAudio()
        {
            if (humAudioSource != null && humAudioSource.isPlaying) humAudioSource.Stop();
            if (beamAudioSource != null && beamAudioSource.isPlaying) beamAudioSource.Stop();
        }

        private void UpdateAudioLobbyGate()
        {
            if (Time.unscaledTime < nextAudioGateCheckTime) return;
            nextAudioGateCheckTime = Time.unscaledTime + 0.15f;

            Transform listener = ResolveListenerTransform();
            bool mute = listener == null || listener.position.y < minPlayerYForField;
            if (mute == audioMutedForLobby) return;
            audioMutedForLobby = mute;

            if (humAudioSource != null) humAudioSource.mute = mute;
            if (beamAudioSource != null) beamAudioSource.mute = mute;
        }

        private Transform ResolveListenerTransform()
        {
            CameraMovement cam = CameraMovement.Instance;
            if (cam != null)
            {
                return cam.AudioListenerTransform != null ? cam.AudioListenerTransform : cam.transform;
            }

            if (cachedFallbackListener == null)
            {
                AudioListener al = FindAnyObjectByType<AudioListener>();
                if (al != null) cachedFallbackListener = al.transform;
            }

            return cachedFallbackListener;
        }

        // ──────────────────────────────────────────────────────────────────────
        //  Server -> Everyone Sharp Audio Cue RPCs
        // ──────────────────────────────────────────────────────────────────────

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayLockSnapClientRpc()
        {
            PlayBeamOneShot(lockSnapClip, 1.35f, 0.95f);
            PlayBeamOneShot(chargeStepClip, 0.95f, 0.85f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayChargeStageSnapClientRpc(byte stage)
        {
            if (stage == 1)
            {
                PlayBeamOneShot(chargeStepClip, 1.32f, 0.95f);
                PlayBeamOneShot(abortSnapClip, 1.25f, 0.55f);
            }
            else if (stage >= 2)
            {
                PlayBeamOneShot(chargeStepClip, 1.75f, 1.0f);
                PlayBeamOneShot(lockSnapClip, 1.70f, 0.85f);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayFireBlastClientRpc()
        {
            PlayBeamOneShot(fireBlastClip, 0.80f, 1.0f);
            PlayBeamOneShot(chargeStepClip, 2.05f, 0.70f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayAbortSnapClientRpc()
        {
            PlayBeamOneShot(abortSnapClip, 0.68f, 0.85f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayPowerOnSnapClientRpc()
        {
            PlayBeamOneShot(lockSnapClip, 0.82f, 0.75f);
        }
    }
}
