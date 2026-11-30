using Enemy;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;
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

        [Header("Arrow rotation")]
        [SerializeField] private float minimumHealthRotationX = -75f;
        [SerializeField] private float maximumHealthRotationX = 75f;
        [SerializeField, UnityEngine.Min(0.01f)] private float rotationSmoothTime = 0.2f;


        [SerializeField] AudioClip toggleSound;
        [SerializeField] AudioClip scanSound;
        [SerializeField] [MinMax(0f, 1f)] float pitchDiff = 0.2f;

        NetworkVariable<bool> isOn = new(false, 0, 0);

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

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

        private void Start()
        {
            detector = GetComponent<EntityDetector>();
            basePitch = audioSource.pitch;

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
                SetArrowRotation(0f);
            }

            audioSource.pitch = basePitch;
            audioSource.PlayOneShot(toggleSound);
            audioSource.clip = scanSound;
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

            if (!isOn.Value) return;

            //peep once per second
            currTime += Time.deltaTime;
            if (currTime < cooldown) return;
            currTime = 0f;

            GameObject entityObj = detector.EntityInSight(true);
            if (entityObj)
            {
                Entity entity = entityObj.GetComponent<Entity>();

                float activeHealth = entity.GetHealth();
                SetArrowRotation(activeHealth);
                freezeIcon.color = entity.IsEffectActive(EffectType.Freeze) ? Color.white : Color.black;
                waterIcon.color = entity.IsEffectActive(EffectType.Water) ? Color.white : Color.black;

                audioSource.pitch = basePitch + pitchDiff;
                cooldown = 0.75f;
                Debug.Log($"---Scanner: Entity danger: {entity.GetHealth()}");
            }
            else
            {
                freezeIcon.color = Color.black;
                waterIcon.color = Color.black;
                SetArrowRotation(0f);

                audioSource.pitch = basePitch;
                cooldown = 1f;
            }
            audioSource.Play();

            // - Particle effects
            // - Sound effects --- DONE
            // - Physics interactions with enemies --- DONE
            // - Cooldown mechanics --- DONE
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