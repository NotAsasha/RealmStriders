using System;
using System.Collections.Generic;

namespace Enemy
{
    public enum BestiaryEnemyId
    {
        None = 0,
        Grabar = 1,
        Runner = 2,
        Grinder = 3,
        Walker = 4,
        LureMan = 5,
        Shocker = 6,
        CasinoMonster = 7,
        InvisiMan = 8
    }

    /// <summary>
    /// Pure helper for mapping enemy species to bitmask flags and persistent save keys.
    /// </summary>
    public static class BestiaryProgression
    {
        public static readonly BestiaryEnemyId[] AllEnemies =
        {
            BestiaryEnemyId.Grabar,
            BestiaryEnemyId.Runner,
            BestiaryEnemyId.Grinder,
            BestiaryEnemyId.Walker,
            BestiaryEnemyId.LureMan,
            BestiaryEnemyId.Shocker,
            BestiaryEnemyId.CasinoMonster,
            BestiaryEnemyId.InvisiMan
        };

        public static int TotalEnemyCount => AllEnemies.Length;

        public static uint ToBitMask(BestiaryEnemyId id)
        {
            int index = (int)id - 1;
            if (index < 0 || index >= 32) return 0u;
            return 1u << index;
        }

        public static bool IsDiscovered(uint mask, BestiaryEnemyId id)
        {
            uint bit = ToBitMask(id);
            return bit != 0u && (mask & bit) != 0u;
        }

        public static uint AddDiscovered(uint mask, BestiaryEnemyId id)
        {
            return mask | ToBitMask(id);
        }

        public static int CountDiscovered(uint mask)
        {
            int count = 0;
            for (int i = 0; i < AllEnemies.Length; i++)
            {
                if (IsDiscovered(mask, AllEnemies[i])) count++;
            }
            return count;
        }

        public static string ToKey(BestiaryEnemyId id) => id switch
        {
            BestiaryEnemyId.Grabar => "grabar",
            BestiaryEnemyId.Runner => "runner",
            BestiaryEnemyId.Grinder => "grinder",
            BestiaryEnemyId.Walker => "walker",
            BestiaryEnemyId.LureMan => "lureman",
            BestiaryEnemyId.Shocker => "shocker",
            BestiaryEnemyId.CasinoMonster => "casinomonster",
            BestiaryEnemyId.InvisiMan => "invisiman",
            _ => string.Empty
        };

        public static bool TryParseKey(string key, out BestiaryEnemyId id)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                id = BestiaryEnemyId.None;
                return false;
            }

            switch (key.Trim().ToLowerInvariant())
            {
                case "grabar":
                    id = BestiaryEnemyId.Grabar;
                    return true;
                case "runner":
                    id = BestiaryEnemyId.Runner;
                    return true;
                case "grinder":
                    id = BestiaryEnemyId.Grinder;
                    return true;
                case "walker":
                case "hush":
                    id = BestiaryEnemyId.Walker;
                    return true;
                case "lureman":
                    id = BestiaryEnemyId.LureMan;
                    return true;
                case "shocker":
                    id = BestiaryEnemyId.Shocker;
                    return true;
                case "casinomonster":
                case "casino":
                    id = BestiaryEnemyId.CasinoMonster;
                    return true;
                case "invisiman":
                    id = BestiaryEnemyId.InvisiMan;
                    return true;
                default:
                    id = BestiaryEnemyId.None;
                    return false;
            }
        }

        public static List<string> SerializeKeys(uint mask)
        {
            List<string> result = new(AllEnemies.Length);
            for (int i = 0; i < AllEnemies.Length; i++)
            {
                BestiaryEnemyId id = AllEnemies[i];
                if (IsDiscovered(mask, id))
                {
                    result.Add(ToKey(id));
                }
            }
            return result;
        }

        public static uint DeserializeMask(IEnumerable<string> keys)
        {
            if (keys == null) return 0u;

            uint mask = 0u;
            foreach (string key in keys)
            {
                if (TryParseKey(key, out BestiaryEnemyId id))
                {
                    mask = AddDiscovered(mask, id);
                }
            }
            return mask;
        }

        public static BestiaryEnemyId ResolveFallbackId(Enemy enemy)
        {
            if (enemy == null) return BestiaryEnemyId.None;

            return enemy switch
            {
                Grabar => BestiaryEnemyId.Grabar,
                Runner.Runner => BestiaryEnemyId.Runner,
                Grinder.Grinder => BestiaryEnemyId.Grinder,
                Walker.Walker => BestiaryEnemyId.Walker,
                LureMan.LureMan => BestiaryEnemyId.LureMan,
                Shocker.Shocker => BestiaryEnemyId.Shocker,
                Casino.CasinoMonster => BestiaryEnemyId.CasinoMonster,
                _ => enemy.dangerLevel >= 4.5f ? BestiaryEnemyId.InvisiMan : BestiaryEnemyId.None
            };
        }
    }
}
