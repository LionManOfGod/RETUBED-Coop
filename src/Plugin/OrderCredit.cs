using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // Host facilities only. Let native filters inspect the original damage source.
    internal sealed class OrderCredit : IDisposable
    {
        private readonly Harmony hooks = new Harmony("org.retubed.coop.ordercredit");
        private static Dictionary<ulong, RemoteTarget> squad;

        internal OrderCredit(Dictionary<ulong, RemoteTarget> targets)
        {
            squad = targets;
            try
            {
                var patch = new HarmonyMethod(typeof(OrderCredit), nameof(TeamCheck));
                foreach (var type in new[] { typeof(GenericWorkOrderScript), typeof(ProcGenWorkOrderScript) })
                    hooks.Patch(AccessTools.Method(type, "OnEventTracked"), transpiler: patch);
            }
            catch { Dispose(); throw; }
        }

        private static bool OutsideSquad(Entity source, Entity host)
        {
            if (source == Entity.Null) return true;
            if (source == host) return false;
            if (squad != null)
                foreach (var peer in squad.Values)
                    if (source == peer.Id) return false;
            return true;
        }

        private static IEnumerable<CodeInstruction> TeamCheck(IEnumerable<CodeInstruction> code)
        {
            var player = AccessTools.PropertyGetter(typeof(Player), nameof(Player.AIEntity));
            var different = AccessTools.Method(typeof(Entity), "op_Inequality");
            bool compare = false;
            int replaced = 0;
            foreach (var op in code)
            {
                if (compare && op.Calls(different))
                {
                    op.operand = AccessTools.Method(typeof(OrderCredit), nameof(OutsideSquad));
                    replaced++;
                }
                compare = op.Calls(player);
                yield return op;
            }
            if (replaced != 1) throw new InvalidOperationException("Unrecognized work order kill check.");
        }

        // Match Facility.ExtractLoot's pair of events for each saved object.
        // Do not call ExtractLoot itself: that would also credit the host stash.
        internal static void Extracted(CompoundObjectState saved)
        {
            var facility = Singleton<Facility>.I;
            var tracker = Singleton<EventTracker>.I;
            foreach (var part in saved.Objects)
            {
                ItemDef item = part.ItemDef.GetAsset<ItemDef>();
                if (!item) continue;
                object[] payload = { item };
                tracker.Track(EventTracker.EventType.FacilityItemExtractedViaTube, facility, payload);
                tracker.Track(EventTracker.EventType.FacilityItemExtracted, facility, payload);
            }
        }

        public void Dispose()
        {
            squad = null;
            hooks.UnpatchSelf();
        }
    }
}
