using Player.Movement;
using UnityEngine;
using UnityEngine.UI;

namespace Base
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Canvas))]
    public sealed class WorldCanvasOptimizer : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float raycastDistance = 9f;
        [SerializeField, Min(0.05f)] private float checkInterval = 0.15f;

        private Canvas targetCanvas;
        private GraphicRaycaster targetRaycaster;
        private bool authoredRaycasterEnabled;
        private float nextCheckTime;
        private Camera boundCamera;

        private void Awake()
        {
            targetCanvas = GetComponent<Canvas>();
            if (TryGetComponent(out targetRaycaster))
                authoredRaycasterEnabled = targetRaycaster.enabled;
        }

        private void OnEnable()
        {
            nextCheckTime = 0f;
            Refresh();
        }

        private void OnDisable()
        {
            if (targetRaycaster != null) targetRaycaster.enabled = authoredRaycasterEnabled;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheckTime) return;
            nextCheckTime = Time.unscaledTime + checkInterval;
            Refresh();
        }

        private void Refresh()
        {
            if (targetCanvas == null || targetCanvas.renderMode != RenderMode.WorldSpace) return;

            PlayerMovement player = PlayerMovement.Instance;
            Camera viewer = player != null ? player.playerCamera : null;

            if (viewer != boundCamera)
            {
                boundCamera = viewer;
                targetCanvas.worldCamera = viewer;
            }

            if (viewer == null || !viewer.isActiveAndEnabled)
            {
                if (targetRaycaster != null && targetRaycaster.enabled)
                    targetRaycaster.enabled = false;
                return;
            }

            if (targetRaycaster != null && authoredRaycasterEnabled)
            {
                float sqrDist = (transform.position - viewer.transform.position).sqrMagnitude;
                bool shouldRaycast = sqrDist <= raycastDistance * raycastDistance;
                if (targetRaycaster.enabled != shouldRaycast)
                    targetRaycaster.enabled = shouldRaycast;
            }
        }
    }
}
