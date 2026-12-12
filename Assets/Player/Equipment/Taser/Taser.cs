using Player.Movement;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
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

        [Header("Native Chassis LEDs")]
        [SerializeField] private Image[] chargeCells;
        [SerializeField] private Image cooldownFill;

        private static readonly Color CyanCellColor = new(0.14f, 0.94f, 1.0f, 1.0f);
        private static readonly Color OverchargeCellColor = new(1.0f, 0.82f, 0.18f, 1.0f);
        private static readonly Color LowCellColor = new(1.0f, 0.64f, 0.12f, 1.0f);
        private static readonly Color EmptyRedColor = new(0.92f, 0.16f, 0.14f, 1.0f);
        private static readonly Color CellOffColor = new(0.14f, 0.16f, 0.19f, 0.72f);
        private static readonly Color TextStampedColor = new(0.08f, 0.10f, 0.12f, 0.94f);

        public readonly NetworkVariable<int> chargePercent = new(
            100,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private float nextLocalFireTime;
        private float nextServerFireTime;
        private float lastShotVisualTime = -10f;
        private float shotFlash;
        private int displayedCharge = 100;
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

        private void Update()
        {
            if (shotFlash > 0f)
            {
                shotFlash = Mathf.Max(0f, shotFlash - Time.deltaTime * 4.5f);
            }
            UpdateDynamicDisplay();
        }

        private void ScreenUpdate(int oldValue, int newValue) => UpdateScreen(newValue);

        private void UpdateScreen(int value)
        {
            displayedCharge = value;
            bool canFire = value >= shotCost;
            bool isLow = canFire && value < shotCost * 2;
            bool isOvercharged = value > 100;

            Color accent = !canFire
                ? EmptyRedColor
                : isOvercharged
                    ? OverchargeCellColor
                    : isLow
                        ? LowCellColor
                        : CyanCellColor;

            if (danger != null)
            {
                danger.SetText("{0}%", value);
                danger.color = !canFire ? EmptyRedColor : TextStampedColor;
            }

            if (chargeCells != null && chargeCells.Length > 0)
            {
                float normalized = maxCharge > 0 ? Mathf.Clamp01((float)value / maxCharge) : 0f;
                int litCells = value <= 0 ? 0 : Mathf.Clamp(Mathf.CeilToInt(normalized * chargeCells.Length), 1, chargeCells.Length);
                for (int i = 0; i < chargeCells.Length; i++)
                {
                    if (chargeCells[i] == null) continue;
                    chargeCells[i].color = i < litCells ? accent : CellOffColor;
                }
            }

            UpdateDynamicDisplay();
        }

        private void UpdateDynamicDisplay()
        {
            int charge = IsSpawned ? CurrentCharge : displayedCharge;
            bool canFire = charge >= shotCost;
            float readyFrac = cooldown > 0.001f ? Mathf.Clamp01((Time.time - lastShotVisualTime) / cooldown) : 1f;
            float lowPulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);

            if (cooldownFill != null)
            {
                RectTransform rt = cooldownFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(canFire ? readyFrac : 0f, 1f);
                if (!canFire)
                {
                    cooldownFill.color = Color.clear;
                }
                else
                {
                    bool isLow = charge < shotCost * 2;
                    Color readyCol = readyFrac >= 0.99f
                        ? (charge > 100 ? OverchargeCellColor : isLow ? LowCellColor : CyanCellColor)
                        : LowCellColor;
                    cooldownFill.color = Color.Lerp(readyCol, Color.white, shotFlash * 0.7f);
                }
            }

            if (!canFire && danger != null)
            {
                danger.color = Color.Lerp(new Color(0.55f, 0.10f, 0.08f, 0.85f), EmptyRedColor, lowPulse);
            }
        }

        #endregion

        #region FX Playback

        private Vector3 GetMuzzleWorldPosition()
        {
            return transform.TransformPoint(new Vector3(0f, 0.02f, 0.31f));
        }

        private void PlayShootEffects(Vector3 targetWorldPos, bool hitEntity, bool isWetCombo)
        {
            lastShotVisualTime = Time.time;
            shotFlash = 1f;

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
