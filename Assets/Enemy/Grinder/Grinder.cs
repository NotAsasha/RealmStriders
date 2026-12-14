using System;
using Player;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Enemy.Grinder
{
    /// <summary>
    /// Grinder — an ambush anglerfish meat-grinder monster.
    /// Scuttles on 3 tripod legs while no player is nearby, roots in place when a player approaches,
    /// hypnotizes and pulls players who gaze into its dangling front Eye, and kills instantly on touch.
    /// Counterplay: flank from side/rear outside its front cone, break line of sight, or disable the Eye
    /// with WaterGun (Water), Taser (Freeze), or Flashbang (Blind).
    /// </summary>
    public class Grinder : Enemy
    {
        private struct BonePose
        {
            public Transform Transform;
            public Quaternion InitialLocalRotation;
            public Vector3 InitialLocalPosition;
            public Vector3 LocalRight;
            public Vector3 LocalUp;
            public Vector3 LocalForward;
            public bool Valid;

            public static BonePose Capture(Transform bone, Transform root)
            {
                if (bone == null || root == null) return default;
                Vector3 right = bone.InverseTransformDirection(root.right);
                Vector3 up = bone.InverseTransformDirection(root.up);
                Vector3 fwd = bone.InverseTransformDirection(root.forward);
                return new BonePose
                {
                    Transform = bone,
                    InitialLocalRotation = bone.localRotation,
                    InitialLocalPosition = bone.localPosition,
                    LocalRight = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right,
                    LocalUp = up.sqrMagnitude > 0.0001f ? up.normalized : Vector3.up,
                    LocalForward = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward,
                    Valid = true
                };
            }
        }

        [Header("Grinder - Ambush Behavior")]
        [Tooltip("Stops moving and roots in place whenever any living player is within this distance.")]
        [SerializeField, Min(2f)] private float ambushFreezeRadius = 18f;
        [Tooltip("Slow turn speed (degrees/sec) toward the nearest player while rooted in place.")]
        [SerializeField, Min(0f)] private float rootedTurnSpeed = 28f;
        [Tooltip("Turn speed (degrees/sec) toward the target during a Struggle Hypnosis Surge.")]
        [SerializeField, Min(0f)] private float surgeTurnSpeed = 52f;
        [Tooltip("Duration the hypnotic Eye stays blinded after a Flashbang hits Grinder.")]
        [SerializeField, Min(0.5f)] private float flashbangBlindDuration = 5f;

        [Header("Grinder - Front-Cone Hypnosis")]
        [SerializeField, Min(2f)] private float hypnosisRange = 16f;
        [Tooltip("Half-angle of Grinder's forward cone in degrees (e.g. 65 = 130° front arc; sides/back are safe).")]
        [SerializeField, Range(15f, 180f)] private float frontConeHalfAngle = 65f;
        [Tooltip("How closely the player must look toward the Eye to be pulled.")]
        [SerializeField, Range(8f, 65f)] private float playerLookHalfAngle = 32f;
        [SerializeField, Min(0.1f)] private float hypnosisRampRate = 0.9f;
        [SerializeField, Min(0.5f)] private float hypnosisDecayRate = 3.5f;
        [SerializeField, Min(0.1f)] private float minPullSpeed = 2.8f;
        [SerializeField, Min(0.5f)] private float maxPullSpeed = 8.4f;
        [SerializeField, Min(1f)] private float surgePullSpeed = 11.2f;
        [SerializeField, Min(0.5f)] private float lethalTouchRadius = 1.75f;
        [SerializeField, Range(0f, 1f)] private float maxLookPullStrength = 0.85f;
        [SerializeField, Range(0f, 12f)] private float maxFovReduction = 9.5f;
        [SerializeField] private LayerMask occlusionMask = 1;

        [Header("Grinder - Struggle Surge")]
        [SerializeField, Min(0.5f)] private float hypnosisSurgeDuration = 2.2f;
        [SerializeField, Range(0f, 45f)] private float surgeExtraConeAngle = 20f;
        [SerializeField, Min(0f)] private float grinderStruggleAlertRadius = 20f;

        [Header("Grinder - Skeleton & Presentation")]
        [SerializeField] private Transform bodyBone;
        [SerializeField] private Transform stalkLowerBone;
        [SerializeField] private Transform stalkUpperBone;
        [SerializeField] private Transform jawBone;
        [SerializeField] private Transform legBackLeftBone;
        [SerializeField] private Transform legBackRightBone;
        [SerializeField] private Transform legFrontBone;
        [SerializeField] private Transform crankTransform;
        [SerializeField] private Transform grinderSpinTop;
        [SerializeField] private Transform grinderSpinBottom;
        [SerializeField] private Transform eyeTransform;
        [SerializeField] private Light eyeLight;
        [SerializeField] private AudioSource hypnosisAudioSource;
        [SerializeField] private AudioSource grinderLoopAudioSource;
        [SerializeField] private AudioClip surgeAudioClip;

        [Header("Grinder - Animation Tuning")]
        [SerializeField, Min(0.5f)] private float walkCycleRate = 2.6f;
        [SerializeField, Range(5f, 45f)] private float legSwingAngle = 22f;
        [SerializeField, Range(2f, 35f)] private float stalkSwayAngle = 14f;
        [SerializeField, Min(0.2f)] private float stalkSwayFrequency = 0.85f;
        [SerializeField, Min(1f)] private float eyeTrackSpeed = 8f;
        [SerializeField, Min(0f)] private float idleCrankSpeed = 90f;
        [SerializeField, Min(0f)] private float hypnosisCrankSpeed = 360f;
        [SerializeField, Min(0f)] private float surgeCrankSpeed = 720f;
        [SerializeField, Min(0.1f)] private float rollerSpeedMultiplier = 1.6f;
        [SerializeField, Range(0f, 1f)] private float idleGrinderLoopVolume = 0.55f;
        [SerializeField, Range(0f, 1f)] private float activeGrinderLoopVolume = 0.95f;
        [SerializeField] private Color idleEyeColor = new(1f, 0.72f, 0.28f);
        [SerializeField] private Color surgeEyeColor = new(1f, 0.22f, 0.14f);
        [SerializeField, Min(0f)] private float idleLightIntensity = 1.4f;
        [SerializeField, Min(0f)] private float activeLightIntensity = 4.2f;
        [SerializeField, Min(0f)] private float surgeLightIntensity = 7.5f;

        public event Action onHypnosisSurge;

        private readonly NetworkVariable<bool> netIsRooted = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> netIsBlinded = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> netIsSurging = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> netHasEyeTarget = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Vector3> netEyeLookTarget = new(
            Vector3.zero,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private BonePose bodyPose;
        private BonePose stalkLowerPose;
        private BonePose stalkUpperPose;
        private BonePose jawPose;
        private BonePose legBLPose;
        private BonePose legBRPose;
        private BonePose legFrontPose;
        private Vector3 crankLocalAxis = Vector3.forward;
        private Vector3 topRollerLocalAxis = Vector3.left;
        private Vector3 bottomRollerLocalAxis = Vector3.left;

        private float blindedUntilServerTime;
        private float surgeUntilServerTime;
        private float killGrindUntilTime;
        private Transform serverTurnTarget;

        private float localHypnosisIntensity;
        private float visualExcitement;
        private float rootedBlend;
        private float droopBlend;
        private float walkPhase;
        private float pendulumPhase;
        private float currentSpeedEstimate;
        private Vector3 lastRootPos;
        private float nextIdleEyeTime;
        private Vector3 idleEyeTarget;

        private bool IsHypnosisSuppressed =>
            isDead.Value ||
            IsBeingCaptured ||
            IsEffectActive(EffectType.Asleep) ||
            IsEffectActive(EffectType.Freeze) ||
            IsEffectActive(EffectType.Water) ||
            netIsBlinded.Value;

        #region Initialization

        protected override void Awake()
        {
            base.Awake();
            CaptureBonePoses();
            lastRootPos = transform.position;
        }

        private void CaptureBonePoses()
        {
            bodyPose = BonePose.Capture(bodyBone, transform);
            stalkLowerPose = BonePose.Capture(stalkLowerBone, transform);
            stalkUpperPose = BonePose.Capture(stalkUpperBone, transform);
            jawPose = BonePose.Capture(jawBone, transform);
            legBLPose = BonePose.Capture(legBackLeftBone, transform);
            legBRPose = BonePose.Capture(legBackRightBone, transform);
            legFrontPose = BonePose.Capture(legFrontBone, transform);

            if (crankTransform != null)
            {
                Vector3 axis = crankTransform.InverseTransformDirection(transform.right);
                crankLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.forward;
            }

            if (grinderSpinTop != null)
            {
                Vector3 axis = grinderSpinTop.InverseTransformDirection(transform.right);
                topRollerLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.left;
            }

            if (grinderSpinBottom != null)
            {
                Vector3 axis = grinderSpinBottom.InverseTransformDirection(transform.right);
                bottomRollerLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.left;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            lastRootPos = transform.position;
            pendulumPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            if (eyeTransform != null)
            {
                idleEyeTarget = eyeTransform.position + transform.forward * 5f;
            }

            if (hypnosisAudioSource != null && hypnosisAudioSource.clip != null)
            {
                hypnosisAudioSource.loop = true;
                hypnosisAudioSource.volume = 0f;
                if (!hypnosisAudioSource.isPlaying) hypnosisAudioSource.Play();
            }

            if (grinderLoopAudioSource != null && grinderLoopAudioSource.clip != null)
            {
                grinderLoopAudioSource.loop = true;
                grinderLoopAudioSource.volume = idleGrinderLoopVolume;
                grinderLoopAudioSource.pitch = 0.92f;
                if (!grinderLoopAudioSource.isPlaying) grinderLoopAudioSource.Play();
            }
        }

        public override void OnNetworkDespawn()
        {
            localHypnosisIntensity = 0f;
            if (hypnosisAudioSource != null && hypnosisAudioSource.isPlaying)
            {
                hypnosisAudioSource.Stop();
            }
            if (grinderLoopAudioSource != null && grinderLoopAudioSource.isPlaying)
            {
                grinderLoopAudioSource.Stop();
            }
            base.OnNetworkDespawn();
        }

        #endregion

        #region Server AI, Ambush & Counterplay

        protected override void Think()
        {
            if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh) return;

            UpdateServerTimers();

            bool playerNearby = TryFindNearestLivingPlayerServer(out GameObject nearestPlayer, out GameObject frontTarget);
            netIsRooted.Value = playerNearby;
            serverTurnTarget = nearestPlayer != null ? nearestPlayer.transform : null;

            if (frontTarget != null && !IsHypnosisSuppressed)
            {
                netEyeLookTarget.Value = frontTarget.transform.position + Vector3.up * 1.45f;
                netHasEyeTarget.Value = true;
            }
            else if (nearestPlayer != null && !IsHypnosisSuppressed)
            {
                netEyeLookTarget.Value = nearestPlayer.transform.position + Vector3.up * 1.45f;
                netHasEyeTarget.Value = true;
            }
            else
            {
                netHasEyeTarget.Value = false;
            }

            // Core Grinder rule: stops moving completely when any living player is nearby.
            if (playerNearby)
            {
                if (agent.hasPath) agent.ResetPath();
                agent.velocity = Vector3.zero;
                enemyState = EnemyState.IsChasingPlayer;
                TryKillTouchingPlayerServer(nearestPlayer);
                return;
            }

            // No player nearby — slowly relocate to a new ambush spot.
            if (agent.remainingDistance > agent.stoppingDistance && agent.pathStatus == NavMeshPathStatus.PathComplete)
            {
                return;
            }

            Move();
        }

        private void UpdateServerTimers()
        {
            bool blinded = Time.time < blindedUntilServerTime;
            if (netIsBlinded.Value != blinded) netIsBlinded.Value = blinded;

            bool surging = Time.time < surgeUntilServerTime && !IsHypnosisSuppressed;
            if (netIsSurging.Value != surging) netIsSurging.Value = surging;
        }

        private bool TryFindNearestLivingPlayerServer(out GameObject nearestPlayer, out GameObject frontConePlayer)
        {
            nearestPlayer = null;
            frontConePlayer = null;

            if (NetworkManager.Singleton == null) return false;

            float freezeSq = ambushFreezeRadius * ambushFreezeRadius;
            float hypSq = hypnosisRange * hypnosisRange;
            float bestFreezeDistSq = float.MaxValue;
            float bestFrontDistSq = float.MaxValue;
            float effectiveCone = frontConeHalfAngle + (netIsSurging.Value ? surgeExtraConeAngle : 0f);
            Vector3 myPos = transform.position;
            Vector3 myFwd = transform.forward;
            myFwd.y = 0f;
            if (myFwd.sqrMagnitude < 0.001f) myFwd = Vector3.forward;
            myFwd.Normalize();

            var clients = NetworkManager.Singleton.ConnectedClientsList;
            for (int i = 0; i < clients.Count; i++)
            {
                NetworkClient client = clients[i];
                if (client.PlayerObject == null) continue;
                if (!client.PlayerObject.TryGetComponent(out Human human) || human.isDead.Value) continue;

                Vector3 delta = client.PlayerObject.transform.position - myPos;
                float distSq = delta.sqrMagnitude;
                if (distSq <= freezeSq && distSq < bestFreezeDistSq)
                {
                    bestFreezeDistSq = distSq;
                    nearestPlayer = client.PlayerObject.gameObject;
                }

                if (distSq <= hypSq)
                {
                    Vector3 flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude < 0.001f || Vector3.Angle(myFwd, flat.normalized) <= effectiveCone)
                    {
                        if (distSq < bestFrontDistSq)
                        {
                            bestFrontDistSq = distSq;
                            frontConePlayer = client.PlayerObject.gameObject;
                        }
                    }
                }
            }

            return nearestPlayer != null;
        }

        public override void Lure(Vector3 coords)
        {
            // Only relocates to sounds when no player is nearby; stays rooted in ambush otherwise.
            if (!IsServer || netIsRooted.Value) return;
            base.Lure(coords);
        }

        public override void Run(Vector3 sourcePosition)
        {
            if (!IsServer || isDead.Value || IsBeingCaptured || IsEffectActive(EffectType.Asleep)) return;

            // Flashbang blinds Grinder's hypnotic eye and cancels any active Surge.
            blindedUntilServerTime = Mathf.Max(blindedUntilServerTime, Time.time + flashbangBlindDuration);
            netIsBlinded.Value = true;
            surgeUntilServerTime = 0f;
            netIsSurging.Value = false;

            if (!netIsRooted.Value)
            {
                base.Run(sourcePosition);
            }
        }

        protected override void OnCaptureStruggleServer(int stage, Vector3 capturerCenter)
        {
            BeginStruggleBurstServer(grinderStruggleAlertRadius);

            if (IsHypnosisSuppressed) return;

            surgeUntilServerTime = Time.time + hypnosisSurgeDuration;
            netIsSurging.Value = true;
            netEyeLookTarget.Value = capturerCenter + Vector3.up * 1.4f;
            netHasEyeTarget.Value = true;
            HypnosisSurgeClientRpc();
        }

        [ClientRpc]
        private void HypnosisSurgeClientRpc()
        {
            if (surgeAudioClip != null)
            {
                AudioSource src = audioSource;
                if (src != null) src.PlayOneShot(surgeAudioClip);
            }
            onHypnosisSurge?.Invoke();
        }

        [ClientRpc]
        protected override void BiteClientRpc(NetworkObjectReference obj)
        {
            killGrindUntilTime = Time.time + 1.6f;
            base.BiteClientRpc(obj);
        }

        #endregion

        #region Local Client Hypnosis Pull

        protected override void Update()
        {
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
            {
                Vector3 delta = transform.position - lastRootPos;
                delta.y = 0f;
                float speed = delta.magnitude / dt;
                currentSpeedEstimate = Mathf.Lerp(currentSpeedEstimate, speed, Mathf.Clamp01(dt * 10f));
                lastRootPos = transform.position;
            }

            if (IsServer)
            {
                UpdateServerTimers();
                UpdateRootedTurnServer(dt);
            }

            base.Update();

            if (IsClient && IsSpawned)
            {
                UpdateLocalHypnosis(dt);
            }
        }

        private void TryKillTouchingPlayerServer(GameObject playerObj)
        {
            if (playerObj == null || isDead.Value || IsBeingCaptured ||
                IsEffectActive(EffectType.Freeze) || IsEffectActive(EffectType.Asleep))
            {
                return;
            }

            Vector3 mawCenter = transform.position + transform.forward * 0.55f;
            Vector3 delta = playerObj.transform.position - mawCenter;
            delta.y = 0f;
            if (delta.sqrMagnitude > lethalTouchRadius * lethalTouchRadius) return;

            if (playerObj.TryGetComponent(out Entity target) && !target.isDead.Value)
            {
                BiteClientRpc(playerObj);
                target.AddHealth(-damage);
            }
        }

        private void UpdateRootedTurnServer(float dt)
        {
            if (!netIsRooted.Value || serverTurnTarget == null || isDead.Value || IsBeingCaptured ||
                IsEffectActive(EffectType.Asleep) || IsEffectActive(EffectType.Freeze) || netIsBlinded.Value)
            {
                return;
            }

            Vector3 toTarget = serverTurnTarget.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.01f) return;

            float turnSpeed = netIsSurging.Value ? surgeTurnSpeed : rootedTurnSpeed;
            if (turnSpeed <= 0f) return;

            Quaternion desiredRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, desiredRot, turnSpeed * dt);
        }

        private void UpdateLocalHypnosis(float dt)
        {
            bool pulling = false;
            Vector3 eyePos = eyeTransform != null ? eyeTransform.position : transform.position + Vector3.up * 1.95f;
            PlayerMovement pm = PlayerMovement.Instance;
            CameraMovement cam = CameraMovement.Instance;

            if (!IsHypnosisSuppressed && pm != null && cam != null && pm.IsSpawned &&
                pm.human != null && !pm.human.isDead.Value && !pm.isPaused && !pm.isInInteraction &&
                !pm.human.IsEffectActive(EffectType.Freeze))
            {
                Vector3 camPos = cam.transform.position;
                Vector3 toEye = eyePos - camPos;
                float dist = toEye.magnitude;

                if (dist > 0.2f && dist <= hypnosisRange)
                {
                    Vector3 myFwd = transform.forward;
                    myFwd.y = 0f;
                    if (myFwd.sqrMagnitude < 0.001f) myFwd = Vector3.forward;
                    myFwd.Normalize();

                    Vector3 toPlayerFlat = camPos - transform.position;
                    toPlayerFlat.y = 0f;
                    float effectiveFrontCone = frontConeHalfAngle + (netIsSurging.Value ? surgeExtraConeAngle : 0f);
                    bool insideFrontCone = toPlayerFlat.sqrMagnitude < 0.01f ||
                        Vector3.Angle(myFwd, toPlayerFlat.normalized) <= effectiveFrontCone;

                    float closeLookBonus = (dist < 3.2f && localHypnosisIntensity > 0.3f) ? 28f : 0f;
                    float effectiveLookAngle = playerLookHalfAngle + (netIsSurging.Value ? 8f : 0f) + closeLookBonus;
                    bool lookingAtEye = Vector3.Angle(cam.transform.forward, toEye / dist) <= effectiveLookAngle;

                    if (insideFrontCone && lookingAtEye &&
                        !Physics.Linecast(camPos, eyePos, occlusionMask, QueryTriggerInteraction.Ignore))
                    {
                        pulling = true;
                        float ramp = netIsSurging.Value ? hypnosisRampRate * 3.5f : hypnosisRampRate;
                        localHypnosisIntensity = Mathf.MoveTowards(localHypnosisIntensity, 1f, ramp * dt);
                        if (netIsSurging.Value && localHypnosisIntensity < 0.75f)
                        {
                            localHypnosisIntensity = 0.75f;
                        }

                        // Pull player horizontally toward Grinder's grinding chute
                        Vector3 pullDir = transform.position - pm.transform.position;
                        pullDir.y = 0f;
                        if (pullDir.sqrMagnitude > 0.01f)
                        {
                            pullDir.Normalize();
                            float closenessBoost = Mathf.Lerp(0.85f, 1.25f, 1f - Mathf.Clamp01(dist / hypnosisRange));
                            float targetMax = netIsSurging.Value ? surgePullSpeed : maxPullSpeed;
                            float pullSpeed = Mathf.Lerp(minPullSpeed, targetMax, localHypnosisIntensity) * closenessBoost;
                            pm.AddExternalPull(pullDir * pullSpeed);
                        }

                        // Gently pull player gaze toward the dangling Eye and narrow FOV
                        float lookStrength = Mathf.Lerp(0.22f, maxLookPullStrength, localHypnosisIntensity);
                        if (netIsSurging.Value) lookStrength = Mathf.Min(1f, lookStrength * 1.2f);
                        float fovReduction = maxFovReduction * localHypnosisIntensity;
                        cam.AddLookPull(eyePos, lookStrength, fovReduction);
                    }
                }
            }

            if (!pulling)
            {
                localHypnosisIntensity = Mathf.MoveTowards(localHypnosisIntensity, 0f, hypnosisDecayRate * dt);
            }

            if (hypnosisAudioSource != null)
            {
                float targetVol = IsHypnosisSuppressed ? 0f : Mathf.Clamp01(localHypnosisIntensity * 0.85f);
                hypnosisAudioSource.volume = Mathf.Lerp(hypnosisAudioSource.volume, targetVol, dt * 8f);
                hypnosisAudioSource.pitch = Mathf.Lerp(0.85f, netIsSurging.Value ? 1.45f : 1.2f, localHypnosisIntensity);
            }
        }

        #endregion

        #region Procedural Skeleton Animation

        protected override void LateUpdate()
        {
            base.LateUpdate();

            float dt = Time.deltaTime;
            bool frozenOrDead = isDead.Value || IsEffectActive(EffectType.Freeze);
            if (frozenOrDead)
            {
                UpdateEyeLight(dt, suppressed: true);
                UpdateGrinderLoopAudio(dt, active: false, violent: false);
                return;
            }

            bool suppressed = IsHypnosisSuppressed;
            bool surging = netIsSurging.Value && !suppressed;
            bool grindingKill = Time.time < killGrindUntilTime;

            float targetExcitement = 0f;
            if (!suppressed)
            {
                targetExcitement = Mathf.Max(localHypnosisIntensity, netHasEyeTarget.Value ? 0.45f : 0f);
                if (surging || grindingKill) targetExcitement = 1f;
            }
            visualExcitement = Mathf.Lerp(visualExcitement, targetExcitement, dt * 6f);
            rootedBlend = Mathf.Lerp(rootedBlend, netIsRooted.Value ? 1f : 0f, dt * 6f);
            droopBlend = Mathf.Lerp(droopBlend, (netIsBlinded.Value || IsEffectActive(EffectType.Water)) ? 1f : 0f, dt * 5f);

            float moveFactor = Mathf.Clamp01(currentSpeedEstimate / Mathf.Max(defaultSpeed, 0.5f)) * (1f - rootedBlend);
            walkPhase += dt * (walkCycleRate * Mathf.PI * 2f) * Mathf.Max(0.15f, moveFactor);
            float swayFreq = stalkSwayFrequency * Mathf.Lerp(1f, 1.85f, visualExcitement);
            pendulumPhase += dt * swayFreq * Mathf.PI * 2f;

            AnimateBody(moveFactor, surging || grindingKill);
            AnimateTripodLegs(moveFactor);
            AnimateAnglerStalk(moveFactor);
            AnimateJaw(surging || grindingKill);
            AnimateCrankAndRollers(dt, suppressed, surging || grindingKill);
            AnimateEye(dt, suppressed);
            UpdateEyeLight(dt, suppressed);
            UpdateGrinderLoopAudio(dt, active: !IsBeingCaptured && !IsEffectActive(EffectType.Asleep), violent: surging || grindingKill);
        }

        private void AnimateBody(float moveFactor, bool violent)
        {
            if (!bodyPose.Valid) return;

            float walkBob = Mathf.Abs(Mathf.Sin(walkPhase)) * 0.07f * moveFactor;
            float rootSquat = -0.09f * rootedBlend;
            Vector3 pos = bodyPose.InitialLocalPosition;
            pos.y += walkBob + rootSquat;
            bodyPose.Transform.localPosition = pos;

            float walkRoll = Mathf.Sin(walkPhase) * 4.5f * moveFactor;
            float shudder = (violent ? 2.4f : 0.7f * visualExcitement) * Mathf.Sin(Time.time * 42f);
            Quaternion rot = bodyPose.InitialLocalRotation
                * Quaternion.AngleAxis(walkRoll + shudder, bodyPose.LocalForward)
                * Quaternion.AngleAxis(3.5f * visualExcitement, bodyPose.LocalRight);
            bodyPose.Transform.localRotation = rot;
        }

        private void AnimateTripodLegs(float moveFactor)
        {
            AnimateSingleLeg(legFrontPose, walkPhase, moveFactor, rootFlareSign: 1f);
            AnimateSingleLeg(legBLPose, walkPhase + Mathf.PI * 0.6667f, moveFactor, rootFlareSign: -1f);
            AnimateSingleLeg(legBRPose, walkPhase + Mathf.PI * 1.3333f, moveFactor, rootFlareSign: -1f);
        }

        private void AnimateSingleLeg(BonePose pose, float phase, float moveFactor, float rootFlareSign)
        {
            if (!pose.Valid) return;

            float swing = Mathf.Sin(phase) * legSwingAngle * moveFactor;
            float lift = Mathf.Max(0f, Mathf.Cos(phase)) * (legSwingAngle * 0.45f) * moveFactor;
            float rootAnchor = 8f * rootedBlend * rootFlareSign;

            pose.Transform.localRotation = pose.InitialLocalRotation
                * Quaternion.AngleAxis(swing + rootAnchor, pose.LocalRight)
                * Quaternion.AngleAxis(lift * rootFlareSign, pose.LocalForward);
        }

        private void AnimateAnglerStalk(float moveFactor)
        {
            float swayAmplitude = stalkSwayAngle * (1f - droopBlend * 0.8f) * Mathf.Lerp(0.65f, 1.35f, visualExcitement);
            float lowerSway = Mathf.Sin(pendulumPhase) * swayAmplitude;
            float upperSway = Mathf.Sin(pendulumPhase - 0.7f) * swayAmplitude * 1.25f;

            float walkNod = Mathf.Sin(walkPhase * 2f) * 5f * moveFactor;
            float hungryLean = 10f * visualExcitement;
            float droop = 26f * droopBlend;

            if (stalkLowerPose.Valid)
            {
                stalkLowerPose.Transform.localRotation = stalkLowerPose.InitialLocalRotation
                    * Quaternion.AngleAxis(lowerSway, stalkLowerPose.LocalForward)
                    * Quaternion.AngleAxis(walkNod + hungryLean + droop, stalkLowerPose.LocalRight);
            }

            if (stalkUpperPose.Valid)
            {
                stalkUpperPose.Transform.localRotation = stalkUpperPose.InitialLocalRotation
                    * Quaternion.AngleAxis(upperSway, stalkUpperPose.LocalForward)
                    * Quaternion.AngleAxis(droop * 0.85f - hungryLean * 0.4f, stalkUpperPose.LocalRight);
            }
        }

        private void AnimateJaw(bool violent)
        {
            if (!jawPose.Valid) return;

            float idleBreath = Mathf.Sin(Time.time * 2.2f) * 3f;
            float openAngle = 14f * visualExcitement + (violent ? 10f : 0f);
            float chatterFreq = violent ? 34f : 18f;
            float chatterAmp = violent ? 9f : 5.5f * visualExcitement;
            float chatter = Mathf.Sin(Time.time * chatterFreq) * chatterAmp;

            jawPose.Transform.localRotation = jawPose.InitialLocalRotation
                * Quaternion.AngleAxis(idleBreath + openAngle + chatter, jawPose.LocalRight);
        }

        private void AnimateCrankAndRollers(float dt, bool suppressed, bool violent)
        {
            float speed = violent
                ? surgeCrankSpeed
                : suppressed
                    ? idleCrankSpeed
                    : Mathf.Lerp(idleCrankSpeed, hypnosisCrankSpeed, visualExcitement);

            if (speed <= 0.01f) return;

            if (crankTransform != null)
            {
                crankTransform.Rotate(crankLocalAxis, speed * dt, Space.Self);
            }

            float rollerStep = speed * rollerSpeedMultiplier * dt;
            // Counter-rotate top (+) and bottom (-) spiked rollers around root +Right so both pull inward.
            if (grinderSpinTop != null)
            {
                grinderSpinTop.Rotate(topRollerLocalAxis, rollerStep, Space.Self);
            }
            if (grinderSpinBottom != null)
            {
                grinderSpinBottom.Rotate(bottomRollerLocalAxis, -rollerStep, Space.Self);
            }
        }

        private void UpdateGrinderLoopAudio(float dt, bool active, bool violent)
        {
            if (grinderLoopAudioSource == null || grinderLoopAudioSource.clip == null) return;

            if (!active)
            {
                grinderLoopAudioSource.volume = Mathf.Lerp(grinderLoopAudioSource.volume, 0f, dt * 10f);
                if (grinderLoopAudioSource.volume <= 0.01f && grinderLoopAudioSource.isPlaying)
                {
                    grinderLoopAudioSource.Pause();
                }
                return;
            }

            if (!grinderLoopAudioSource.isPlaying)
            {
                grinderLoopAudioSource.UnPause();
                if (!grinderLoopAudioSource.isPlaying) grinderLoopAudioSource.Play();
            }

            float targetVol = violent
                ? activeGrinderLoopVolume
                : Mathf.Lerp(idleGrinderLoopVolume, activeGrinderLoopVolume, visualExcitement);
            float targetPitch = violent
                ? 1.5f
                : Mathf.Lerp(0.92f, 1.28f, visualExcitement);

            grinderLoopAudioSource.volume = Mathf.Lerp(grinderLoopAudioSource.volume, targetVol, dt * 7f);
            grinderLoopAudioSource.pitch = Mathf.Lerp(grinderLoopAudioSource.pitch, targetPitch, dt * 7f);
        }

        private void AnimateEye(float dt, bool suppressed)
        {
            if (eyeTransform == null) return;

            Vector3 targetPos;
            if (netIsBlinded.Value)
            {
                // Dart erratically while blinded by Flashbang
                Vector3 jitter = new Vector3(
                    Mathf.Sin(Time.time * 19f),
                    Mathf.Cos(Time.time * 23f) - 0.6f,
                    Mathf.Sin(Time.time * 13f));
                targetPos = eyeTransform.position + transform.TransformDirection(Vector3.forward + jitter * 0.6f);
            }
            else if (localHypnosisIntensity > 0.05f && CameraMovement.Instance != null)
            {
                targetPos = CameraMovement.Instance.transform.position;
            }
            else if (netHasEyeTarget.Value && !suppressed)
            {
                targetPos = netEyeLookTarget.Value;
            }
            else
            {
                if (Time.time >= nextIdleEyeTime)
                {
                    nextIdleEyeTime = Time.time + UnityEngine.Random.Range(1.8f, 4.0f);
                    float yaw = UnityEngine.Random.Range(-55f, 55f);
                    float pitch = UnityEngine.Random.Range(-15f, 20f);
                    Vector3 dir = Quaternion.Euler(pitch, yaw, 0f) * transform.forward;
                    idleEyeTarget = eyeTransform.position + dir * 5f;
                }
                targetPos = idleEyeTarget;
            }

            Vector3 lookDir = targetPos - eyeTransform.position;
            if (lookDir.sqrMagnitude > 0.001f)
            {
                Quaternion desired = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                eyeTransform.rotation = Quaternion.Slerp(eyeTransform.rotation, desired, eyeTrackSpeed * dt);
            }
        }

        private void UpdateEyeLight(float dt, bool suppressed)
        {
            if (eyeLight == null) return;

            bool surging = netIsSurging.Value && !suppressed;
            float pulse = 0.88f + 0.12f * Mathf.Sin(Time.time * (surging ? 18f : 5f));
            float targetIntensity = suppressed
                ? 0.1f
                : surging
                    ? surgeLightIntensity * pulse
                    : Mathf.Lerp(idleLightIntensity, activeLightIntensity, visualExcitement) * pulse;

            Color targetColor = surging ? surgeEyeColor : Color.Lerp(idleEyeColor, surgeEyeColor, visualExcitement * 0.55f);
            eyeLight.intensity = Mathf.Lerp(eyeLight.intensity, targetIntensity, dt * 8f);
            eyeLight.color = Color.Lerp(eyeLight.color, targetColor, dt * 8f);
        }

        #endregion

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.7f, 0.2f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, ambushFreezeRadius);

            Vector3 origin = eyeTransform != null ? eyeTransform.position : transform.position + Vector3.up * 1.95f;
            Vector3 left = Quaternion.Euler(0f, -frontConeHalfAngle, 0f) * transform.forward * hypnosisRange;
            Vector3 right = Quaternion.Euler(0f, frontConeHalfAngle, 0f) * transform.forward * hypnosisRange;
            Gizmos.color = new Color(1f, 0.25f, 0.2f, 0.85f);
            Gizmos.DrawLine(origin, origin + left);
            Gizmos.DrawLine(origin, origin + right);
        }
    }
}
