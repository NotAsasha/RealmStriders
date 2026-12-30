using System;
using Enemy;
using UnityEngine;

namespace Base.Bestiary
{
    [Serializable]
    public sealed class BestiaryEntryData
    {
        public BestiaryEnemyId enemyId = BestiaryEnemyId.None;
        public string displayName = string.Empty;
        public string roleTag = string.Empty;
        public string classification = string.Empty;
        [Range(1, 5)] public int dangerStars = 1;
        [TextArea(2, 4)] public string behavior = string.Empty;
        [TextArea(2, 3)] public string struggle = string.Empty;
        [TextArea(2, 4)] public string counterplay = string.Empty;
        [TextArea(1, 3)] public string cageTrait = string.Empty;
        public string habitat = string.Empty;

        [Header("3D Preview")]
        public GameObject previewPrefab;
        [Min(0.1f)] public float previewScale = 1f;
        public Vector3 previewOffset = Vector3.zero;
        [Min(0.3f)] public float previewOrthoSize = 1.45f;
        public float previewInitialYaw = -28f;
    }

    [CreateAssetMenu(fileName = "BestiaryCatalog", menuName = "Realm Striders/Bestiary Catalog")]
    public sealed class BestiaryCatalog : ScriptableObject
    {
        [SerializeField] private BestiaryEntryData[] entries = Array.Empty<BestiaryEntryData>();

        public BestiaryEntryData[] Entries => entries;
        public int Count => entries != null ? entries.Length : 0;

        public BestiaryEntryData GetByIndex(int index)
        {
            if (entries == null || index < 0 || index >= entries.Length) return null;
            return entries[index];
        }

        public int FindIndex(BestiaryEnemyId id)
        {
            if (entries == null || id == BestiaryEnemyId.None) return -1;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null && entries[i].enemyId == id) return i;
            }
            return -1;
        }
    }
}
