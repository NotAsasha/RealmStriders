using System.Collections.Generic;
using UnityEngine;

namespace Player.Equipment
{
    /// <summary>
    /// Tracks spawned world items and toggles the URP outline rendering layer bit on nearby lying items.
    /// Zero allocations per frame; distance fade and occlusion dimming are handled GPU-side by ItemOutlineFeature.
    /// </summary>
    public static class ItemOutlineRegistry
    {
        private const float EnterBoundsMargin = 0.75f;
        private const float ExitBoundsMargin = 1.25f;

        private static readonly List<Item> RegisteredItems = new(64);
        private static uint renderingLayerBit = 1u << 8;
        private static float maxDistance = 5f;
        private static int activeOutlinedCount;

        public static int ActiveOutlinedCount => activeOutlinedCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            RegisteredItems.Clear();
            activeOutlinedCount = 0;
        }

        public static void Configure(int renderingLayerIndex, float outlineMaxDistance)
        {
            int clampedLayer = Mathf.Clamp(renderingLayerIndex, 0, 31);
            uint newBit = 1u << clampedLayer;
            if (newBit != renderingLayerBit)
            {
                ClearAll();
                renderingLayerBit = newBit;
            }

            maxDistance = Mathf.Max(0.5f, outlineMaxDistance);
        }

        public static void Register(Item item)
        {
            if (item == null || item.OutlineRegistryIndex >= 0) return;

            item.OutlineRegistryIndex = RegisteredItems.Count;
            RegisteredItems.Add(item);
        }

        public static void Unregister(Item item)
        {
            if (item == null) return;

            SetItemOutlined(item, false);

            int index = item.OutlineRegistryIndex;
            if (index < 0 || index >= RegisteredItems.Count || RegisteredItems[index] != item)
            {
                item.OutlineRegistryIndex = -1;
                return;
            }

            int lastIndex = RegisteredItems.Count - 1;
            if (index != lastIndex)
            {
                Item lastItem = RegisteredItems[lastIndex];
                RegisteredItems[index] = lastItem;
                if (lastItem != null)
                {
                    lastItem.OutlineRegistryIndex = index;
                }
            }

            RegisteredItems.RemoveAt(lastIndex);
            item.OutlineRegistryIndex = -1;
        }

        public static void ClearItem(Item item)
        {
            if (item == null) return;
            SetItemOutlined(item, false);
        }

        public static void ClearAll()
        {
            if (activeOutlinedCount == 0) return;

            for (int i = 0; i < RegisteredItems.Count; i++)
            {
                Item item = RegisteredItems[i];
                if (item != null && item.IsOutlineActive)
                {
                    SetItemOutlined(item, false);
                }
            }

            activeOutlinedCount = 0;
        }

        public static void UpdateProximity(Vector3 viewerPosition)
        {
            if (RegisteredItems.Count == 0) return;

            float enterRadius = maxDistance + EnterBoundsMargin;
            float exitRadius = maxDistance + ExitBoundsMargin;
            float enterRadiusSq = enterRadius * enterRadius;
            float exitRadiusSq = exitRadius * exitRadius;

            for (int i = RegisteredItems.Count - 1; i >= 0; i--)
            {
                Item item = RegisteredItems[i];
                if (item == null)
                {
                    RemoveDeadSlot(i);
                    continue;
                }

                if (!IsEligible(item))
                {
                    if (item.IsOutlineActive)
                    {
                        SetItemOutlined(item, false);
                    }
                    continue;
                }

                Vector3 delta = item.transform.position - viewerPosition;
                float sqrDistance = delta.sqrMagnitude;
                if (item.IsOutlineActive)
                {
                    if (sqrDistance > exitRadiusSq)
                    {
                        SetItemOutlined(item, false);
                    }
                }
                else if (sqrDistance <= enterRadiusSq)
                {
                    SetItemOutlined(item, true);
                }
            }
        }

        private static bool IsEligible(Item item)
        {
            return item.isActiveAndEnabled &&
                   item.IsSpawned &&
                   !item.isCurrentlyHeld &&
                   item.IsInventoryVisible;
        }

        private static void SetItemOutlined(Item item, bool enabled)
        {
            if (item.IsOutlineActive == enabled) return;

            item.IsOutlineActive = enabled;
            Renderer[] renderers = item.OutlineRenderers;
            if (renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer rend = renderers[i];
                    if (rend == null) continue;

                    uint mask = rend.renderingLayerMask;
                    if (enabled)
                    {
                        rend.renderingLayerMask = mask | renderingLayerBit;
                    }
                    else
                    {
                        rend.renderingLayerMask = mask & ~renderingLayerBit;
                    }
                }
            }

            activeOutlinedCount = enabled
                ? activeOutlinedCount + 1
                : Mathf.Max(0, activeOutlinedCount - 1);
        }

        private static void RemoveDeadSlot(int index)
        {
            int lastIndex = RegisteredItems.Count - 1;
            if (index != lastIndex)
            {
                Item lastItem = RegisteredItems[lastIndex];
                RegisteredItems[index] = lastItem;
                if (lastItem != null)
                {
                    lastItem.OutlineRegistryIndex = index;
                }
            }

            RegisteredItems.RemoveAt(lastIndex);
        }
    }
}
