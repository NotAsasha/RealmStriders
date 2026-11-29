using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace Player.Equipment.Dosimeter
{
    public class Dosimeter : Item
    {
        [SerializeField] private TMP_Text danger;
        [SerializeField] private Transform spinObj;
        [SerializeField, Min(0f)] private float spinSpeed = 360f;
        [SerializeField, Min(0f)] private float spinAcceleration = 720f;
        [SerializeField, Min(0f)] private float spinDeceleration = 900f;

        private int displayedSeconds = -1;
        private float currentSpinSpeed;

        NetworkVariable<bool> isOn = new(false, 0, 0);

        #region Item Specific Functionality

        protected override void ExecuteItemAction(GameObject player)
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
        private void SwitchStateServerRpc(RpcParams rpcParams = default)
        {
            if (!IsHeldByClient(rpcParams.Receive.SenderClientId)) return;
            isOn.Value = !isOn.Value;
        }

        public override void TurnOffServer()
        {
            if (isOn.Value)
            {
                isOn.Value = false;
            }
        }
        #endregion

        private void Update()
        {
            UpdateSpinAnimation();

            if (isOn.Value && GameManager.Instance != null)
            {
                int remaining = GameManager.Instance.MissionSecondsRemaining;
                if (remaining == displayedSeconds) return;
                displayedSeconds = remaining;
                danger.SetText("{0}", remaining);
            }
        }

        private void UpdateSpinAnimation()
        {
            if (spinObj == null) return;

            float targetSpeed = isOn.Value ? spinSpeed : 0f;
            float speedChange = (isOn.Value ? spinAcceleration : spinDeceleration) * Time.deltaTime;
            currentSpinSpeed = Mathf.MoveTowards(currentSpinSpeed, targetSpeed, speedChange);

            if (currentSpinSpeed > 0f)
            {
                spinObj.Rotate(Vector3.right, currentSpinSpeed * Time.deltaTime, Space.Self);
            }
        }
    }
}
