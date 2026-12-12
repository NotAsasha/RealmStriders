using Player.Movement;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Player.Equipment.Taser
{
    public class BaseMover : Item
    {
        [SerializeField] float maxDistance = 5f;

        [Header("Native Chassis Indicator")]
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private Image lockBarFill;

        private static readonly Color IdleTextColor = new(0.14f, 0.18f, 0.22f, 0.88f);
        private static readonly Color LockedTextColor = new(0.06f, 0.62f, 0.28f, 1.0f);
        private static readonly Color IdleBarColor = new(0.24f, 0.34f, 0.40f, 0.65f);
        private static readonly Color LockedBarColor = new(0.10f, 0.82f, 0.40f, 1.0f);

        private bool lastTargetLocked;
        private bool hasInitializedDisplay;
        private float packFlash;

        private void Start()
        {
            RefreshDisplay(false, forceText: true);
        }

        private void Update()
        {
            if (packFlash > 0f)
            {
                packFlash = Mathf.Max(0f, packFlash - Time.deltaTime * 4f);
            }

            bool hasTarget = false;
            if (IsSpawned && IsClient && NetworkManager != null && IsHeldByClient(NetworkManager.LocalClientId))
            {
                CameraMovement cam = CameraMovement.Instance;
                if (cam != null &&
                    Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, maxDistance) &&
                    hit.collider.TryGetComponent<IMovable>(out _))
                {
                    hasTarget = true;
                }
            }

            RefreshDisplay(hasTarget, forceText: !hasInitializedDisplay);
        }

        private void RefreshDisplay(bool locked, bool forceText)
        {
            hasInitializedDisplay = true;

            if (statusText != null)
            {
                if (forceText || locked != lastTargetLocked)
                {
                    statusText.SetText(locked ? "PACK" : "READY");
                }
                statusText.color = Color.Lerp(locked ? LockedTextColor : IdleTextColor, Color.white, packFlash * 0.5f);
            }

            if (lockBarFill != null)
            {
                RectTransform rt = lockBarFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(locked ? 1f : 0.26f, 1f);
                lockBarFill.color = Color.Lerp(locked ? LockedBarColor : IdleBarColor, Color.white, packFlash * 0.65f);
            }

            lastTargetLocked = locked;
        }

        #region Item Specific Functionality

        override protected void ExecuteItemAction(GameObject player)
        {
            if (CameraMovement.Instance == null) return;
            packFlash = 1f;
            Transform aim = CameraMovement.Instance.transform;
            RequestPackRpc(aim.position, aim.forward);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestPackRpc(Vector3 origin, Vector3 forward, RpcParams rpcParams = default)
        {
            if (!TryGetUsableHolderServer(rpcParams.Receive.SenderClientId, out var holder) ||
                !IsValidAim(holder, origin, forward, Physics.DefaultRaycastLayers)) return;
            if (Physics.Raycast(origin, forward, out RaycastHit hit, maxDistance) &&
                hit.collider.TryGetComponent<IMovable>(out var movable)) movable.Pack();
        }
        #endregion
    }
}
