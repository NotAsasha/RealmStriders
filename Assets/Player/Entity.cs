using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Player
{
    public abstract class Entity : NetworkBehaviour
    {
        public float dangerLevel = 1f;
        [SerializeField] private NetworkObject glassCage;
        [Header("Capture sequence")]
        [SerializeField, Min(0.1f)] private float captureSequenceDuration = 0.85f;
        [SerializeField, Min(0f)] private float captureLift = 1.1f;
        [SerializeField] private CaptureTransformationController captureTransformation;
        public CaptureTransformationController CaptureTransformation => captureTransformation;
        [SerializeField, Min(0f)] private float captureDecayGracePeriod = 1f;
        [SerializeField, Range(0f, 1f)] private float captureDecayPerSecond = 0.2f;
        [SerializeField, Range(0f, 0.5f)] private float assistSurgeAmount = 0.18f;
        [SerializeField, Min(0.25f)] private float assistSurgeCooldown = 2.5f;
        [SerializeField, Min(0f)] private float cooperativeSynergyBonusPerExtraCapturer = 0.35f;

        [Header("Status Visuals")]
        [SerializeField] private EntityStatusVisuals statusVisuals;
        public EntityStatusVisuals StatusVisuals => statusVisuals;

        [Header("Audio")]
        [Tooltip("AudioSource played when the entity is shocked / hit with electricity.")]
        [SerializeField] private AudioSource shockAudioSource;
        [Tooltip("Optional audio clip played on shockAudioSource when shocked. If null, shockAudioSource.clip is used.")]
        [SerializeField] private AudioClip shockAudioClip;

        public AudioSource ShockAudioSource
        {
            get => shockAudioSource;
            set => shockAudioSource = value;
        }

        public AudioClip ShockAudioClip
        {
            get => shockAudioClip;
            set => shockAudioClip = value;
        }

        public NetworkVariable<bool> isDead = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<float> entityHealth = new(1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> isFrozenNet = new(false);
        private readonly NetworkVariable<bool> isWaterNet = new(false);
        private readonly NetworkVariable<bool> isFireNet = new(false);
        private readonly NetworkVariable<bool> isInvincibleNet = new(false);
        private readonly NetworkVariable<bool> isAsleepNet = new(false);
        private readonly NetworkVariable<bool> isCapturingNet = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // Each stack represents one level of weakness applied by a different tool.
        // Stacks are independent: each has its own duration coroutine.
        public readonly NetworkVariable<int> weakStacks = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> captureProgressNet = new(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> activeCapturersNet = new(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> weaknessExpiringNet = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        protected Dictionary<EffectType, NetworkVariable<bool>> effects;

        private struct CapturerEntry
        {
            public float ProgressRatePerSecond;
            public Vector3 SourcePosition;
            public float LastHeartbeatTime;
        }

        // Tracks one active coroutine per weakness slot (tool source).
        private readonly Dictionary<int, Coroutine> weakStackCoroutines = new();
        private readonly Dictionary<int, int> weakSlotStacks = new();
        private readonly Dictionary<int, float> weakSlotExpireTimes = new();
        private readonly Dictionary<ulong, CapturerEntry> activeCapturers = new();
        private readonly List<ulong> staleCapturerBuffer = new();
        private Dictionary<EffectType, Coroutine> activeCoroutines = new();

        private const float CapturerHeartbeatTimeout = 0.85f;
        private const float WeaknessExpiringThreshold = 2.0f;
        private float serverCaptureProgress;
        private float captureDecayTimer;
        private float nextAssistSurgeTime;

        public bool IsBeingCaptured => isCapturingNet.Value;
        public bool CanBeCaptured => IsSpawned && !isDead.Value && !IsBeingCaptured &&
                                     !IsEffectActive(EffectType.Asleep) &&
                                     !IsEffectActive(EffectType.Invincible);
        public int BaseDangerStars => Mathf.Max(1, Mathf.RoundToInt(dangerLevel));
        public int EffectiveDangerStars => Mathf.Max(0, Mathf.RoundToInt(dangerLevel) - weakStacks.Value);
        public float CaptureProgress => captureProgressNet.Value;
        public int ActiveCapturerCount => activeCapturersNet.Value;
        public bool IsBeingTethered => activeCapturersNet.Value > 0;
        public bool IsWeaknessExpiringSoon => weaknessExpiringNet.Value;
        public event System.Action<Entity, NetworkObject> CapturedServer;

        private static readonly List<Entity> spawnedEntities = new();
        public static IReadOnlyList<Entity> SpawnedEntities => spawnedEntities;
        public bool IsEnemyEntity { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSpawnedEntities() => spawnedEntities.Clear();

        #region Initialization

        protected virtual void Awake()
        {
            IsEnemyEntity = this is Enemy.Enemy;

            if (captureTransformation == null)
            {
                captureTransformation = GetComponent<CaptureTransformationController>();


            if (captureTransformation == null)
                {
                    captureTransformation = gameObject.AddComponent<CaptureTransformationController>();
                }
            }

            if (statusVisuals == null)
            {
                statusVisuals = GetComponent<EntityStatusVisuals>();
                if (statusVisuals == null)
                {
                    statusVisuals = gameObject.AddComponent<EntityStatusVisuals>();
                }
            }

            effects = new Dictionary<EffectType, NetworkVariable<bool>>()
            {
                { EffectType.Freeze,     isFrozenNet },
                { EffectType.Water,      isWaterNet },
                { EffectType.Fire,       isFireNet },
                { EffectType.Invincible, isInvincibleNet },
                { EffectType.Asleep,     isAsleepNet }
            };
        }

        public override void OnNetworkSpawn()
        {
            if (!spawnedEntities.Contains(this)) spawnedEntities.Add(this);

            isDead.OnValueChanged += OnDeathStateChange;
            effects[EffectType.Freeze].OnValueChanged += HandleFreezeStateChange;
            effects[EffectType.Water].OnValueChanged += HandleWaterStateChange;
            weakStacks.OnValueChanged += HandleWeakStacksChanged;
            captureProgressNet.OnValueChanged += HandleCaptureProgressChanged;
            activeCapturersNet.OnValueChanged += HandleActiveCapturersChanged;
            weaknessExpiringNet.OnValueChanged += HandleWeaknessExpiringChanged;

            statusVisuals?.SetDangerProfile(BaseDangerStars, EffectiveDangerStars);

            // Apply active effects on spawn so late-joining clients and new spawns show visuals immediately
            if (effects[EffectType.Freeze].Value)
            {
                HandleFreezeStateChange(false, true);
            }
            if (effects[EffectType.Water].Value)
            {
                HandleWaterStateChange(false, true);
            }
            if (weakStacks.Value > 0)
            {
                HandleWeakStacksChanged(0, weakStacks.Value);
            }
            if (captureProgressNet.Value > 0f || activeCapturersNet.Value > 0)
            {
                statusVisuals?.SetCaptureState(captureProgressNet.Value, activeCapturersNet.Value > 0);
            }
            statusVisuals?.SetWeaknessExpiring(weaknessExpiringNet.Value);
        }

        public override void OnNetworkDespawn()
        {

            StopShockSound(force: true);
            spawnedEntities.Remove(this);
            isDead.OnValueChanged -= OnDeathStateChange;
            effects[EffectType.Freeze].OnValueChanged -= HandleFreezeStateChange;
            effects[EffectType.Water].OnValueChanged -= HandleWaterStateChange;
            weakStacks.OnValueChanged -= HandleWeakStacksChanged;
            captureProgressNet.OnValueChanged -= HandleCaptureProgressChanged;
            activeCapturersNet.OnValueChanged -= HandleActiveCapturersChanged;
            weaknessExpiringNet.OnValueChanged -= HandleWeaknessExpiringChanged;
            activeCapturers.Clear();
            weakSlotExpireTimes.Clear();
        }

        #endregion

        public override void OnDestroy()
        {

            spawnedEntities.Remove(this);
            base.OnDestroy();
        }

        protected virtual void LateUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            UpdateCaptureStateServer();
            UpdateWeaknessExpiringServer();
        }

        public Vector3 GetVisualCenterWorld()
        {
            return statusVisuals != null
                ? statusVisuals.GetVisualCenterWorld()
                : transform.position + Vector3.up * 1.1f;
        }

        public float GetVisualRadius()
        {
            return statusVisuals != null ? statusVisuals.GetVisualRadius() : 0.9f;
        }

        public void RegisterOrUpdateCapturerServer(ulong capturerNetId, float progressRatePerSecond, Vector3 sourcePosition)
        {
            if (!IsServer || !CanBeCaptured) return;

            activeCapturers[capturerNetId] = new CapturerEntry
            {
                ProgressRatePerSecond = Mathf.Max(0f, progressRatePerSecond),
                SourcePosition = sourcePosition,
                LastHeartbeatTime = Time.time
            };

            if (activeCapturersNet.Value != activeCapturers.Count)
            {
                activeCapturersNet.Value = activeCapturers.Count;
            }
        }

        public void UnregisterCapturerServer(ulong capturerNetId)
        {
            if (!IsServer) return;

            if (activeCapturers.Remove(capturerNetId) && IsSpawned && activeCapturersNet.Value != activeCapturers.Count)
            {
                activeCapturersNet.Value = activeCapturers.Count;
            }
        }

        private void ResetCaptureProgressServer()
        {
            activeCapturers.Clear();
            serverCaptureProgress = 0f;
            captureDecayTimer = 0f;

            if (IsServer && IsSpawned)
            {
                if (activeCapturersNet.Value != 0) activeCapturersNet.Value = 0;
                if (captureProgressNet.Value != 0f) captureProgressNet.Value = 0f;
            }
        }

        private void UpdateCaptureStateServer()
        {
            if (!CanBeCaptured)
            {
                if (activeCapturers.Count > 0 || serverCaptureProgress > 0f)
                {
                    ResetCaptureProgressServer();
                }
                return;
            }

            // Prune timed-out capturers in case a tool despawned or disconnected unexpectedly.
            if (activeCapturers.Count > 0)
            {
                staleCapturerBuffer.Clear();
                float now = Time.time;
                foreach (var kvp in activeCapturers)
                {
                    if (now - kvp.Value.LastHeartbeatTime > CapturerHeartbeatTimeout)
                    {
                        staleCapturerBuffer.Add(kvp.Key);
                    }
                }
                for (int i = 0; i < staleCapturerBuffer.Count; i++)
                {
                    activeCapturers.Remove(staleCapturerBuffer[i]);
                }

                if (activeCapturersNet.Value != activeCapturers.Count)
                {
                    activeCapturersNet.Value = activeCapturers.Count;
                }
            }

            if (activeCapturers.Count > 0)
            {
                captureDecayTimer = 0f;
                float combinedRate = 0f;
                Vector3 averageSource = Vector3.zero;
                foreach (var entry in activeCapturers.Values)
                {
                    combinedRate += entry.ProgressRatePerSecond;
                    averageSource += entry.SourcePosition;
                }
                averageSource /= activeCapturers.Count;

                float synergyMultiplier = 1f + cooperativeSynergyBonusPerExtraCapturer * Mathf.Max(0, activeCapturers.Count - 1);
                float previousProgress = serverCaptureProgress;
                serverCaptureProgress = Mathf.Clamp01(serverCaptureProgress + combinedRate * synergyMultiplier * Time.deltaTime);

                OnCaptureProgressUpdatedServer(previousProgress, serverCaptureProgress, averageSource);
                SyncCaptureProgressServer();

                if (serverCaptureProgress >= 1f)
                {
                    TryCaptureServer();
                }
            }
            else if (serverCaptureProgress > 0f)
            {
                captureDecayTimer += Time.deltaTime;
                if (captureDecayTimer >= captureDecayGracePeriod)
                {
                    float previousProgress = serverCaptureProgress;
                    serverCaptureProgress = Mathf.Max(0f, serverCaptureProgress - captureDecayPerSecond * Time.deltaTime);
                    OnCaptureProgressUpdatedServer(previousProgress, serverCaptureProgress, transform.position);
                    SyncCaptureProgressServer();
                }
            }
        }

        private void SyncCaptureProgressServer()
        {
            if ((serverCaptureProgress <= 0f && captureProgressNet.Value != 0f) ||
                (serverCaptureProgress >= 1f && captureProgressNet.Value < 1f) ||
                Mathf.Abs(captureProgressNet.Value - serverCaptureProgress) >= 0.005f)
            {
                captureProgressNet.Value = serverCaptureProgress;
            }
        }

        private void TryTriggerAssistSurgeServer(float surgeMultiplier = 1f)
        {
            if (!IsServer || !CanBeCaptured || activeCapturers.Count == 0 || assistSurgeAmount <= 0f) return;
            if (Time.time < nextAssistSurgeTime) return;

            nextAssistSurgeTime = Time.time + assistSurgeCooldown;
            float previousProgress = serverCaptureProgress;
            serverCaptureProgress = Mathf.Clamp01(serverCaptureProgress + assistSurgeAmount * surgeMultiplier);
            SyncCaptureProgressServer();
            PlayCaptureSurgeClientRpc();

            if (serverCaptureProgress >= 1f)
            {
                TryCaptureServer();
            }
            else
            {
                OnCaptureProgressUpdatedServer(previousProgress, serverCaptureProgress, transform.position);
            }
        }

        private void UpdateWeaknessExpiringServer()
        {
            bool expiringSoon = false;
            if (weakSlotExpireTimes.Count > 0)
            {
                float now = Time.time;
                foreach (var expireTime in weakSlotExpireTimes.Values)
                {
                    if (expireTime - now <= WeaknessExpiringThreshold)
                    {
                        expiringSoon = true;
                        break;
                    }
                }
            }

            if (weaknessExpiringNet.Value != expiringSoon)
            {
                weaknessExpiringNet.Value = expiringSoon;
            }
        }

        protected void BroadcastCaptureStruggleVisualsServer()
        {
            if (!IsServer || !IsSpawned) return;
            PlayCaptureStruggleClientRpc();
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayCaptureSurgeClientRpc()
        {
            statusVisuals?.TriggerSurgeFlash();
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayCaptureStruggleClientRpc()
        {
            statusVisuals?.TriggerStruggleFlash();
        }

        public bool IsDead() => isDead.Value;

        /// <summary>Returns the entity's effective danger level, reduced by active weakness stacks.</summary>
        public float GetHealth() => entityHealth.Value - weakStacks.Value;

        public void AddHealth(float health)
        {
            if (!IsServer) return;
            if (IsBeingCaptured) return;
            if (health < 0 && IsEffectActive(EffectType.Invincible)) return;

            entityHealth.Value += health;
            if (entityHealth.Value <= 0 && !isDead.Value)
            {
                isDead.Value = true;
                Debug.Log($"---Enemy {name} was killed!");
            }
        }

        /// <summary>
        /// Starts the server-authoritative capture sequence. The visual work is performed by
        /// clients after <see cref="PlayCaptureSequenceRpc"/>; this coroutine only schedules
        /// the final network state change and, for enemies, the network spawn/despawn.
        /// </summary>
        public bool TryCaptureServer()
        {
            if (!IsServer || !CanBeCaptured)
            {
                return false;
            }

            if (this is not Human && glassCage == null)
            {
                return false;
            }

            isCapturingNet.Value = true;
            activeCapturers.Clear();
            activeCapturersNet.Value = 0;
            captureProgressNet.Value = 1f;
            serverCaptureProgress = 1f;
            BeginCaptureLockServer();

            Vector3 collapsePoint = transform.position + Vector3.up * captureLift;
            double serverStartTime = NetworkManager.ServerTime.Time;
            PlayCaptureSequenceRpc(collapsePoint, serverStartTime);
            StartCoroutine(FinalizeCaptureAfterDelay(collapsePoint));
            return true;
        }

        private IEnumerator FinalizeCaptureAfterDelay(Vector3 collapsePoint)
        {
            yield return new WaitForSecondsRealtime(captureSequenceDuration);

            if (!IsServer || !IsSpawned || !IsBeingCaptured) yield break;

            if (this is Human)
            {
                isDead.Value = true;
                isCapturingNet.Value = false;
                yield break;
            }

            var glass = Instantiate(glassCage, collapsePoint, Quaternion.identity);
            glass.Spawn();
            CapturedServer?.Invoke(this, glass);

            // Keep existing death-dependent systems consistent until this entity is removed.
            isDead.Value = true;
            OnCaptureFinalizedServer();
            NetworkObject.Despawn(true);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayCaptureSequenceRpc(Vector3 collapsePoint, double serverStartTime)
        {

            StopShockSound(force: true);
            statusVisuals?.OnCapture();
            captureTransformation?.Play(collapsePoint, serverStartTime, captureSequenceDuration);
        }


        #region Effects

        public void ApplyEffect(EffectType type, float seconds)
        {
            if (!IsServer || isDead.Value || IsBeingCaptured) return;

            if (IsEffectActive(EffectType.Invincible) && type != EffectType.Invincible) return;

            if (type == EffectType.Freeze)
            {
                if (IsSpawned)
                {
                    PlayShockSoundRpc();
                }
                else
                {
                    PlayShockSound();
                }

                // Landing Freeze/Taser while an entity is tethered interrupts resistance and surges capture.
                TryTriggerAssistSurgeServer(1f);
            }

            if (activeCoroutines.TryGetValue(type, out Coroutine existingCor))
            {
                if (existingCor != null) StopCoroutine(existingCor);
                activeCoroutines.Remove(type);
            }

            activeCoroutines[type] = StartCoroutine(EffectTimer(type, seconds));
        }

        private IEnumerator EffectTimer(EffectType type, float duration)
        {
            var status = effects[type];
            status.Value = true;

            yield return new WaitForSeconds(duration);

            status.Value = false;
            activeCoroutines.Remove(type);
        }

        public bool IsEffectActive(EffectType type) => effects[type].Value;

        // ----- Weakness stacking -----

        /// <summary>
        /// Adds <paramref name="stacks"/> weakness levels for <paramref name="duration"/> seconds.
        /// Each slot is identified by a key so the same source refreshes rather than double-stacks.
        /// </summary>
        public void ApplyWeakStack(int stacks, float duration, int slot)
        {
            if (!IsServer || isDead.Value || IsBeingCaptured) return;
            if (IsEffectActive(EffectType.Invincible)) return;

            // If this slot is already active with the exact same stack count, simply refresh the duration timer.
            if (weakSlotStacks.TryGetValue(slot, out int currentStacks) && currentStacks == stacks)
            {
                if (weakStackCoroutines.TryGetValue(slot, out Coroutine existing))
                {
                    if (existing != null) StopCoroutine(existing);
                }
                weakSlotExpireTimes[slot] = Time.time + duration;
                weakStackCoroutines[slot] = StartCoroutine(WeakStackTimer(duration, slot));
                return;
            }

            // If this slot previously had stacks, cancel the timer and subtract them before applying the new amount.
            if (weakStackCoroutines.TryGetValue(slot, out Coroutine existingCor))
            {
                if (existingCor != null) StopCoroutine(existingCor);
                weakStackCoroutines.Remove(slot);
                weakSlotExpireTimes.Remove(slot);
                if (weakSlotStacks.TryGetValue(slot, out int prevStacks))
                {
                    weakStacks.Value = Mathf.Max(0, weakStacks.Value - prevStacks);
                }
            }

            weakSlotStacks[slot] = stacks;
            weakSlotExpireTimes[slot] = Time.time + duration;
            weakStacks.Value += stacks;
            weakStackCoroutines[slot] = StartCoroutine(WeakStackTimer(duration, slot));

            // Applying a fresh weakness stack during an active tether grants a cooperative capture surge.
            TryTriggerAssistSurgeServer(1.15f);
        }

        private IEnumerator WeakStackTimer(float duration, int slot)
        {
            yield return new WaitForSeconds(duration);

            if (weakSlotStacks.TryGetValue(slot, out int stacksToRemove))
            {
                weakStacks.Value = Mathf.Max(0, weakStacks.Value - stacksToRemove);
                weakSlotStacks.Remove(slot);
            }
            weakSlotExpireTimes.Remove(slot);
            weakStackCoroutines.Remove(slot);
        }

        /// <summary>Returns how many weakness levels are currently active on this entity.</summary>
        public int GetWeakStacks() => weakStacks.Value;

        #endregion

        public void ClearAllEffectsServer()
        {
            if (!IsServer) return;

            foreach (var kvp in activeCoroutines)
            {
                if (kvp.Value != null) StopCoroutine(kvp.Value);
            }
            activeCoroutines.Clear();

            foreach (var effect in effects.Values)
            {
                effect.Value = false;
            }

            foreach (var kvp in weakStackCoroutines)
            {
                if (kvp.Value != null) StopCoroutine(kvp.Value);
            }
            weakStackCoroutines.Clear();
            weakSlotStacks.Clear();
            weakSlotExpireTimes.Clear();
            weakStacks.Value = 0;
            weaknessExpiringNet.Value = false;
            ResetCaptureProgressServer();
        }

        protected void OnDeathStateChange(bool oldValue, bool isDead)
        {
            if (this.isDead.Value)
            {
                if (IsServer)
                {
                    ClearAllEffectsServer();
                }
                statusVisuals?.SetDead(true);

            StopShockSound(force: true);
                KillEntity();
            }
            else
            {
                ReviveEntity();
                statusVisuals?.SetDead(false);
                statusVisuals?.OnRevive(effects[EffectType.Freeze].Value, effects[EffectType.Water].Value, weakStacks.Value);
            }
        }

        private void HandleFreezeStateChange(bool oldV, bool isFreezed)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetFreeze(isFreezed);
            }

            if (isFreezed)
            {
                if (shockAudioSource != null && shockAudioSource.loop)
                {
                    PlayShockSound();
                }
            }
            else
            {
                StopShockSound(force: false);
            }

            OnFreezeStateChange(oldV, isFreezed);
        }

        private void HandleWaterStateChange(bool oldV, bool isWater)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetWater(isWater);
            }
            OnWaterStateChange(oldV, isWater);
        }

        private void HandleWeakStacksChanged(int oldV, int newV)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetDangerProfile(BaseDangerStars, EffectiveDangerStars);
                statusVisuals?.SetWeakStacks(newV);
            }
            OnWeakStacksChanged(oldV, newV);
        }

        private void HandleCaptureProgressChanged(float oldV, float newV)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetCaptureState(newV, activeCapturersNet.Value > 0);
            }
        }

        private void HandleActiveCapturersChanged(int oldV, int newV)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetDangerProfile(BaseDangerStars, EffectiveDangerStars);
                statusVisuals?.SetCaptureState(captureProgressNet.Value, newV > 0);
            }
        }

        private void HandleWeaknessExpiringChanged(bool oldV, bool newV)
        {
            if (!this.isDead.Value)
            {
                statusVisuals?.SetWeaknessExpiring(newV);
            }
        }

        virtual protected void OnFreezeStateChange(bool oldV, bool newV) { }
        virtual protected void OnWaterStateChange(bool oldV, bool newV) { }
        virtual protected void OnWeakStacksChanged(int oldV, int newV) { }
        protected virtual void OnCaptureProgressUpdatedServer(float previousProgress, float currentProgress, Vector3 capturerCenter) { }
        protected virtual void BeginCaptureLockServer() { }
        protected virtual void OnCaptureFinalizedServer() { }

        virtual protected void KillEntity() { }
        virtual protected void ReviveEntity() { }

        #region Electric Shock Audio

        /// <summary>
        /// Applies an electric shock effect (freezes/stuns the entity and plays the shock sound).
        /// </summary>
        public void ApplyShock(float seconds)
        {
            ApplyEffect(EffectType.Freeze, seconds);
        }

        /// <summary>
        /// Plays the electric shock sound on this entity across all clients.
        /// </summary>
        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayShockSoundRpc()
        {
            PlayShockSound();
        }

        /// <summary>
        /// Plays the electric shock sound locally on this entity.
        /// </summary>
        public void PlayShockSound()
        {
            if (isDead.Value || IsBeingCaptured) return;
            if (shockAudioSource == null) return;

            AudioClip clipToPlay = shockAudioClip != null ? shockAudioClip : shockAudioSource.clip;

            if (shockAudioSource.loop)
            {
                if (clipToPlay != null && shockAudioSource.clip != clipToPlay)
                {
                    shockAudioSource.clip = clipToPlay;
                }
                if (!shockAudioSource.isPlaying)
                {
                    shockAudioSource.Play();
                }
            }
            else
            {
                if (clipToPlay != null)
                {
                    shockAudioSource.PlayOneShot(clipToPlay);
                }
                else
                {
                    shockAudioSource.Play();
                }
            }
        }

        /// <summary>
        /// Stops the electric shock sound if it is currently playing.
        /// </summary>
        /// <param name="force">If true, stops even non-looping sounds immediately.</param>
        public void StopShockSound(bool force = false)
        {
            if (shockAudioSource == null) return;

            if (force || shockAudioSource.loop)
            {
                shockAudioSource.Stop();
            }
        }

        #endregion
    }

    public enum EffectType
    {
        Freeze,
        Water,
        Fire,
        Invincible,
        Asleep
    }
}
