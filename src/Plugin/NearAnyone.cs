using Footlong;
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
        // The game also saves work on every enemy that its own player has no view of: the body is held upright, dead or
        // alive, and robots stop. Guests shot somebody's head off, and the body went on standing there.
        private const float Lively = 45, Falling = 90;
        // For trials.
        internal static int Spoke, Moving;

        internal static void Open(Harmony patches, PoseSession room)
        {
            session = room;
            patches.Patch(AccessTools.Method(typeof(SosigBrain), "IsInRangeForSpeech"), postfix: new HarmonyMethod(typeof(NearAnyone), nameof(Speaks)));
            patches.Patch(AccessTools.PropertyGetter(typeof(Footlong.PROcclusion.PROccludable), nameof(Footlong.PROcclusion.PROccludable.SuperOccluded)), postfix: new HarmonyMethod(typeof(NearAnyone), nameof(Moves)));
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

        private static void Moves(Footlong.PROcclusion.PROccludable __instance, ref bool __result)
        {
            if (!__result || session == null || session.Tracks.Count == 0) return;
            // Whoever falls, does so at any distance where a guest may still see or shoot them.
            float reach = __instance.TryGetComponent<Sosig>(out var enemy) && enemy.body && enemy.body.BodyState != SosigBody.EBodyState.InControl ? Falling : Lively;
            if (!Guest(__instance.transform.position, reach)) return;
            __result = false;
            Moving++;
        }

        private static void Speaks(SosigBrain __instance, ref bool __result)
        {
            if (__result || !Guest(__instance.transform.position, Speech)) return;
            __result = true;
            Spoke++;
        }
    }
}
