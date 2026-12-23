using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Take = Footlong.SosigBehaviorTakeItemFromPlayer;
using Event = Footlong.EventTracker.EventType;

namespace RetubedCoop
{
    internal sealed partial class OrderDeliveries : IDisposable
    {
        private static OrderDeliveries current;
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.deliveries");
        private readonly SharedItems shared;
        private readonly PoseSession session;
        private readonly System.Diagnostics.Stopwatch clock;
        private delegate bool FindLocal(Take npc,out GameObject obj,out ItemDef item);
        private static readonly FindLocal Local = AccessTools.MethodDelegate<FindLocal>(
            AccessTools.Method(typeof(Take),"FindOfferedItem"));
        private bool dispatching;
        private (Take Npc, Interactable Body, ItemDef Item, ulong Owner) offer;

        internal OrderDeliveries(SharedItems shared,PoseSession session,System.Diagnostics.Stopwatch clock,string trial)
        {
            this.shared = shared;
            this.session = session;
            this.clock = clock;
            RewardTrial = trial == "reward";
            ThreatTwo = trial == "threat2";
            ThreatTrial = ThreatTwo || trial is "threat" or "threat-read";
            threatRead = trial == "threat-read";
            testing = RewardTrial || ThreatTrial || trial == "1";
            try
            {
                foreach (var method in new[] {nameof(Take.PriorityTick),nameof(Take.Tick)})
                    hooks.Patch(AccessTools.Method(typeof(Take),method),
                        transpiler:new HarmonyMethod(typeof(OrderDeliveries),nameof(Intercept)));
                current = this;
            }
            catch { Dispose(); throw; }
        }

        // Keep native AI scheduling, hand selection, animation and disposal.
        // Priority probes are read-only. Only Tick actually emits Give.
        private static IEnumerable<CodeInstruction> Intercept(IEnumerable<CodeInstruction> code,
            System.Reflection.MethodBase original)
        {
            var find = AccessTools.Method(typeof(Take),"FindOfferedItem");
            var track = AccessTools.Method(typeof(EventTracker),nameof(EventTracker.Track));
            int probes = 0, events = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(find))
                {
                    probes++;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(OrderDeliveries),nameof(Find));
                }
                if (instruction.Calls(track))
                {
                    events++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(OrderDeliveries),nameof(Track));
                }
                yield return instruction;
            }
            if (probes != 1 || events != (original.Name == nameof(Take.Tick) ? 1 : 0))
                throw new InvalidOperationException("Unexpected native NPC delivery behavior.");
        }

        private static bool Find(Take npc,out GameObject obj,out ItemDef item)
        {
            var room = current;
            if (room == null) return Local(npc,out obj,out item);
            room.offer = default;
            if (npc.brain && npc.brain.Body && HubNpc.SuppressedActor(npc.brain.Body.sosig))
            {
                obj = null;
                item = null;
                return false;
            }
            if (!(npc.shouldTakeItem?.Target is WorkOrderScript script) || npc.actionAfterTake != Take.ItemAction.Destroy)
                return Local(npc,out obj,out item);
            obj = null;
            item = null;
            if (room.dispatching || room.session.HostEndpoint != null || !script || !script.isRunning || !npc.brain) return false;
            if (Local(npc,out obj,out item))
            {
                room.offer = (npc,obj.GetComponent<Interactable>(),item,0);
                return true;
            }
            var body = npc.brain.Body;
            if (!body || !body.FullyInControl || !body.HeadLink) return false;
            var target = body.HeadLink.transform.position;
            var now = room.clock.ElapsedMilliseconds;
            foreach (var pair in room.session.Tracks)
            {
                var frame = pair.Value.Latest;
                if (room.Ask == null && frame.LeftGrip.Id == 0 && frame.RightGrip.Id == 0) continue;
                var p = frame.Head;
                var head = new Vector3(p.X,p.Y,p.Z);
                var forward = new Quaternion(p.Qx,p.Qy,p.Qz,p.Qw) * Vector3.forward;
                if ((head-target).sqrMagnitude > npc.range*npc.range ||
                    !GestureRecognition.Facing(head,forward,target) ||
                    Singleton<AIManager>.I.EnvironmentLineCast(head,target)) continue;
                foreach (var side in Sides)
                {
                    bool left = side == Side.Left;
                    var grip = left ? frame.LeftGrip : frame.RightGrip;
                    if (grip.Id == 0 && room.Ask == null) continue;
                    var hand = left ? frame.LeftHand : frame.RightHand;
                    var reach = head-new Vector3(hand.X,head.y,hand.Z);
                    if (reach.sqrMagnitude < .33f*.33f) continue;
                    if (grip.Id == 0)
                    {
                        room.Ask(pair.Key,side,given => npc && script && npc.shouldTakeItem(given) && Eligible(script,npc,given),now);
                        continue;
                    }
                    var candidate = room.shared.DeliveryItem(grip.Id,pair.Key,side,now);
                    if (!candidate || (candidate.transform.position-new Vector3(hand.X,hand.Y,hand.Z)).sqrMagnitude > .75f*.75f ||
                        !candidate.TryGetComponent<SerializableObjectRoot>(out var root) ||
                        (candidate.TryGetComponent<Bag>(out var bag) && bag.NumberOfItemsStored() > 0)) continue;
                    var def = root.ItemDef.GetAsset();
                    if (!def || !npc.shouldTakeItem(def) || !Eligible(script,npc,def)) continue;
                    room.shared.Stay(candidate,now+1500);
                    obj = candidate.gameObject;
                    item = def;
                    room.offer = (npc,candidate,item,pair.Key);
                    return true;
                }
            }
            return false;
        }

        // A guest holds the real item. The host has to borrow it first.
        internal Action<ulong,Side,Func<ItemDef,bool>,long> Ask;
        private static readonly Side[] Sides = {Side.Left,Side.Right};

        // Nonsequential story goals without prerequisites can be active even
        // though the game never sets their individual unlock bit. Require the
        // live canonical order and the native item + recipient filter pair.
        private static bool DirectStoryGive(WorkOrderScript script,WorkOrderDefinition.WorkOrderObjective goal)
        {
            var order = script.workOrderData;
            if (!(script is GenericWorkOrderScript) || !script.isRunning || !order.isUnlocked ||
                !order.isRunning || order.isCompleted || order.isSequential || order.isProcGen ||
                goal.hiddenUntilAvailable || goal.prerequisiteObjectiveID?.Count > 0 || goal.onlyCountUniqueEvents ||
                !ReferenceEquals(order.woRef.GetAsset()?.workOrderData,order) ||
                !ReferenceEquals(goal.assosciatedWorkOrderData,order) ||
                !Singleton<WorkOrderManager>.I || Singleton<WorkOrderManager>.I.runningWorkOrders?.Contains(order) != true ||
                !GiveFilters(goal.constraints,out var item,out var recipient)) return false;
            return recipient.sosigIdentity && recipient.sosigIdentity == goal.assignedNPC &&
                (item.itemDef || item._itemCategory != 0);
        }

        private static bool GiveFilters(List<EventFilter> filters,out EventFilter item,out EventFilter recipient)
        {
            item = recipient = default;
            if (filters?.Count != 2 || filters[0] == null || filters[1] == null) return false;
            bool first = filters[0].objectType == EventFilter.ObjectType.Object;
            item = filters[first ? 0 : 1];
            recipient = filters[first ? 1 : 0];
            return item.objectType == EventFilter.ObjectType.Object && item.preposition == EventFilter.Preposition.With &&
                recipient.objectType == EventFilter.ObjectType.SosigIdentity && recipient.preposition == EventFilter.Preposition.Is;
        }

        private object[] delivery;
        internal static bool RejectOtherDelivery(List<EventFilter> filters,object[] data)
        {
            // The native event can also see the other hand. A second hand
            // holding the requested object is not a second NPC handoff.
            if (current == null || data == null || !ReferenceEquals(current.delivery,data) ||
                !GiveFilters(filters,out var item,out var recipient)) return false;
            return data.Length != 2 || !ReferenceEquals(data[0],recipient.sosigIdentity) ||
                !(data[1] is ItemDef given) || !Singleton<EventTracker>.I.CheckItemdef(item,given);
        }

        private static bool Eligible(WorkOrderScript script,Take npc,ItemDef def)
        {
            foreach (var goal in script.workOrderData.objectives)
            {
                if (goal == null || goal.constraints == null || goal.objectiveAction != Event.Give || goal.isCompleted ||
                    (!goal.isUnlocked && !DirectStoryGive(script,goal)) ||
                    goal.assignedNPC != npc.brain.sosig.identity) continue;
                foreach (var filter in goal.constraints)
                    if (filter != null && filter.objectType == EventFilter.ObjectType.Object &&
                        Singleton<EventTracker>.I.CheckItemdef(filter,def)) return true;
            }
            return false;
        }

        private static void Track(EventTracker tracker,Event kind,object source,object[] data,Take npc)
        {
            var room = current;
            if (room != null && kind == Event.Give && room.offer.Npc == npc &&
                data.Length == 2 && ReferenceEquals(data[1],room.offer.Item))
            {
                var taken = room.offer;
                room.offer = default;
                // Native hand constraints need the grip through event dispatch.
                room.delivery = data;
                room.dispatching = true;
                try
                {
                    if (taken.Owner != 0) OrderCredit.TrackGuest(taken.Owner,kind,source,data);
                    else tracker.Track(kind,source,data);
                }
                finally
                {
                    room.delivery = null;
                    room.dispatching = false;
                    if (taken.Body) room.shared.ReleaseToNpc(taken.Body);
                }
                return;
            }
            tracker.Track(kind,source,data);
        }

        public void Dispose()
        {
            if (current == this) current = null;
            hooks.UnpatchSelf();
            EndTrial();
        }
    }

    internal sealed partial class SharedItems
    {
        internal Interactable DeliveryItem(uint id,ulong owner,Side side,long now)
        {
            var item = FindBody(id);
            if (!item || !bodies.TryGetValue(item,out var body) || body.Suspended ||
                body.Lease.Hand != side || CurrentHolder(item,now) != owner ||
                !CanStoreAssembly(item)) return null;
            return item;
        }

        // Remove the network copy and restore physics before the NPC takes
        // the original. The native take behavior owns its remaining lifetime.
        internal void ReleaseToNpc(Interactable item)
        {
            void Release(Interactable member)
            {
                if (!member || !bodies.TryGetValue(member,out var body)) return;
                NotifyConsumed(body.Lease.Id);
                Restore(member,body,false);
                bodies.Remove(member);
            }
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (group)
                foreach (var member in group.childBodies)
                    if (member && member.TryGetComponent<Interactable>(out var other)) Release(other);
            Release(item);
        }
    }
}
