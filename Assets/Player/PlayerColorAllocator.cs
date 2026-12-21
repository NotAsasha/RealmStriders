using System.Collections.Generic;

namespace Player
{
    /// <summary>
    /// Server-side slot allocator that assigns each connected player the lowest
    /// unoccupied color index and frees it when that player disconnects.
    /// </summary>
    public sealed class PlayerColorAllocator
    {
        private readonly Dictionary<ulong, byte> assignedByClient = new();
        private readonly List<ulong> staleBuffer = new();

        public byte Acquire(ulong clientId, int slotCount)
        {
            if (slotCount <= 1)
            {
                assignedByClient[clientId] = 0;
                return 0;
            }

            if (assignedByClient.TryGetValue(clientId, out byte existing) && existing < slotCount)
            {
                return existing;
            }

            byte chosen = 0;
            bool foundFree = false;
            int clampedSlots = slotCount > byte.MaxValue ? byte.MaxValue : slotCount;

            for (int candidate = 0; candidate < clampedSlots; candidate++)
            {
                if (!IsSlotOccupied((byte)candidate, clientId))
                {
                    chosen = (byte)candidate;
                    foundFree = true;
                    break;
                }
            }

            if (!foundFree)
            {
                chosen = (byte)(clientId % (ulong)clampedSlots);
            }

            assignedByClient[clientId] = chosen;
            return chosen;
        }

        public void Release(ulong clientId)
        {
            assignedByClient.Remove(clientId);
        }

        public void PruneDisconnected(IReadOnlyList<ulong> connectedClientIds)
        {
            if (assignedByClient.Count == 0) return;

            staleBuffer.Clear();
            foreach (ulong assignedClient in assignedByClient.Keys)
            {
                bool stillConnected = false;
                if (connectedClientIds != null)
                {
                    for (int i = 0; i < connectedClientIds.Count; i++)
                    {
                        if (connectedClientIds[i] == assignedClient)
                        {
                            stillConnected = true;
                            break;
                        }
                    }
                }

                if (!stillConnected)
                {
                    staleBuffer.Add(assignedClient);
                }
            }

            for (int i = 0; i < staleBuffer.Count; i++)
            {
                assignedByClient.Remove(staleBuffer[i]);
            }
        }

        public bool TryGetSlot(ulong clientId, out byte slot)
        {
            return assignedByClient.TryGetValue(clientId, out slot);
        }

        public void Reset()
        {
            assignedByClient.Clear();
            staleBuffer.Clear();
        }

        private bool IsSlotOccupied(byte candidate, ulong excludeClientId)
        {
            foreach (KeyValuePair<ulong, byte> kvp in assignedByClient)
            {
                if (kvp.Key != excludeClientId && kvp.Value == candidate)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
