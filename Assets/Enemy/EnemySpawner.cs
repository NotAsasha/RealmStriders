using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Enemy
{
    public class EnemySpawner : NetworkBehaviour
    {
        [SerializeField] private EnemyPool[] enemiesByDanger;
        [Tooltip("Optional per-map enemy pools keyed by mission scene name (e.g. Field, Casino, Library). Falls back to enemiesByDanger.")]
        [SerializeField] private MapEnemyPool[] mapEnemyPools;
        [SerializeField, Min(2)] private int maximumThreatBudget = 20;
        [SerializeField, Range(1, 7)] private int maximumMissionEnemies = 5;
        [SerializeField] private Enemy[] finalMissionEnemies;
        private readonly System.Random encounterRandom = new();

        [SerializeField] private Vector3 worldCenter = new(0f, 0f, 0f);
        [SerializeField] private float portalArea = 30f;
        [SerializeField] private float spawnRadius = 100f;
        [SerializeField] private Vector3 portalPos = new(3f, 0f, 0f);

        public FixedList32Bytes<int> CreateMissionDangers(int teamRating, bool finalMission, string mapName = null)
        {
            var dangers = new FixedList32Bytes<int>();
            if (finalMission)
            {
                if (!ValidateFinalRoster(dangers.Capacity)) return dangers;
                foreach (Enemy enemy in finalMissionEnemies)
                    dangers.Add(Mathf.RoundToInt(enemy.dangerLevel));
                return dangers;
            }

            EnemyPool[] pools = ResolvePoolsForMap(mapName);
            int availableMaxTier = pools != null ? pools.Length : 0;
            int maxDanger = Mathf.Min(GetMaxDanger(teamRating), availableMaxTier);
            if (maxDanger < 1)
            {
                Debug.LogError($"No enemy pools configured for map '{mapName}'.", this);
                return dangers;
            }

            int limit = Mathf.Max(2, maximumThreatBudget);
            int budget = Mathf.Min(limit, Mathf.Clamp(teamRating, 0, limit) + 2);
            int maxEnemies = Mathf.Clamp(maximumMissionEnemies, 1, dangers.Capacity);
            foreach (int danger in EnemyEncounterBudget.Generate(budget, maxDanger,
                maxEnemies, encounterRandom)) dangers.Add(danger);
            return dangers;
        }

        private bool ValidateFinalRoster(int capacity)
        {
            if (finalMissionEnemies == null || finalMissionEnemies.Length == 0 || finalMissionEnemies.Length > capacity)
            {
                Debug.LogError("End requires an explicit enemy roster that fits the mission payload.", this);
                return false;
            }
            var unique = new HashSet<Enemy>();
            foreach (Enemy enemy in finalMissionEnemies)
            {
                if (enemy == null || !enemy.TryGetComponent<NetworkObject>(out _) || !unique.Add(enemy) ||
                    enemy.dangerLevel < 1 || enemy.dangerLevel > 5)
                {
                    Debug.LogError("End roster contains a missing, duplicate or invalid enemy prefab.", this);
                    return false;
                }
            }
            return true;
        }

        public bool TryPrepareSpawnPlan(
            FixedList32Bytes<int> dangerLevels,
            bool finalMission,
            string mapName,
            out GameObject[] prefabs,
            out Vector3[] positions)
        {
            prefabs = null;
            positions = null;

            if (!IsServer || dangerLevels.Length == 0) return false;
            if (finalMission && (!ValidateFinalRoster(dangerLevels.Capacity) ||
                finalMissionEnemies.Length != dangerLevels.Length)) return false;

            EnemyPool[] activePools = finalMission ? null : ResolvePoolsForMap(mapName);

            var plannedPrefabs = new GameObject[dangerLevels.Length];
            var plannedPositions = new Vector3[dangerLevels.Length];
            for (int i = 0; i < dangerLevels.Length; i++)
            {
                int danger = dangerLevels[i];
                if (finalMission)
                {
                    if (danger != Mathf.RoundToInt(finalMissionEnemies[i].dangerLevel)) return false;
                    plannedPrefabs[i] = finalMissionEnemies[i].gameObject;
                }
                else
                {
                    if (activePools == null || danger < 1 || danger > activePools.Length) return false;
                    var pool = activePools[danger - 1].enemies;
                    if (pool == null || pool.Length == 0) return false;
                    plannedPrefabs[i] = pool[Random.Range(0, pool.Length)];
                }
                if (plannedPrefabs[i] == null || !plannedPrefabs[i].TryGetComponent<Enemy>(out _) ||
                    !plannedPrefabs[i].TryGetComponent<NetworkObject>(out _) || !RandomMapPoint(out plannedPositions[i]))
                {
                    Debug.LogError("Could not prepare every mission target; no enemies were spawned.", this);
                    return false;
                }
            }

            prefabs = plannedPrefabs;
            positions = plannedPositions;
            return true;
        }

        public Enemy SpawnPreparedEnemy(GameObject prefab, Vector3 position)
        {
            if (!IsServer || prefab == null) return null;

            var enemyObj = Instantiate(prefab, position, Quaternion.identity);
            SceneManager.MoveGameObjectToScene(enemyObj, GameManager.Instance.missionScene);
            var netObj = enemyObj.GetComponent<NetworkObject>();
            netObj.Spawn(true);
            Enemy spawned = netObj.GetComponent<Enemy>();
            GameManager.Instance.RegisterMissionEnemy(spawned);
            return spawned;
        }

        public bool SpawnEnemies(FixedList32Bytes<int> dangerLevels, bool finalMission = false, string mapName = null)
        {
            if (!TryPrepareSpawnPlan(dangerLevels, finalMission, mapName, out GameObject[] prefabs, out Vector3[] positions))
                return false;

            for (int i = 0; i < prefabs.Length; i++)
            {
                SpawnPreparedEnemy(prefabs[i], positions[i]);
            }
            return true;
        }

        private EnemyPool[] ResolvePoolsForMap(string mapName)
        {
            if (!string.IsNullOrEmpty(mapName) && mapEnemyPools != null)
            {
                for (int i = 0; i < mapEnemyPools.Length; i++)
                {
                    MapEnemyPool entry = mapEnemyPools[i];
                    if (entry != null &&
                        !string.IsNullOrEmpty(entry.mapName) &&
                        string.Equals(entry.mapName, mapName, System.StringComparison.OrdinalIgnoreCase) &&
                        entry.enemiesByDanger != null &&
                        entry.enemiesByDanger.Length > 0)
                    {
                        return entry.enemiesByDanger;
                    }
                }
            }

            return enemiesByDanger;
        }

        public static int GetMaxDanger(int teamRating)
        {
            if (teamRating <= 3) return 2;
            if (teamRating <= 6) return 3;
            if (teamRating <= 9) return 4;
            return 5;
        }

        public bool RandomMapPoint(out Vector3 position)
        {
            for (int i = 0; i < 1000; i++)
            {
                if (!RandomMove.RandomPoint(worldCenter, spawnRadius, out var searchPos)) continue;
                if (searchPos.y < -30f) continue;
                if (Vector3.Distance(searchPos, portalPos) <= portalArea) continue;
                position = searchPos;
                return true;
            }
            position = worldCenter;
            Debug.LogError("No valid enemy spawn location found.", this);
            return false;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(worldCenter, portalArea);
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(worldCenter, spawnRadius);
        }
    }

    [System.Serializable]
    public class EnemyPool
    {
        public GameObject[] enemies;
    }

    [System.Serializable]
    public class MapEnemyPool
    {
        public string mapName;
        public EnemyPool[] enemiesByDanger;
    }
}
