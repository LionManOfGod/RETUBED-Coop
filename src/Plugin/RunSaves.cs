using System;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The game saves a run at the start of every level, so that a crash can be continued from the main menu.
    // A co-op level continued that way would be one player alone in it, with gear the co-op ledger also returns.
    // Leaving from the scoreboard still saves the run: there is no facility then.
    internal static class RunSaves
    {
        internal static void Open()
        {
            try
            {
                new Harmony("lionmanofgod.coop.runsaves").Patch(AccessTools.Method(typeof(Facility), nameof(Facility.SaveInProgressRun)),
                    prefix: new HarmonyMethod(typeof(RunSaves), nameof(Alone)));
            }
            catch (Exception error) { Debug.LogWarning("[Runs] Co-op levels are saved as runs in progress: " + error.Message); }
        }

        private static bool Alone()
        {
            if (!LivePause.On || !Singleton<Facility>.I) return true;
            Debug.Log("[Runs] This co-op level is not saved as a run in progress.");
            return false;
        }
    }
}
