using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The game lets an enemy speak within 40 m of its own player. In a room that player is the host, so guests far
    // from the host met enemies that never spoke. Here every player counts. Their steps each game makes itself.
    internal static class NearAnyone
    {
        private const float Speech = 40;
        private static PoseSession session;
        // For trials.
        internal static int Spoke;

        internal static void Open(Harmony patches, PoseSession room)
        {
            session = room;
            patches.Patch(AccessTools.Method(typeof(SosigBrain), "IsInRangeForSpeech"), postfix: new HarmonyMethod(typeof(NearAnyone), nameof(Speaks)));
        }

        internal static void Close() => session = null;

        private static bool Guest(Vector3 at, float reach)
        {
            if (session == null) return false;
            foreach (var track in session.Tracks.Values)
            {
                var head = track.Latest.Head;
                if (head.IsValid && (new Vector3(head.X, head.Y, head.Z) - at).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        private static void Speaks(SosigBrain __instance, ref bool __result)
        {
            if (__result || !Guest(__instance.transform.position, Speech)) return;
            __result = true;
            Spoke++;
        }
    }
}
