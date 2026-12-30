using Enemy;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Player.Equipment.Scanner
{
    [RequireComponent(typeof(EntityDetector))]
    public class Scanner : Item
    {
        [SerializeField] Image freezeIcon;
        [SerializeField] Image waterIcon;
        [SerializeField] Transform arrow;
        [SerializeField] private Renderer indicatorRenderer;

        [Header("Native Dial Markings")]
        [SerializeField] private Image scanPulseBar;
        [SerializeField] private TMP_Text dangerReadout;
        [SerializeField] private Image[] weakPips;

        [Header("Arrow rotation")]
        [SerializeField] private float minimumHealthRotationX = -75f;
        [SerializeField] private float maximumHealthRotationX = 75f;
        [SerializeField, UnityEngine.Min(0.01f)] private float rotationSmoothTime = 0.2f;

        [SerializeField] AudioClip toggleSound;
        [SerializeField] AudioClip scanSound;
        [SerializeField, Range(0f, 1f)] float pitchDiff = 0.2f;

        NetworkVariable<bool> isOn = new(false, 0, 0);

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static readonly Color IconOffColor = new(0.06f, 0.02f, 0.02f, 0.55f);
        private static readonly Color IconIdleColor = new(0.10f, 0.05f, 0.05f, 0.78f);
        private static readonly Color ScanIdleColor = new(1.0f, 0.80f, 0.26f, 0.85f);
        private static readonly Color ScanLockColor = new(0.24f, 0.98f, 0.56f, 1.0f);
        private static readonly Color WeakPipOffColor = new(0.14f, 0.04f, 0.06f, 0.45f);
        private static readonly Color WeakPipActiveColor = new(0.84f, 0.56f, 1.0f, 1.0f);
        private static readonly Color ReadoutOffColor = new(0.16f, 0.03f, 0.03f, 0.35f);
        private static readonly Color ReadoutSearchColor = new(0.18f, 0.04f, 0.04f, 0.65f);

        EntityDetector detector;
        private float basePitch = 1f;
        private float initialArrowRotationY;
        private float initialArrowRotationZ;
        private float targetArrowRotationX;
        private float currentArrowRotationX;
        private float arrowRotationVelocity;
        private MaterialPropertyBlock indicatorBlock;
        private bool hasBaseColor;
        private bool hasLegacyColor;

        private float scanPulse;
        private bool hasLockedTarget;
        private int lockedEffectiveStars;
        private int lockedWeakStacks;
        private bool lockedFreeze;
        private bool lockedWater;

        private void Start()
        {
            detector = GetComponent<EntityDetector>();
            if (audioSource != null) basePitch = audioSource.pitch;

            if (indicatorRenderer != null && indicatorRenderer.sharedMaterial != null)
            {
                Material sharedMat = indicatorRenderer.sharedMaterial;
                hasBaseColor = sharedMat.HasProperty(BaseColorId);
                hasLegacyColor = sharedMat.HasProperty(ColorId);
            }

            if (arrow != null)
            {
                Vector3 initialRotation = arrow.localEulerAngles;
                initialArrowRotationY = initialRotation.y;
                initialArrowRotationZ = initialRotation.z;
                currentArrowRotationX = Mathf.DeltaAngle(0f, initialRotation.x);
                targetArrowRotationX = currentArrowRotationX;
            }

            isOn.OnValueChanged += SwitchState;
            SetIndicatorColor(isOn.Value);
            RefreshDisplay(isOn.Value);
        }

        public override void OnNetworkDespawn()
        {
            isOn.OnValueChanged -= SwitchState;
            base.OnNetworkDespawn();
        }

        #region Item Specific Functionality

        override protected void ExecuteItemAction(GameObject player)
        {
            SwitchStateServerRpc();
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            isOn.Value = !isOn.Value;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SwitchStateServerRpc()
        {
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (isOn.Value)
            {
                isOn.Value = false;
            }
        }

        private void SwitchState(bool oldV, bool newV)
        {
            SetIndicatorColor(newV);

            if (!newV)
            {
                hasLockedTarget = false;
                lockedEffectiveStars = 0;
                lockedWeakStacks = 0;
                lockedFreeze = false;
                lockedWater = false;
                scanPulse = 0f;
                SetArrowRotation(0f);
            }
            else
            {
                scanPulse = 0.85f;
                currTime = cooldown * 0.65f;
            }

            RefreshDisplay(newV);

            if (audioSource != null)
            {
                audioSource.pitch = basePitch;
                if (toggleSound != null) audioSource.PlayOneShot(toggleSound);
                audioSource.clip = scanSound;
            }
        }

        private void SetIndicatorColor(bool isScannerOn)
        {
            if (indicatorRenderer == null) return;

            if (isScannerOn)
            {
                indicatorRenderer.SetPropertyBlock(null);
                return;
            }

            if (!hasBaseColor && !hasLegacyColor)
            {
                Material sharedMat = indicatorRenderer.sharedMaterial;
                if (sharedMat == null) return;
                hasBaseColor = sharedMat.HasProperty(BaseColorId);
                hasLegacyColor = sharedMat.HasProperty(ColorId);
                if (!hasBaseColor && !hasLegacyColor) return;
            }

            indicatorBlock ??= new MaterialPropertyBlock();
            indicatorRenderer.GetPropertyBlock(indicatorBlock);
            if (hasBaseColor) indicatorBlock.SetColor(BaseColorId, Color.black);
            if (hasLegacyColor) indicatorBlock.SetColor(ColorId, Color.black);
            indicatorRenderer.SetPropertyBlock(indicatorBlock);
        }

        float cooldown = 1f;
        float currTime = 0f;
        private void Update()
        {
            UpdateArrowRotation();

            if (scanPulse > 0f)
            {
                scanPulse = Mathf.Max(0f, scanPulse - Time.deltaTime * 2.1f);
            }

            bool powered = isOn.Value;
            UpdateScanBarVisual(powered);

            if (!powered) return;

            currTime += Time.deltaTime;
            if (currTime < cooldown) return;
            currTime = 0f;
            scanPulse = 1f;

            GameObject entityObj = detector != null ? detector.EntityInSight(true) : null;
            if (entityObj != null && entityObj.TryGetComponent<Entity>(out var entity))
            {
                if (IsServer && entity is Enemy.Enemy scannedEnemy && scannedEnemy.CanBeDiscoveredBySight)
                {
                    GameManager.Instance?.DiscoverEnemyServer(scannedEnemy.BestiaryId);
                }

                float activeHealth = entity.GetHealth();
                SetArrowRotation(activeHealth);

                hasLockedTarget = true;
                lockedEffectiveStars = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, activeHealth)), 0, 5);
                lockedWeakStacks = entity.GetWeakStacks();
                lockedFreeze = entity.IsEffectActive(EffectType.Freeze);
                lockedWater = entity.IsEffectActive(EffectType.Water);

                if (audioSource != null) audioSource.pitch = basePitch + pitchDiff;
                cooldown = 0.75f;
            }
            else
            {
                hasLockedTarget = false;
                lockedEffectiveStars = 0;
                lockedWeakStacks = 0;
                lockedFreeze = false;
                lockedWater = false;
                SetArrowRotation(0f);

                if (audioSource != null) audioSource.pitch = basePitch;
                cooldown = 1f;
            }

            RefreshDisplay(true);
            if (audioSource != null && audioSource.clip != null) audioSource.Play();
        }

        private void RefreshDisplay(bool powered)
        {
            if (freezeIcon != null)
            {
                freezeIcon.color = !powered ? IconOffColor : (lockedFreeze ? Color.white : IconIdleColor);
            }
            if (waterIcon != null)
            {
                waterIcon.color = !powered ? IconOffColor : (lockedWater ? Color.white : IconIdleColor);
            }

            if (dangerReadout != null)
            {
                if (!powered)
                {
                    dangerReadout.SetText("--");
                    dangerReadout.color = ReadoutOffColor;
                }
                else if (hasLockedTarget)
                {
                    dangerReadout.SetText("{0}", lockedEffectiveStars);
                    // High-contrast bright gold/cream/cyan directly on the red dial face.
                    dangerReadout.color = lockedEffectiveStars <= 1
                        ? new Color(0.58f, 0.98f, 1.0f, 1.0f)
                        : lockedEffectiveStars == 2
                            ? new Color(1.0f, 0.90f, 0.30f, 1.0f)
                            : new Color(1.0f, 0.98f, 0.94f, 1.0f);
                }
                else
                {
                    dangerReadout.SetText("--");
                    dangerReadout.color = ReadoutSearchColor;
                }
            }

            if (weakPips != null)
            {
                for (int i = 0; i < weakPips.Length; i++)
                {
                    if (weakPips[i] == null) continue;
                    bool lit = powered && hasLockedTarget && lockedWeakStacks > i;
                    weakPips[i].color = !powered
                        ? new Color(0.12f, 0.03f, 0.03f, 0.32f)
                        : (lit ? WeakPipActiveColor : WeakPipOffColor);
                }
            }

            UpdateScanBarVisual(powered);
        }

        private void UpdateScanBarVisual(bool powered)
        {
            if (scanPulseBar == null) return;

            RectTransform rt = scanPulseBar.rectTransform;
            if (!powered)
            {
                rt.anchorMin = new Vector2(0.5f, 0f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                scanPulseBar.color = Color.clear;
                return;
            }

            if (hasLockedTarget)
            {
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                Color c = Color.Lerp(ScanLockColor, Color.white, scanPulse * 0.55f);
                c.a = 0.85f + scanPulse * 0.15f;
                scanPulseBar.color = c;
            }
            else
            {
                float half = Mathf.Lerp(0.10f, 0.5f, scanPulse);
                rt.anchorMin = new Vector2(0.5f - half, 0f);
                rt.anchorMax = new Vector2(0.5f + half, 1f);
                Color c = ScanIdleColor;
                c.a = 0.30f + scanPulse * 0.65f;
                scanPulseBar.color = c;
            }
        }

        private void SetArrowRotation(float activeHealth)
        {
            if (arrow == null) return;

            float normalizedHealth = Mathf.InverseLerp(0f, 5f, Mathf.Clamp(activeHealth, 0f, 5f));
            targetArrowRotationX = Mathf.Lerp(
                minimumHealthRotationX,
                maximumHealthRotationX,
                normalizedHealth);
        }

        private void UpdateArrowRotation()
        {
            if (arrow == null) return;

            if (Mathf.Abs(currentArrowRotationX - targetArrowRotationX) < 0.001f &&
                Mathf.Abs(arrowRotationVelocity) < 0.001f)
            {
                return;
            }

            currentArrowRotationX = Mathf.SmoothDamp(
                currentArrowRotationX,
                targetArrowRotationX,
                ref arrowRotationVelocity,
                rotationSmoothTime);

            arrow.localRotation = Quaternion.Euler(
                currentArrowRotationX,
                initialArrowRotationY,
                initialArrowRotationZ);
        }

        #endregion
    }
}
