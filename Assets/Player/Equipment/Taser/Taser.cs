using Player.Movement;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using Enemy;

namespace Player.Equipment.Taser
{
    public class Taser : Item, IChargeable
    {
        [Header("Taser Settings")]
        [SerializeField] private float maxDistance = 20f;
        [SerializeField] private float cooldown = 0.5f;
        [SerializeField] private float freezeTime = 2f;
        [SerializeField] private float comboWeakDuration = 6f;
        [SerializeField] private int shotCost = 20;
        [SerializeField] private int maxCharge = 100;

        [Header("References & Layers")]
        [SerializeField] private LayerMask entityLayer;
        [SerializeField] private LayerMask wallLayer = 1;
        [SerializeField] private TMP_Text danger;
        [SerializeField] private AudioSource sound;
        [SerializeField] private ParticleSystem particle;
        [SerializeField] private SoundProducer soundProducer;

        public readonly NetworkVariable<int> chargePercent = new(
            100,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private float nextLocalFireTime;
        private float nextServerFireTime;
        private TaserArcVisuals arcVisuals;

        public override void Awake()
        {
            base.Awake();
            arcVisuals = GetComponent<TaserArcVisuals>();
            if (arcVisuals == null)
            {
                arcVisuals = gameObject.AddComponent<TaserArcVisuals>();
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            nextLocalFireTime = 0f;
            nextServerFireTime = 0f;
            chargePercent.OnValueChanged += ScreenUpdate;
            UpdateScreen(chargePercent.Value);
        }

        public override void OnNetworkDespawn()
        {
            chargePercent.OnValueChanged -= ScreenUpdate;
            base.OnNetworkDespawn();
        }

        #region UI

        private void ScreenUpdate(int oldValue, int newValue) => UpdateScreen(newValue);

        private void UpdateScreen(int value)
        {
            if (danger != null) danger.text = $"{value}%";
        }

        #endregion

        #region FX Playback

        private Vector3 GetMuzzleWorldPosition()
        {
            return transform.TransformPoint(new Vector3(0f, 0.02f, 0.31f));
        }

        private void PlayShootEffects(Vector3 targetWorldPos, bool hitEntity, bool isWetCombo)
        {
            if (arcVisuals == null)
            {
                arcVisuals = GetComponent<TaserArcVisuals>() ?? gameObject.AddComponent<TaserArcVisuals>();
            }

            arcVisuals.PlayArc(GetMuzzleWorldPosition(), targetWorldPos, hitEntity, isWetCombo);

            if (sound != null)
            {
                if (sound.clip != null)
                {
                    sound.PlayOneShot(sound.clip);
                }
                else
                {
                    sound.Play();
                }
            }
        }

        #endregion

        #region Item Actions

        protected override void ExecuteItemAction(GameObject player)
        {
            if (!IsClient || !IsSpawned || Time.time < nextLocalFireTime || CurrentCharge < shotCost) return;

            var camera = CameraMovement.Instance;
            if (camera == null) return;

            nextLocalFireTime = Time.time + cooldown;

            Vector3 origin = camera.transform.position;
            Vector3 forward = camera.transform.forward;
            ComputeShotEndpoint(origin, forward, player != null ? player.transform : null, out Vector3 previewTarget, out bool previewHitEntity, out bool previewWetCombo, out _);
            PlayShootEffects(previewTarget, previewHitEntity, previewWetCombo);
            FireServerRpc(origin, forward);
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            Vector3 origin = GetMuzzleWorldPosition();
            Vector3 forward = transform.forward.normalized;
            return TryFireServer(origin, forward, ignoredRoot: null, excludedFxClientId: ulong.MaxValue, updateHeldPose: false);
        }

        [Rpc(SendTo.Server)]
        private void FireServerRpc(Vector3 origin, Vector3 forward, RpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (!TryGetUsableHolderServer(sender, out var holder) ||
                !IsValidAim(holder, origin, forward, wallLayer)) return;

            TryFireServer(origin, forward, holder.transform, sender, updateHeldPose: true);
        }

        private bool TryFireServer(Vector3 origin, Vector3 forward, Transform ignoredRoot, ulong excludedFxClientId, bool updateHeldPose)
        {
            if (Time.time < nextServerFireTime || CurrentCharge < shotCost) return false;

            nextServerFireTime = Time.time + cooldown;
            ((IChargeable)this).ModifyCharge(-shotCost);
            if (updateHeldPose) UpdateRemoteHeldPose();
            soundProducer?.EmitSoundServer();

            ComputeShotEndpoint(origin, forward, ignoredRoot, out Vector3 targetPoint, out bool hitEntity, out bool wasWetCombo, out Entity hitTarget);
            if (hitEntity && hitTarget != null && hitTarget.IsSpawned)
            {
                hitTarget.ApplyEffect(EffectType.Freeze, freezeTime);
                if (wasWetCombo)
                {
                    hitTarget.ApplyWeakStack(1, comboWeakDuration, slot: 3);
                }
            }

            BroadcastShootFxClientRpc(excludedFxClientId, targetPoint, hitEntity, wasWetCombo);
            return true;
        }

        private void ComputeShotEndpoint(Vector3 origin, Vector3 forward, Transform ignoredRoot,
            out Vector3 targetPoint, out bool hitEntity, out bool isWetCombo, out Entity resolvedEntity)
        {
            hitEntity = false;
            isWetCombo = false;
            resolvedEntity = null;

            if (Physics.Raycast(origin, forward, out RaycastHit entityHit, maxDistance, entityLayer) &&
                (ignoredRoot == null || !entityHit.transform.IsChildOf(ignoredRoot)) &&
                !Physics.Linecast(origin, entityHit.point, wallLayer, QueryTriggerInteraction.Ignore))
            {
                var entity = entityHit.collider.GetComponentInParent<Entity>();
                if (entity != null && entity.IsSpawned)
                {
                    resolvedEntity = entity;
                    hitEntity = true;
                    isWetCombo = entity.IsEffectActive(EffectType.Water);
                    targetPoint = entityHit.point;
                    return;
                }
            }

            if (Physics.Raycast(origin, forward, out RaycastHit wallHit, maxDistance, wallLayer, QueryTriggerInteraction.Ignore))
            {
                targetPoint = wallHit.point;
                return;
            }

            targetPoint = origin + forward * maxDistance;
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastShootFxClientRpc(ulong senderClientId, Vector3 targetPoint, bool hitEntity, bool isWetCombo)
        {
            if (NetworkManager.LocalClientId == senderClientId) return;

            PlayShootEffects(targetPoint, hitEntity, isWetCombo);
        }

        #endregion

        #region IChargeable Implementation

        public int CurrentCharge => chargePercent.Value;
        public int MaxCharge => maxCharge;

        void IChargeable.ModifyCharge(int amount)
        {
            if (!IsServer) return;
            chargePercent.Value = Mathf.Clamp(chargePercent.Value + amount, 0, maxCharge);
        }

        #endregion
    }
}
