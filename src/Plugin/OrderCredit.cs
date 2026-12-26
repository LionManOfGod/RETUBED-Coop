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
    // Host campaign sessions only. Let native filters inspect the original damage source.
    internal sealed partial class OrderCredit : IDisposable
    {
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.ordercredit");
        private static Dictionary<ulong, RemoteTarget> squad;

        private static SharedItems effects;

        internal OrderCredit(Dictionary<ulong, RemoteTarget> targets,SharedItems shared)
        {
            squad = targets;
            effects = shared;
            try
            {
                var patch = new HarmonyMethod(typeof(OrderCredit), nameof(TeamCheck));
                foreach (var type in new[] { typeof(GenericWorkOrderScript), typeof(ProcGenWorkOrderScript) })
                {
                    hooks.Patch(AccessTools.Method(type, "OnEventTracked"), transpiler: patch);
                    Jumps.Keep(hooks, AccessTools.Method(type, "OnEventTracked"));
                }
                hooks.Patch(AccessTools.Method(typeof(EventTracker), nameof(EventTracker.IsEventValid),
                    new[] { typeof(EventTracker.EventType), typeof(List<EventFilter>), typeof(object), typeof(bool), typeof(object[]) }),
                    prefix: new HarmonyMethod(typeof(OrderCredit), nameof(ActorConditions)),
                    transpiler: new HarmonyMethod(typeof(OrderCredit), nameof(ActorFilters)));
                Jumps.Keep(hooks, AccessTools.Method(typeof(EventTracker), nameof(EventTracker.IsEventValid),
                    new[] { typeof(EventTracker.EventType), typeof(List<EventFilter>), typeof(object), typeof(bool), typeof(object[]) }));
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

        // EventTracker dispatches synchronously. Bind the actor to this exact
        // payload, including a distinct empty array for grab and shoot events.
        // Nested native events must never inherit the previous actor.
        private static (EventTracker.EventType Kind, object[] Data, RemoteTarget Actor) dispatch;

        internal static void TrackGuest(ulong player,EventTracker.EventType kind,object source,params object[] data)
        {
            var tracker = Singleton<EventTracker>.I;
            if (!tracker) return;
            TrackActor(tracker,squad != null && squad.TryGetValue(player,out var actor) ? actor : null,kind,source,data);
        }

        internal static int Counted;
        internal static void TrackActor(EventTracker tracker,RemoteTarget actor,EventTracker.EventType kind,
            object source,object[] data,
            UnityEngine.Events.UnityAction<EventTracker.EventType,object,object[]> isolatedTrial = null)
        {
            // Host actions use native tracking directly. A delayed relay must
            // never run native player filters with a missing or retired guest.
            if (actor == null || !actor.Member.Connected || !ReferenceEquals(Guest(actor.Id),actor)) return;
            var previous = dispatch;
            try
            {
                if (data.Length == 0) data = new object[0];
                dispatch = (kind,data,actor);
                if (isolatedTrial == null) { tracker.Track(kind,source,data); Counted++; }
                else isolatedTrial(kind,source,data);
            }
            finally { dispatch = previous; }
        }

        internal static RemoteTarget Actor(EventTracker.EventType kind, object[] data)
        {
            if (kind == EventTracker.EventType.Kill)
                return data != null && data.Length > 1 && data[1] is DamageSource damage ? Guest(damage.entity) : null;
            return kind == dispatch.Kind && ReferenceEquals(data,dispatch.Data) ? dispatch.Actor : null;
        }

        private static float ActorHealth(float original, EventTracker.EventType kind, object[] data) =>
            Actor(kind, data)?.Health ?? original;

        private static Vector3 ActorPosition(Vector3 original, EventTracker.EventType kind, object[] data)
        {
            var actor = Actor(kind,data);
            if (actor == null) return original;
            // Area transitions use the accepted sample, not the interpolated avatar.
            return kind == EventTracker.EventType.Visit ? VisitHead(actor.OrderFrame) : actor.HeadPosition;
        }

        private static IStatusEffectCollection ActorEffects(IStatusEffectCollection original,
            EventTracker.EventType kind, object[] data)
        {
            var shooter = Actor(kind,data);
            return shooter == null ? original : effects.EffectsFor(shooter.Member);
        }

        // Both work order scripts evaluate constraints BEFORE checking the shooter.
        // Substitute the actor-specific player reads, keeping native comparisons, area
        // hierarchy, unique-event bookkeeping and reset conditions intact. Use
        // this invocation's arguments so nested events cannot inherit a shooter.
        private static IEnumerable<CodeInstruction> ActorFilters(IEnumerable<CodeInstruction> code)
        {
            var health = AccessTools.PropertyGetter(typeof(Player), nameof(Player.CurrentHealth));
            var head = AccessTools.PropertyGetter(typeof(Player), nameof(Player.Head));
            var position = AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position));
            var status = AccessTools.PropertyGetter(typeof(Player), nameof(Player.StatusEffects));
            var hand = AccessTools.Method(typeof(EventTracker),"CheckHandForInteractable");
            int hands = 0;
            bool afterHead = false, foundHealth = false, foundPosition = false, foundStatus = false;
            foreach (var op in code)
            {
                if (op.Calls(hand))
                {
                    var kind = new CodeInstruction(OpCodes.Ldarg_1);
                    kind.labels.AddRange(op.labels);
                    op.labels.Clear();
                    yield return kind;
                    yield return new CodeInstruction(OpCodes.Ldarg_S,(byte)5);
                    op.opcode = OpCodes.Call;
                    op.operand = AccessTools.Method(typeof(OrderCredit),nameof(ActorHand));
                    hands++;
                }
                yield return op;
                bool readHealth = op.Calls(health);
                bool readPosition = afterHead && op.Calls(position);
                afterHead = op.Calls(head);
                bool readStatus = op.Calls(status);
                if (!readHealth && !readPosition && !readStatus) continue;
                foundStatus |= readStatus;
                foundHealth |= readHealth;
                foundPosition |= readPosition;
                yield return new CodeInstruction(OpCodes.Ldarg_1); // eventType
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)5); // additionalData
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(OrderCredit),
                    readHealth ? nameof(ActorHealth) : readStatus ? nameof(ActorEffects) : nameof(ActorPosition)));
            }
            if (!foundHealth || !foundPosition || !foundStatus || hands != 2)
                throw new InvalidOperationException("Unrecognized work order health, status or area filter.");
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

        // The same pair for loot that a guest walked out with.
        internal static void CarriedOut(ulong player, ItemDef item)
        {
            object[] payload = { item };
            TrackGuest(player,EventTracker.EventType.FacilityItemExtractedViaTube, Singleton<Facility>.I, payload);
            TrackGuest(player,EventTracker.EventType.FacilityItemExtracted, Singleton<Facility>.I, payload);
        }

        // Match Facility.ExtractLoot's pair of events for each saved object.
        // Do not call ExtractLoot itself: that would also credit the host stash.
        internal static void Extracted(ulong player,CompoundObjectState saved)
        {
            var facility = Singleton<Facility>.I;
            foreach (var part in saved.Objects)
            {
                ItemDef item = part.ItemDef.GetAsset<ItemDef>();
                if (!item) continue;
                object[] payload = { item };
                TrackGuest(player,EventTracker.EventType.FacilityItemExtractedViaTube, facility, payload);
                TrackGuest(player,EventTracker.EventType.FacilityItemExtracted, facility, payload);
            }
        }

        public void Dispose()
        {
            squad = null;
            effects = null;
            hooks.UnpatchSelf();
        }
    }
}
