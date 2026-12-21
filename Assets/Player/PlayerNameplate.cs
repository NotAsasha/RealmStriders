using Player.Movement;
using TMPro;
using UnityEngine;

namespace Player
{
    /// <summary>
    /// World-space billboard nameplate positioned above a player's head anchor.
    /// Runs after PlayerHeadSync so vertical tracking stays locked to the animated helmet
    /// without inheriting head pitch or roll.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public sealed class PlayerNameplate : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform headAnchor;
        [SerializeField] private Canvas nameplateCanvas;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private TMP_Text nameText;

        [Header("Placement & Distance Fade")]
        [SerializeField] private float verticalOffset = 0.28f;
        [SerializeField, Min(0.5f)] private float fadeStartDistance = 14f;
        [SerializeField, Min(1f)] private float maxVisibleDistance = 20f;

        private Transform cachedTransform;
        private Camera cachedViewerCamera;
        private CameraMovement cachedCameraMovement;
        private bool allowedVisible;

        private void Awake()
        {
            cachedTransform = transform;
            if (nameText != null)
            {
                // Treat Steam display names as literal text so tags cannot alter styling.
                nameText.richText = false;
            }

            SetCanvasEnabled(false);
        }

        public void SetText(string displayName)
        {
            if (nameText != null)
            {
                nameText.text = displayName ?? string.Empty;
            }
        }

        public void SetColor(Color color)
        {
            if (nameText != null)
            {
                nameText.color = color;
            }
        }

        public void SetAllowedVisible(bool visible)
        {
            allowedVisible = visible;
            if (!allowedVisible)
            {
                SetCanvasEnabled(false);
            }
        }

        private void LateUpdate()
        {
            if (!allowedVisible || nameplateCanvas == null)
            {
                SetCanvasEnabled(false);
                return;
            }

            Camera viewer = ResolveViewerCamera();
            if (viewer == null)
            {
                SetCanvasEnabled(false);
                return;
            }

            if (headAnchor != null)
            {
                cachedTransform.position = headAnchor.position + Vector3.up * verticalOffset;
            }

            float maxDist = Mathf.Max(maxVisibleDistance, 0.5f);
            float sqrDist = (cachedTransform.position - viewer.transform.position).sqrMagnitude;
            if (sqrDist >= maxDist * maxDist || sqrDist <= 0.0001f)
            {
                SetCanvasEnabled(false);
                return;
            }

            if (nameplateCanvas.worldCamera != viewer)
            {
                nameplateCanvas.worldCamera = viewer;
            }

            SetCanvasEnabled(true);

            if (canvasGroup != null)
            {
                float startDist = Mathf.Clamp(fadeStartDistance, 0f, maxDist);
                float alpha;
                if (sqrDist <= startDist * startDist || maxDist <= startDist)
                {
                    alpha = 1f;
                }
                else
                {
                    float dist = Mathf.Sqrt(sqrDist);
                    float t = (dist - startDist) / (maxDist - startDist);
                    alpha = 1f - Mathf.SmoothStep(0f, 1f, t);
                }

                canvasGroup.alpha = alpha;
            }

            cachedTransform.rotation = viewer.transform.rotation;
        }

        private Camera ResolveViewerCamera()
        {
            if (cachedViewerCamera != null && cachedViewerCamera.isActiveAndEnabled)
            {
                return cachedViewerCamera;
            }

            PlayerMovement localPlayer = PlayerMovement.Instance;
            if (localPlayer != null && localPlayer.playerCamera != null && localPlayer.playerCamera.isActiveAndEnabled)
            {
                cachedViewerCamera = localPlayer.playerCamera;
                return cachedViewerCamera;
            }

            CameraMovement camMove = CameraMovement.Instance;
            if (camMove != null)
            {
                if (camMove != cachedCameraMovement)
                {
                    cachedCameraMovement = camMove;
                    cachedViewerCamera = camMove.GetComponentInChildren<Camera>(true);
                }

                if (cachedViewerCamera != null && cachedViewerCamera.isActiveAndEnabled)
                {
                    return cachedViewerCamera;
                }
            }

            cachedViewerCamera = null;
            return null;
        }

        private void SetCanvasEnabled(bool enabledState)
        {
            if (nameplateCanvas != null && nameplateCanvas.enabled != enabledState)
            {
                nameplateCanvas.enabled = enabledState;
            }
        }
    }
}
