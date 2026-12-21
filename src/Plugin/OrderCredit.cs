using System;
using System.Collections.Generic;
using System.Reflection.Emit;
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
                hooks.Patch(AccessTools.Method(typeof(EventTracker), nameof(EventTracker.IsEventValid),
                    new[] { typeof(EventTracker.EventType), typeof(List<EventFilter>), typeof(object), typeof(bool), typeof(object[]) }),
                    transpiler: new HarmonyMethod(typeof(OrderCredit), nameof(ActorFilters)));
            }
            catch { Dispose(); throw; }
        }

        private static RemoteTarget Guest(Entity source)
        {
            if (source != Entity.Null && squad != null)
                foreach (var peer in squad.Values)
                    if (source == peer.Id) return peer;
            return null;
        }

        private static bool OutsideSquad(Entity source, Entity host) =>
            source == Entity.Null || (source != host && Guest(source) == null);

        private static RemoteTarget Shooter(EventTracker.EventType kind, object[] data) =>
            kind == EventTracker.EventType.Kill && data != null && data.Length > 1 && data[1] is DamageSource damage
                ? Guest(damage.entity) : null;

        private static float ActorHealth(float original, EventTracker.EventType kind, object[] data) =>
            Shooter(kind, data)?.Health ?? original;

        private static Vector3 ActorPosition(Vector3 original, EventTracker.EventType kind, object[] data) =>
            Shooter(kind, data)?.HeadPosition ?? original;

        // Both work order scripts evaluate constraints BEFORE checking the shooter.
        // Substitute only the two player reads, keeping native comparisons, area
        // hierarchy, unique-event bookkeeping and reset conditions intact. Use
        // this invocation's arguments so nested events cannot inherit a shooter.
        private static IEnumerable<CodeInstruction> ActorFilters(IEnumerable<CodeInstruction> code)
        {
            var health = AccessTools.PropertyGetter(typeof(Player), nameof(Player.CurrentHealth));
            var head = AccessTools.PropertyGetter(typeof(Player), nameof(Player.Head));
            var position = AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position));
            bool afterHead = false, foundHealth = false, foundPosition = false;
            foreach (var op in code)
            {
                yield return op;
                bool readHealth = op.Calls(health);
                bool readPosition = afterHead && op.Calls(position);
                afterHead = op.Calls(head);
                if (!readHealth && !readPosition) continue;
                foundHealth |= readHealth;
                foundPosition |= readPosition;
                yield return new CodeInstruction(OpCodes.Ldarg_1); // eventType
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)5); // additionalData
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(OrderCredit),
                    readHealth ? nameof(ActorHealth) : nameof(ActorPosition)));
            }
            if (!foundHealth || !foundPosition)
                throw new InvalidOperationException("Unrecognized work order health or area filter.");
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
