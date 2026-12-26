using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;

namespace RetubedCoop
{
    // This player's own figures, in the wrist menu and in mirrors, noted as they appear. Every hit is painted
    // on them, and asking Unity for them each time stopped a guest's raid for 24 ms per bullet.
    // One that never woke has no figure to paint yet.
    internal static class Mirrors
    {
        private static readonly List<PlayerMirrorBody> all = new List<PlayerMirrorBody>();
        internal static PlayerMirrorBody[] All { get { all.RemoveAll(m => !m); return all.ToArray(); } }

        internal static void Open() => new Harmony("lionmanofgod.coop.mirrors").Patch(AccessTools.Method(typeof(PlayerMirrorBody), "Awake"),
            prefix: new HarmonyMethod(typeof(Mirrors), nameof(Note)));

        private static void Note(PlayerMirrorBody __instance) => all.Add(__instance);
    }
}
