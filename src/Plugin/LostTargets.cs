using System;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // An enemy can aim at somebody whose body has just been removed. The game then fails in every frame before
    // it gets to choose another target, and that enemy stands still. Where he last saw them is good enough.
    internal static class LostTargets
    {
        private static bool said;

        internal static void Open(Harmony patches) =>
            patches.Patch(AccessTools.Method(typeof(Threat), nameof(Threat.GetPosition)), finalizer: new HarmonyMethod(typeof(LostTargets), nameof(Remember)));

        private static Exception Remember(Exception __exception, ref Threat __instance, ref Vector3 __result)
        {
            if (__exception == null) return null;
            __result = __instance.lastSeenPosition;
            if (!said) { said = true; Debug.Log("[Enemies] A target was gone. The enemy goes on with where it was."); }
            return null;
        }
    }
}
