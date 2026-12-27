using System;
using UnityEngine;

namespace Base.Radar
{
    /// <summary>
    /// Declares the orthographic framing and orbital-strike bounds for a mission scene's Radar view.
    /// Place once in a mission scene so Radar frames the full playable area and maps crosshair
    /// coordinates 1:1 to world positions.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RadarMapBounds : MonoBehaviour
    {
        [Header("Radar Framing")]
        [Tooltip("World XZ center of the radar orthographic camera and strike grid.")]
        [SerializeField] private Vector2 centerXZ = Vector2.zero;

        [Tooltip("Orthographic half-size in meters (covers [center - halfExtent, center + halfExtent] on X and Z).")]
        [SerializeField, Min(16f)] private float halfExtent = 128f;

        [Tooltip("World Y altitude of the top-down radar camera. Must clear tall scene geometry.")]
        [SerializeField, Min(15f)] private float cameraHeight = 100f;

        [Tooltip("Far clip plane of the radar camera. Keep (cameraHeight - farClipPlane) > -25 to avoid seeing the underground Lobby.")]
        [SerializeField, Min(20f)] private float farClipPlane = 120f;

        public static RadarMapBounds Active { get; private set; }
        public static event Action<RadarMapBounds> ActiveBoundsChanged;

        public Vector2 CenterXZ => centerXZ;
        public float HalfExtent => Mathf.Max(16f, halfExtent);
        public float CameraHeight => Mathf.Max(15f, cameraHeight);
        public float FarClipPlane => Mathf.Max(20f, farClipPlane);

        public void Configure(Vector2 center, float extent, float height, float farClip)
        {
            centerXZ = center;
            halfExtent = Mathf.Max(16f, extent);
            cameraHeight = Mathf.Max(15f, height);
            farClipPlane = Mathf.Max(20f, farClip);
            if (Active == this)
            {
                ActiveBoundsChanged?.Invoke(this);
            }
        }

        private void OnEnable()
        {
            Active = this;
            ActiveBoundsChanged?.Invoke(this);
        }

        private void OnDisable()
        {
            if (Active == this)
            {
                Active = null;
                ActiveBoundsChanged?.Invoke(null);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.8f);
            float size = HalfExtent * 2f;
            float bottomY = CameraHeight - FarClipPlane;
            Vector3 boxCenter = new(centerXZ.x, (CameraHeight + bottomY) * 0.5f, centerXZ.y);
            Gizmos.DrawWireCube(boxCenter, new Vector3(size, FarClipPlane, size));
        }
    }
}
