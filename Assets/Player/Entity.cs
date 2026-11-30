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

        protected Dictionary<EffectType, NetworkVariable<bool>> effects;

        // Tracks one active coroutine per weakness slot (tool source).
        private readonly Dictionary<int, Coroutine> weakStackCoroutines = new();
        private readonly Dictionary<int, int> weakSlotStacks = new();
        private Dictionary<EffectType, Coroutine> activeCoroutines = new();

        public bool IsBeingCaptured => isCapturingNet.Value;
        public bool CanBeCaptured => IsSpawned && !isDead.Value && !IsBeingCaptured &&
                                     !IsEffectActive(EffectType.Asleep) &&
                                     !IsEffectActive(EffectType.Invincible);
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
        }

        public override void OnNetworkDespawn()
        {

            StopShockSound(force: true);
            spawnedEntities.Remove(this);
            isDead.OnValueChanged -= OnDeathStateChange;
            effects[EffectType.Freeze].OnValueChanged -= HandleFreezeStateChange;
            effects[EffectType.Water].OnValueChanged -= HandleWaterStateChange;
            weakStacks.OnValueChanged -= HandleWeakStacksChanged;
        }

        #endregion

        public override void OnDestroy()
        {

            spawnedEntities.Remove(this);
            base.OnDestroy();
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
                weakStackCoroutines[slot] = StartCoroutine(WeakStackTimer(duration, slot));
                return;
            }

            // If this slot previously had stacks, cancel the timer and subtract them before applying the new amount.
            if (weakStackCoroutines.TryGetValue(slot, out Coroutine existingCor))
            {
                if (existingCor != null) StopCoroutine(existingCor);
                weakStackCoroutines.Remove(slot);
                if (weakSlotStacks.TryGetValue(slot, out int prevStacks))
                {
                    weakStacks.Value = Mathf.Max(0, weakStacks.Value - prevStacks);
                }
            }

            weakSlotStacks[slot] = stacks;
            weakStacks.Value += stacks;
            weakStackCoroutines[slot] = StartCoroutine(WeakStackTimer(duration, slot));
        }

        private IEnumerator WeakStackTimer(float duration, int slot)
        {
            yield return new WaitForSeconds(duration);

            if (weakSlotStacks.TryGetValue(slot, out int stacksToRemove))
            {
                weakStacks.Value = Mathf.Max(0, weakStacks.Value - stacksToRemove);
                weakSlotStacks.Remove(slot);
            }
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
            weakStacks.Value = 0;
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
                statusVisuals?.SetWeakStacks(newV);
            }
            OnWeakStacksChanged(oldV, newV);
        }

        virtual protected void OnFreezeStateChange(bool oldV, bool newV) { }
        virtual protected void OnWaterStateChange(bool oldV, bool newV) { }
        virtual protected void OnWeakStacksChanged(int oldV, int newV) { }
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
