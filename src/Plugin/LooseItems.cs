using System.Collections.Generic;
using Footlong;
using HarmonyLib;

namespace RetubedCoop
{
    // Every item there is, noted as it appears. Asking Unity for them goes through the whole level:
    // more than 20 ms in one frame of a raid.
    internal static class LooseItems
    {
        private static readonly List<Storable> all = new List<Storable>();
        internal static int Count => all.Count;

        internal static void Open() => new Harmony("lionmanofgod.coop.items").Patch(AccessTools.Method(typeof(Storable), "Awake"),
            prefix: new HarmonyMethod(typeof(LooseItems), nameof(Note)));

        private static void Note(Storable __instance) => all.Add(__instance);

        // The one at this place. A gone one makes room for the last.
        internal static Storable At(int place)
        {
            while (place < all.Count)
            {
                if (all[place]) return all[place];
                all[place] = all[all.Count - 1];
                all.RemoveAt(all.Count - 1);
            }
            return null;
        }
    }
}
