using System;
using Player;
using Player.Movement;
using Player.Network;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Animations.Rigging;

namespace Enemy.Walker
{
    /// <summary>
    /// Hush ("Walker") — a tall, blind, sound-hunting monster with procedural 4-leg IK locomotion.
    /// Ignores quiet crouching footsteps, hears loud steps/voice/equipment lures at extended range,
    /// tracks sounds with its head bone, and emits a short voice/radio jam pulse during capture struggles.
    /// </summary>
    public class Walker : Enemy
    {
        [Header("Hush - Hearing")]
        [Tooltip("Multiplier applied to player footstep noise radius when listening.")]
        [SerializeField, Min(0.5f)] private float hearingMultiplier = 1.8f;
        [Tooltip("When true, quiet crouching footsteps (below standing walk noise) are ignored.")]
        [SerializeField] private bool ignoreQuietCrouch = true;
        [Tooltip("Seconds to keep investigating the last heard position after sound stops.")]
        [SerializeField, Min(0.2f)] private float soundMemoryDuration = 3f;
        [Tooltip("Allow equipment/voice Lure calls to distract Walker even while chasing another sound.")]
        [SerializeField] private bool luresOverridePursuit = true;

        [Header("Hush - Struggle Pulse")]
        [SerializeField, Min(1f)] private float hushJamRadius = 18f;
        [SerializeField, Min(0.25f)] private float hushJamDuration = 2.5f;
        [SerializeField, Min(0f)] private float hushStruggleAlertRadius = 26f;
        [SerializeField] private AudioClip hushPulseClip;
        [SerializeField] private AudioSource hushPulseAudioSource;
        [SerializeField] private ParticleSystem hushPulseVfx;

        [Header("Hush - Footstep Audio")]
        [SerializeField, Range(0.5f, 1.5f)] private float stepPitchMin = 0.82f;
        [SerializeField, Range(0.5f, 2f)] private float stepPitchMax = 1.18f;
        [SerializeField, Range(0f, 0.5f)] private float chasePitchBoost = 0.15f;

        [Header("Hush - Head Tracking")]
        [SerializeField] private Transform headBone;
        [SerializeField, Range(0f, 120f)] private float maxHeadYaw = 75f;
        [SerializeField, Min(0.5f)] private float headTurnSpeed = 6f;
        [SerializeField, Range(0f, 45f)] private float patrolScanAngle = 25f;
        [SerializeField, Min(0.1f)] private float patrolScanFrequency = 0.65f;

        [Header("Procedural IK Gait")]
        [SerializeField, Min(0.5f)] private float legSpacing = 1.65f;
        [SerializeField, Range(15f, 80f)] private float legRotation = 45f;
        [SerializeField, Min(0.2f)] private float stepLength = 1.6f;
        [SerializeField, Min(0.05f)] private float stepHeight = 0.65f;
        [SerializeField, Min(0.5f)] private float stepSpeed = 5.5f;
        [SerializeField, Range(0f, 0.5f)] private float strideLeadFactor = 0.22f;
        [SerializeField, Min(0.1f)] private float bodyHeightSmooth = 6f;
        [SerializeField, Range(0f, 0.3f)] private float walkBobAmplitude = 0.08f;
        [SerializeField] private LayerMask ground = 1;

        // 0 - Front Right, 1 - Back Left (Pair 0), 2 - Front Left, 3 - Back Right (Pair 1)
        [SerializeField] private ChainIKConstraint[] ikComponents = new ChainIKConstraint[4];
        [SerializeField] private Transform centralBody;
        [SerializeField] private RigBuilder rigBuilder;
        [SerializeField] private BoneRenderer boneRenderer;

        public event Action<Vector3, float, float> onHushPulse;

        private readonly NetworkVariable<Vector3> netListenTarget = new(
            Vector3.zero,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> netHasListenTarget = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly Transform[] legsTargets = new Transform[4];
        private readonly Vector3[] startTargets = new Vector3[4];
        private readonly Vector3[] currentTargets = new Vector3[4];
        private readonly float[] legsRotation = new float[4];
        private readonly float[] pairLerp = { 1f, 1f };

        private bool ikInitialized;
        private Vector3 lastSampledRootPos = new(float.PositiveInfinity, 0f, 0f);
        private float lastSampledYaw = float.PositiveInfinity;
        private Vector3 lastRootPosition;
        private Vector3 estimatedVelocity;
        private float initialBodyLocalY;
        private bool hasInitialBodyY;

        private Quaternion headInitialLocalRotation;
        private Vector3 headLocalUpAxis = Vector3.up;
        private bool hasHeadPose;
        private float currentHeadYaw;

        private float soundMemoryUntilTime;
        private Vector3 lastCapturerCenter;
        private float externalLurePriorityUntil;
        private float walkerNextStepTime;
        private float lastStepPitch = 1f;

        #region Initialization & Cleanup

        protected override void Awake()
        {
            base.Awake();

            if (rigBuilder == null) rigBuilder = GetComponentInChildren<RigBuilder>(true);
            if (boneRenderer == null) boneRenderer = GetComponentInChildren<BoneRenderer>(true);
            if (boneRenderer != null) boneRenderer.enabled = false;

            if (centralBody != null)
            {
                initialBodyLocalY = centralBody.localPosition.y;
                hasInitialBodyY = true;
            }

            if (headBone != null)
            {
                headInitialLocalRotation = headBone.localRotation;
                headLocalUpAxis = headBone.InverseTransformDirection(transform.up);
                if (headLocalUpAxis.sqrMagnitude < 0.0001f) headLocalUpAxis = Vector3.up;
                else headLocalUpAxis.Normalize();
                hasHeadPose = true;
            }

            lastRootPosition = transform.position;
        }

        protected override void Start()
        {
            base.Start();
            InitializeProceduralIk();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            lastRootPosition = transform.position;
            InitializeProceduralIk();
            SnapFeetToGround();
        }

        public override void OnNetworkDespawn()
        {
            CleanupLegTargets();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            CleanupLegTargets();
            base.OnDestroy();
        }

        private void InitializeProceduralIk()
        {
            if (ikInitialized || ikComponents == null || ikComponents.Length < 4) return;

            for (int i = 0; i < 4; i++)
            {
                if (ikComponents[i] == null || ikComponents[i].data.tip == null) return;
            }

            for (int i = 0; i < 4; i++)
            {
                var targetObj = new GameObject($"{name}_IKTarget_{i}");
                if (gameObject.scene.IsValid())
                {
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(targetObj, gameObject.scene);
                }

                Vector3 tipPos = ikComponents[i].data.tip.position;
                targetObj.transform.position = tipPos;

                var data = ikComponents[i].data;
                data.target = targetObj.transform;
                ikComponents[i].data = data;

                legsTargets[i] = targetObj.transform;
                startTargets[i] = tipPos;
                currentTargets[i] = tipPos;
            }

            if (rigBuilder != null)
            {
                rigBuilder.enabled = true;
                rigBuilder.Build();
            }

            ikInitialized = true;
            pairLerp[0] = 1f;
            pairLerp[1] = 1f;
            lastSampledRootPos = new Vector3(float.PositiveInfinity, 0f, 0f);
            lastSampledYaw = float.PositiveInfinity;
        }

        private void SnapFeetToGround()
        {
            if (!ikInitialized) return;

            UpdateLegAngles();
            for (int i = 0; i < 4; i++)
            {
                if (legsTargets[i] == null) continue;
                Vector3 grounded = RaycastToTarget(CalculateTargetOffset(legsRotation[i], legSpacing));
                legsTargets[i].position = grounded;
                startTargets[i] = grounded;
                currentTargets[i] = grounded;
            }

            pairLerp[0] = 1f;
            pairLerp[1] = 1f;
            lastSampledRootPos = transform.position;
            lastSampledYaw = transform.eulerAngles.y;
        }

        private void CleanupLegTargets()
        {
            for (int i = 0; i < legsTargets.Length; i++)
            {
                if (legsTargets[i] != null)
                {
                    Destroy(legsTargets[i].gameObject);
                    legsTargets[i] = null;
                }
            }
            ikInitialized = false;
        }

        #endregion

        #region Entity State Hooks

        protected override void OnFreezeStateChange(bool oldV, bool isFreezed)
        {
            base.OnFreezeStateChange(oldV, isFreezed);
            if (agent != null)
            {
                agent.speed = isFreezed ? 0f : GetDesiredSpeedForState();
            }
        }

        protected override void BeginCaptureLockServer()
        {
            base.BeginCaptureLockServer();
            if (rigBuilder != null) rigBuilder.enabled = false;
        }

        protected override void KillEntity()
        {
            if (rigBuilder != null) rigBuilder.enabled = false;
            base.KillEntity();
        }

        protected override void ReviveEntity()
        {
            base.ReviveEntity();
            if (rigBuilder != null && ikInitialized) rigBuilder.enabled = true;
            SnapFeetToGround();
        }

        protected override float GetTetherBaseSpeedServer()
        {
            return GetDesiredSpeedForState();
        }

        private float GetDesiredSpeedForState()
        {
            return (enemyState == EnemyState.IsChasingPlayer ||
                    enemyState == EnemyState.IsChasingSound ||
                    enemyState == EnemyState.IsRunning)
                ? chaseSpeed
                : defaultSpeed;
        }

        #endregion

        #region Blind Sound-Hunting AI

        protected override void Think()
        {
            if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return;

            if (ChasePlayer(overAggresive)) return;

            // Keep investigating the last heard sound or lure until we reach it or memory expires.
            if (enemyState == EnemyState.IsChasingSound)
            {
                bool stillTravelling = agent.pathPending ||
                    (agent.hasPath && agent.pathStatus == NavMeshPathStatus.PathComplete &&
                     agent.remainingDistance > agent.stoppingDistance + 0.35f);

                if (stillTravelling)
                {
                    if (!IsEffectActive(EffectType.Freeze)) agent.speed = chaseSpeed;
                    return;
                }

                if (Time.time < soundMemoryUntilTime)
                {
                    return;
                }

                netHasListenTarget.Value = false;
                enemyState = EnemyState.IsMoving;
            }

            if (agent.remainingDistance > agent.stoppingDistance && agent.pathStatus == NavMeshPathStatus.PathComplete)
            {
                return;
            }

            netHasListenTarget.Value = false;
            Move();
        }

        protected override bool ChasePlayer(bool countEnemies = false)
        {
            GameObject heardPlayer = FindClosestHeardPlayerServer();
            if (heardPlayer != null)
            {
                Vector3 target = heardPlayer.transform.position;
                if (agent != null && agent.isOnNavMesh && (agent.destination - target).sqrMagnitude > 0.25f)
                {
                    agent.SetDestination(target);
                }

                enemyState = EnemyState.IsChasingPlayer;
                if (agent != null && !IsEffectActive(EffectType.Freeze))
                {
                    agent.speed = chaseSpeed;
                }

                netListenTarget.Value = target;
                netHasListenTarget.Value = true;
                soundMemoryUntilTime = Time.time + soundMemoryDuration;
                return true;
            }

            if (enemyState == EnemyState.IsChasingPlayer)
            {
                // Player went silent — finish checking their last heard position at alert speed.
                enemyState = EnemyState.IsChasingSound;
                soundMemoryUntilTime = Time.time + soundMemoryDuration;
                return false;
            }

            if (agent != null && !IsEffectActive(EffectType.Freeze) &&
                enemyState != EnemyState.IsRunning && enemyState != EnemyState.IsChasingSound)
            {
                agent.speed = defaultSpeed;
            }

            return false;
        }

        private GameObject FindClosestHeardPlayerServer()
        {
            if (NetworkManager.Singleton == null) return null;

            var clients = NetworkManager.Singleton.ConnectedClientsList;
            GameObject closest = null;
            float closestDistSq = float.MaxValue;
            Vector3 myPos = transform.position;

            for (int i = 0; i < clients.Count; i++)
            {
                NetworkClient client = clients[i];
                if (client.PlayerObject == null) continue;
                if (!client.PlayerObject.TryGetComponent(out PlayerMovement playerMov)) continue;
                if (playerMov.human == null || playerMov.human.isDead.Value) continue;

                float radius = playerMov.currentNoiseRadius.Value;
                if (radius <= 0.1f) continue;

                // Quiet crouching stays below standing walk noise; crouch-running equals walkNoiseRadius and IS heard.
                if (ignoreQuietCrouch && playerMov.IsCrouching && radius < playerMov.walkNoiseRadius - 0.01f)
                {
                    continue;
                }

                float effectiveRadius = radius * hearingMultiplier;
                float distSq = (myPos - playerMov.transform.position).sqrMagnitude;
                if (distSq <= effectiveRadius * effectiveRadius && distSq < closestDistSq)
                {
                    closestDistSq = distSq;
                    closest = playerMov.gameObject;
                }
            }

            return closest;
        }

        public override void Lure(Vector3 coords)
        {
            if (!IsServer || isDead.Value || IsBeingCaptured || IsEffectActive(EffectType.Asleep) ||
                enemyState == EnemyState.IsRunning || agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            {
                return;
            }

            if (!luresOverridePursuit && enemyState < EnemyState.IsChasingSound) return;

            // Ignore the capturer's own LeafBlower noise while already tethered so we don't drop
            // live capturer tracking or overwrite chase state with stale lure coordinates.
            if (IsBeingTethered && (coords - lastCapturerCenter).sqrMagnitude <= 4f * 4f)
            {
                netListenTarget.Value = lastCapturerCenter;
                netHasListenTarget.Value = true;
                soundMemoryUntilTime = Time.time + soundMemoryDuration;
                return;
            }

            if (agent.SetDestination(coords))
            {
                enemyState = EnemyState.IsChasingSound;
                netListenTarget.Value = coords;
                netHasListenTarget.Value = true;
                soundMemoryUntilTime = Time.time + soundMemoryDuration;
                if (IsBeingTethered)
                {
                    externalLurePriorityUntil = Time.time + 1.5f;
                }
                if (!IsEffectActive(EffectType.Freeze))
                {
                    agent.speed = chaseSpeed;
                }
            }
        }

        protected override void OnCaptureProgressUpdatedServer(float previousProgress, float currentProgress, Vector3 capturerCenter)
        {
            base.OnCaptureProgressUpdatedServer(previousProgress, currentProgress, capturerCenter);

            lastCapturerCenter = capturerCenter;
            if (!IsBeingTethered || isDead.Value || IsEffectActive(EffectType.Freeze) ||
                IsEffectActive(EffectType.Asleep) || enemyState == EnemyState.IsRunning)
            {
                return;
            }

            if (Time.time < externalLurePriorityUntil) return;

            // Continuously track the active LeafBlower stream source in real time instead of
            // lagging behind periodic SoundProducer lure ticks.
            netListenTarget.Value = capturerCenter;
            netHasListenTarget.Value = true;
            soundMemoryUntilTime = Time.time + soundMemoryDuration;
            enemyState = EnemyState.IsChasingPlayer;

            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh &&
                (agent.destination - capturerCenter).sqrMagnitude > 0.2f * 0.2f)
            {
                agent.SetDestination(capturerCenter);
            }
        }

        protected override void OnCaptureStruggleServer(int stage, Vector3 capturerCenter)
        {
            BeginStruggleBurstServer(hushStruggleAlertRadius);

            VoiceChat.ApplyHushJamServer(transform.position, hushJamRadius, hushJamDuration);
            HushPulseClientRpc(transform.position, hushJamRadius, hushJamDuration);

            netListenTarget.Value = capturerCenter;
            netHasListenTarget.Value = true;
            soundMemoryUntilTime = Time.time + soundMemoryDuration;

            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
            {
                agent.SetDestination(capturerCenter);
                enemyState = EnemyState.IsChasingPlayer;
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void HushPulseClientRpc(Vector3 origin, float radius, float duration)
        {
            if (hushPulseVfx != null)
            {
                hushPulseVfx.Play();
            }

            if (hushPulseClip != null)
            {
                AudioSource src = hushPulseAudioSource != null ? hushPulseAudioSource : audioSource;
                if (src != null) src.PlayOneShot(hushPulseClip);
            }

            Transform localPlayerTransform = PlayerMovement.Instance != null
                ? PlayerMovement.Instance.transform
                : NetworkManager.Singleton?.LocalClient?.PlayerObject?.transform;

            if (localPlayerTransform != null &&
                (localPlayerTransform.position - origin).sqrMagnitude <= radius * radius)
            {
                VoiceChat.ApplyLocalHushJam(duration);
            }

            onHushPulse?.Invoke(origin, radius, duration);
        }

        #endregion

        #region Procedural IK & Head Orientation

        protected override void Update()
        {
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
            {
                Vector3 instantVel = (transform.position - lastRootPosition) / dt;
                instantVel.y = 0f;
                estimatedVelocity = Vector3.Lerp(estimatedVelocity, instantVel, Mathf.Clamp01(dt * 10f));
                lastRootPosition = transform.position;
            }

            base.Update();
        }

        protected override void PlayStepsSound(float cooldown, float speedFactor = 0f)
        {
            if (audioSource == null || Time.time < walkerNextStepTime) return;
            if (stepSounds == null || stepSounds.Length == 0) return;

            walkerNextStepTime = Time.time + cooldown;
            if (stepSoundRadius > 0f)
            {
                audioSource.maxDistance = stepSoundRadius;
            }

            float minPitch = Mathf.Min(stepPitchMin, stepPitchMax);
            float maxPitch = Mathf.Max(stepPitchMin, stepPitchMax);
            float pitch = UnityEngine.Random.Range(minPitch, maxPitch);
            if (maxPitch - minPitch > 0.12f && Mathf.Abs(pitch - lastStepPitch) < 0.06f)
            {
                pitch = Mathf.Clamp(pitch + (pitch >= lastStepPitch ? 0.08f : -0.08f), minPitch, maxPitch);
            }
            lastStepPitch = pitch;

            audioSource.pitch = Mathf.Clamp(pitch + chasePitchBoost * speedFactor, 0.5f, 2f);
            audioSource.PlayOneShot(stepSounds[UnityEngine.Random.Range(0, stepSounds.Length)]);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();

            if (isDead.Value || IsBeingCaptured || IsEffectActive(EffectType.Asleep) || IsEffectActive(EffectType.Freeze))
            {
                if (IsBeingCaptured && rigBuilder != null && rigBuilder.enabled)
                {
                    rigBuilder.enabled = false;
                }
                return;
            }

            UpdateLegPosition();
            UpdateBodyPosition();
            UpdateHeadTracking();
        }

        private void UpdateLegAngles()
        {
            float yaw = transform.eulerAngles.y;
            // Pair 0 (diagonal): Front Right (0), Back Left (1)
            legsRotation[0] = yaw + legRotation;
            legsRotation[1] = yaw + 180f + legRotation;
            // Pair 1 (diagonal): Front Left (2), Back Right (3)
            legsRotation[2] = yaw - legRotation;
            legsRotation[3] = yaw + 180f - legRotation;
        }

        private void UpdateLegPosition()
        {
            if (!ikInitialized || legsTargets[0] == null) return;

            bool bothPlanted = pairLerp[0] >= 1f && pairLerp[1] >= 1f;
            if (bothPlanted)
            {
                if ((transform.position - lastSampledRootPos).sqrMagnitude < 0.0025f &&
                    Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.y, lastSampledYaw)) < 1f)
                {
                    return;
                }
            }

            UpdateLegAngles();

            Vector3 velocityLead = Vector3.ClampMagnitude(estimatedVelocity * strideLeadFactor, stepLength * 0.65f);
            float speedScale = Mathf.Clamp(estimatedVelocity.magnitude / Mathf.Max(defaultSpeed, 0.5f), 0.75f, 2.2f);
            float effectiveStepSpeed = stepSpeed * speedScale;

            for (int group = 0; group < 2; group++)
            {
                int otherGroup = (group + 1) % 2;
                if (pairLerp[otherGroup] < 1f) continue;

                int firstLeg = group * 2;
                int secondLeg = group * 2 + 1;

                if (pairLerp[group] >= 1f)
                {
                    Vector3 target1 = RaycastToTarget(CalculateTargetOffset(legsRotation[firstLeg], legSpacing) + velocityLead);
                    Vector3 target2 = RaycastToTarget(CalculateTargetOffset(legsRotation[secondLeg], legSpacing) + velocityLead);

                    float stepSq = stepLength * stepLength;
                    if ((target1 - currentTargets[firstLeg]).sqrMagnitude > stepSq ||
                        (target2 - currentTargets[secondLeg]).sqrMagnitude > stepSq)
                    {
                        pairLerp[group] = 0f;
                        startTargets[firstLeg] = legsTargets[firstLeg].position;
                        startTargets[secondLeg] = legsTargets[secondLeg].position;
                        currentTargets[firstLeg] = target1;
                        currentTargets[secondLeg] = target2;
                    }
                }

                if (pairLerp[group] < 1f)
                {
                    pairLerp[group] = Mathf.Min(1f, pairLerp[group] + Time.deltaTime * effectiveStepSpeed);
                    MoveLeg(firstLeg, group);
                    MoveLeg(secondLeg, group);
                }
            }

            if (pairLerp[0] >= 1f && pairLerp[1] >= 1f)
            {
                lastSampledRootPos = transform.position;
                lastSampledYaw = transform.eulerAngles.y;
            }
        }

        private void MoveLeg(int legIdx, int groupIdx)
        {
            if (legsTargets[legIdx] == null) return;

            float t = pairLerp[groupIdx];
            float smoothT = t * t * (3f - 2f * t);
            Vector3 pos = Vector3.Lerp(startTargets[legIdx], currentTargets[legIdx], smoothT);
            pos.y += Mathf.Sin(Mathf.PI * t) * stepHeight;
            legsTargets[legIdx].position = pos;
        }

        private void UpdateBodyPosition()
        {
            if (!ikInitialized || centralBody == null || !hasInitialBodyY) return;

            float sumY = 0f;
            for (int i = 0; i < 4; i++)
            {
                if (legsTargets[i] == null) return;
                sumY += legsTargets[i].position.y;
            }

            float avgGroundDelta = (sumY * 0.25f) - transform.position.y;
            float strideLift = 0f;
            if (pairLerp[0] < 1f) strideLift = Mathf.Sin(Mathf.PI * pairLerp[0]);
            else if (pairLerp[1] < 1f) strideLift = Mathf.Sin(Mathf.PI * pairLerp[1]);

            float targetLocalY = initialBodyLocalY + avgGroundDelta + strideLift * walkBobAmplitude;
            Vector3 localPos = centralBody.localPosition;
            localPos.y = Mathf.Lerp(localPos.y, targetLocalY, Time.deltaTime * bodyHeightSmooth);
            centralBody.localPosition = localPos;
        }

        private void UpdateHeadTracking()
        {
            if (headBone == null || !hasHeadPose) return;

            float targetYaw;
            if (netHasListenTarget.Value)
            {
                Vector3 toTarget = netListenTarget.Value - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    targetYaw = Vector3.SignedAngle(transform.forward, toTarget.normalized, Vector3.up);
                    targetYaw = Mathf.Clamp(targetYaw, -maxHeadYaw, maxHeadYaw);
                }
                else
                {
                    targetYaw = 0f;
                }
            }
            else
            {
                targetYaw = Mathf.Sin(Time.time * patrolScanFrequency * Mathf.PI * 2f) * patrolScanAngle;
            }

            currentHeadYaw = Mathf.Lerp(currentHeadYaw, targetYaw, Time.deltaTime * headTurnSpeed);
            headBone.localRotation = headInitialLocalRotation * Quaternion.AngleAxis(currentHeadYaw, headLocalUpAxis);
        }

        private Vector3 CalculateTargetOffset(float rotationDeg, float radius)
        {
            float rad = rotationDeg * Mathf.Deg2Rad;
            return transform.position + new Vector3(Mathf.Sin(rad) * radius, 0f, Mathf.Cos(rad) * radius);
        }

        private Vector3 RaycastToTarget(Vector3 target)
        {
            int agentType = agent != null ? agent.agentTypeID : 0;
            int areaMask = agent != null ? agent.areaMask : NavMesh.AllAreas;
            var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = areaMask };
            if (NavMesh.SamplePosition(target, out NavMeshHit navHit, stepLength * 2.5f, filter))
            {
                Vector3 snapOrigin = navHit.position + Vector3.up * 0.8f;
                if (Physics.Raycast(snapOrigin, Vector3.down, out RaycastHit snapHit, 1.6f, ground, QueryTriggerInteraction.Ignore))
                {
                    return snapHit.point;
                }
                return navHit.position;
            }

            Vector3 rayOrigin = new Vector3(target.x, transform.position.y + 2.5f, target.z);
            if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, 6f, ground, QueryTriggerInteraction.Ignore))
            {
                return hit.point;
            }

            return new Vector3(target.x, transform.position.y, target.z);
        }

        #endregion

        private void OnDrawGizmosSelected()
        {
            UpdateLegAngles();
            for (int i = 0; i < 4; i++)
            {
                Vector3 ideal = CalculateTargetOffset(legsRotation[i], legSpacing);
                Gizmos.color = Color.red;
                Gizmos.DrawSphere(ideal, 0.15f);
                Gizmos.color = Color.green;
                if (ikInitialized && legsTargets[i] != null)
                {
                    Gizmos.DrawSphere(legsTargets[i].position, 0.18f);
                }
            }

            Gizmos.color = new Color(0.5f, 0.85f, 1f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, hushJamRadius);
        }
    }
}
