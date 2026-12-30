using System.Collections.Generic;
using Player;
using UnityEngine;

namespace Enemy
{
    /// <summary>
    /// Tracks active <see cref="Enemy"/> instances without per-frame scene searches so camera
    /// horror effects can evaluate proximity dread with zero allocations on host, client, and solo play.
    /// </summary>
    public static class EnemyProximityRegistry
    {
        private static readonly List<Enemy> ActiveEnemies = new(16);
        private static float manualPulse;
        private static float lastPulseTime;

        public static int ActiveCount => ActiveEnemies.Count;
        public static IReadOnlyList<Enemy> ActiveEnemiesList => ActiveEnemies;

        public static void Register(Enemy enemy)
        {
            if (enemy != null && !ActiveEnemies.Contains(enemy))
                ActiveEnemies.Add(enemy);
        }

        public static void Unregister(Enemy enemy)
        {
            if (enemy != null)
                ActiveEnemies.Remove(enemy);
        }

        public static void AddDreadPulse(float amount)
        {
            manualPulse = Mathf.Clamp01(Mathf.Max(GetDecayedPulse(), amount));
            lastPulseTime = Time.unscaledTime;
        }

        public static float EvaluateDread(
            Vector3 cameraPosition,
            Vector3 cameraForward,
            float farDistance,
            float nearDistance,
            float chaseBoost,
            bool ignoreCameraFacing = false)
        {
            float maxDread = GetDecayedPulse();
            float safeFar = Mathf.Max(farDistance, nearDistance + 0.5f);

            for (int i = ActiveEnemies.Count - 1; i >= 0; i--)
            {
                Enemy enemy = ActiveEnemies[i];
                if (enemy == null)
                {
                    ActiveEnemies.RemoveAt(i);
                    continue;
                }

                if (!enemy.isActiveAndEnabled)
                    continue;

                if (enemy.IsSpawned)
                {
                    if (enemy.isDead.Value || enemy.IsBeingCaptured || enemy.IsEffectActive(EffectType.Asleep))
                        continue;
                }

                Vector3 enemyCenter = enemy.transform.position + Vector3.up * 1.1f;
                Vector3 toEnemy = enemyCenter - cameraPosition;
                float distSq = toEnemy.sqrMagnitude;
                if (distSq >= safeFar * safeFar)
                    continue;

                float dist = Mathf.Sqrt(distSq);
                float linearProximity = Mathf.InverseLerp(safeFar, nearDistance, dist);
                // Smooth steep rise: subtle creep far away, overwhelming dread inside ~8m.
                float distCurve = Mathf.Pow(Mathf.SmoothStep(0f, 1f, linearProximity), 1.35f);

                float facingMul = 1f;
                if (!ignoreCameraFacing && dist > 0.05f)
                {
                    float dot = Vector3.Dot(cameraForward, toEnemy / dist);
                    // Even an enemy right behind you induces dread, but looking toward it spikes harder.
                    facingMul = Mathf.Lerp(0.80f, 1.18f, Mathf.Clamp01(dot * 0.5f + 0.5f));
                }

                float dread = distCurve * facingMul;

                if (enemy.enemyState == EnemyState.IsChasingPlayer)
                    dread += chaseBoost * (0.35f + 0.65f * distCurve);

                // Higher-tier threats feel slightly more oppressive at the same range.
                float tierBonus = Mathf.Clamp01((enemy.dangerLevel - 1f) * 0.04f);
                dread *= 1f + tierBonus;

                if (dread > maxDread)
                    maxDread = dread;
            }

            return Mathf.Clamp01(maxDread);
        }

        private static float GetDecayedPulse()
        {
            if (manualPulse <= 0.0001f)
                return 0f;

            float elapsed = Mathf.Max(0f, Time.unscaledTime - lastPulseTime);
            float decayed = Mathf.Max(0f, manualPulse - elapsed * 1.4f);
            if (decayed <= 0.0001f)
                manualPulse = 0f;
            return decayed;
        }
    }
}
