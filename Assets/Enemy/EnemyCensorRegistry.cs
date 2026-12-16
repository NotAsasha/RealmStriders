using System.Collections.Generic;
using UnityEngine;

namespace Enemy
{
    /// <summary>
    /// Tracks active <see cref="EnemyCensorTarget"/> instances and performs zero-allocation
    /// camera frustum visibility tests so the URP mask pass costs 0 ms when no censored enemy
    /// is visible or awake in the current view.
    /// </summary>
    public static class EnemyCensorRegistry
    {
        public const int DefaultRenderingLayerIndex = 9;

        private static readonly HashSet<EnemyCensorTarget> ActiveTargets = new();
        private static readonly Plane[] FrustumPlanes = new Plane[6];
        private static int configuredRenderingLayerIndex = DefaultRenderingLayerIndex;

        public static int RenderingLayerIndex => configuredRenderingLayerIndex;
        public static uint RenderingLayerMask => 1u << configuredRenderingLayerIndex;
        public static int ActiveCount => ActiveTargets.Count;

        public static void Configure(int renderingLayerIndex)
        {
            if (renderingLayerIndex < 0 || renderingLayerIndex > 31)
                return;

            if (configuredRenderingLayerIndex == renderingLayerIndex)
                return;

            configuredRenderingLayerIndex = renderingLayerIndex;
            foreach (EnemyCensorTarget target in ActiveTargets)
            {
                if (target != null)
                    target.RefreshRenderingLayer();
            }
        }

        public static void Register(EnemyCensorTarget target)
        {
            if (target != null)
                ActiveTargets.Add(target);
        }

        public static void Unregister(EnemyCensorTarget target)
        {
            if (target != null)
                ActiveTargets.Remove(target);
        }

        public static bool HasVisibleTarget(Camera camera)
        {
            if (ActiveTargets.Count == 0 || camera == null)
                return false;

            GeometryUtility.CalculateFrustumPlanes(camera, FrustumPlanes);

            foreach (EnemyCensorTarget target in ActiveTargets)
            {
                if (target != null && target.IsVisibleInFrustum(FrustumPlanes))
                    return true;
            }

            return false;
        }
    }
}
