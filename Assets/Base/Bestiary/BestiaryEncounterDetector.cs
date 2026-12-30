using System.Collections.Generic;
using Enemy;
using UnityEngine;

namespace Base.Bestiary
{
    /// <summary>
    /// Zero-allocation local client line-of-sight sensor that reports newly spotted enemies
    /// to the server for authoritative Bestiary discovery.
    /// </summary>
    public static class BestiaryEncounterDetector
    {
        private const float CheckIntervalSeconds = 0.25f;
        private const float MaxVisualDiscoveryDistance = 22f;
        private const float MaxViewHalfAngleDegrees = 36f;
        private const float ViewportMargin = 0.08f;
        private const float ReportCooldownSeconds = 1.5f;

        private static readonly RaycastHit[] RaycastBuffer = new RaycastHit[16];
        private static readonly Dictionary<BestiaryEnemyId, float> LastReportTimeBySpecies = new(16);
        private static readonly float CosMaxHalfAngle = Mathf.Cos(MaxViewHalfAngleDegrees * Mathf.Deg2Rad);

        private static float nextCheckTime;
        private static int occlusionLayerMask = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            LastReportTimeBySpecies.Clear();
            nextCheckTime = 0f;
            occlusionLayerMask = -1;
        }

        public static void TickLocalCamera(Camera viewerCamera, Transform localPlayerRoot)
        {
            if (viewerCamera == null || !viewerCamera.isActiveAndEnabled) return;
            if (Time.unscaledTime < nextCheckTime) return;
            nextCheckTime = Time.unscaledTime + CheckIntervalSeconds;

            GameManager gm = GameManager.Instance;
            if (gm == null || !gm.IsSpawned) return;

            IReadOnlyList<Enemy.Enemy> enemies = EnemyProximityRegistry.ActiveEnemiesList;
            if (enemies == null || enemies.Count == 0) return;

            int mask = GetOcclusionLayerMask();
            Vector3 camPos = viewerCamera.transform.position;
            Vector3 camForward = viewerCamera.transform.forward;
            float maxDistSq = MaxVisualDiscoveryDistance * MaxVisualDiscoveryDistance;
            float now = Time.unscaledTime;

            for (int i = 0; i < enemies.Count; i++)
            {
                Enemy.Enemy enemy = enemies[i];
                if (enemy == null || !enemy.isActiveAndEnabled || !enemy.IsSpawned) continue;
                if (!enemy.CanBeDiscoveredBySight) continue;

                BestiaryEnemyId id = enemy.BestiaryId;
                if (id == BestiaryEnemyId.None || gm.IsEnemyDiscovered(id)) continue;

                if (LastReportTimeBySpecies.TryGetValue(id, out float lastSent) &&
                    now - lastSent < ReportCooldownSeconds)
                {
                    continue;
                }

                Vector3 primaryPoint = enemy.GetVisualCenterWorld();
                if (!IsPointInSight(viewerCamera, camPos, camForward, maxDistSq, primaryPoint, enemy.transform, localPlayerRoot, mask))
                {
                    Vector3 fallbackPoint = enemy.transform.position + Vector3.up * 0.9f;
                    if ((fallbackPoint - primaryPoint).sqrMagnitude < 0.04f ||
                        !IsPointInSight(viewerCamera, camPos, camForward, maxDistSq, fallbackPoint, enemy.transform, localPlayerRoot, mask))
                    {
                        continue;
                    }
                }

                if (enemy.NetworkObject != null && enemy.NetworkObject.IsSpawned)
                {
                    LastReportTimeBySpecies[id] = now;
                    gm.ReportEnemyEncounteredServerRpc(enemy.NetworkObject);
                }
            }
        }

        private static bool IsPointInSight(
            Camera viewerCamera,
            Vector3 camPos,
            Vector3 camForward,
            float maxDistSq,
            Vector3 targetPoint,
            Transform enemyRoot,
            Transform localPlayerRoot,
            int mask)
        {
            Vector3 toTarget = targetPoint - camPos;
            float distSq = toTarget.sqrMagnitude;
            if (distSq < 0.09f || distSq > maxDistSq) return false;

            float dist = Mathf.Sqrt(distSq);
            Vector3 dir = toTarget / dist;
            if (Vector3.Dot(camForward, dir) < CosMaxHalfAngle) return false;

            Vector3 viewport = viewerCamera.WorldToViewportPoint(targetPoint);
            if (viewport.z <= 0.25f ||
                viewport.x < ViewportMargin || viewport.x > 1f - ViewportMargin ||
                viewport.y < ViewportMargin || viewport.y > 1f - ViewportMargin)
            {
                return false;
            }

            int hitCount = Physics.RaycastNonAlloc(camPos, dir, RaycastBuffer, dist, mask, QueryTriggerInteraction.Ignore);
            float closestDist = float.PositiveInfinity;
            Transform closestTransform = null;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = RaycastBuffer[i].collider;
                if (col == null) continue;
                Transform tr = col.transform;
                if (localPlayerRoot != null && (tr == localPlayerRoot || tr.IsChildOf(localPlayerRoot))) continue;

                float hitDist = RaycastBuffer[i].distance;
                if (hitDist < closestDist)
                {
                    closestDist = hitDist;
                    closestTransform = tr;
                }
            }

            if (closestTransform == null) return true;
            return closestTransform == enemyRoot || closestTransform.IsChildOf(enemyRoot);
        }

        private static int GetOcclusionLayerMask()
        {
            if (occlusionLayerMask != -1) return occlusionLayerMask;

            int excluded = (1 << 2) | (1 << 5); // Ignore Raycast, UI
            int radarLayer = LayerMask.NameToLayer("RadarOnly");
            if (radarLayer >= 0) excluded |= 1 << radarLayer;
            int postProcLayer = LayerMask.NameToLayer("PostProc");
            if (postProcLayer >= 0) excluded |= 1 << postProcLayer;
            int inGameUiLayer = LayerMask.NameToLayer("InGameUI");
            if (inGameUiLayer >= 0) excluded |= 1 << inGameUiLayer;
            int shopLayer = LayerMask.NameToLayer("Shop");
            if (shopLayer >= 0) excluded |= 1 << shopLayer;

            occlusionLayerMask = ~excluded;
            return occlusionLayerMask;
        }
    }
}
