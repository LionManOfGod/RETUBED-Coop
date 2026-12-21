using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Conversation = Footlong.SosigNPCConversationRuntime;
using Node = Footlong.SosigNPCConversation.AssignWorkOrderNode;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class OrderGreetings
    {
        private static readonly AccessTools.FieldRef<Conversation,bool> Offers =
            AccessTools.FieldRefAccess<Conversation,bool>("canGiveWorkOrders");
        private static readonly AccessTools.FieldRef<Conversation,bool> Generated =
            AccessTools.FieldRefAccess<Conversation,bool>("proceduralWorkOrders");
        private static OrderGreetings guestRelay;
        private readonly Dictionary<ulong,Conversation> contacts = new();
        private Harmony hooks;
        private Conversation contact;
        private AwaitableCompletionSource<string> deciding;
        private string nextNode;
        private bool assignmentTrial, created, requested, acknowledged, displayed;
        private string trialOwner;

        private void BindAssignments()
        {
            assignmentTrial = trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ASSIGNMENT") == "1";
            if (session.HostEndpoint == null)
            {
                session.GuestAssignment = Assign;
                return;
            }
            hooks = new Harmony("org.retubed.coop.assignments");
            hooks.Patch(AccessTools.Method(typeof(Node),nameof(Node.Evaluate)),
                prefix:new HarmonyMethod(typeof(OrderGreetings),nameof(Choose)));
            guestRelay = this;
            session.AssignmentResult = Decision;
        }

        // The guest must not create a second assignment in its local manager.
        // Resume the dialogue only when the host confirms the choice.
        private static bool Choose(Node __instance,Conversation __1,ref Awaitable<string> __result)
        {
            var relay = guestRelay;
            if (relay == null) return true;
            var result = new AwaitableCompletionSource<string>();
            __result = result.Awaitable;
            var data = __instance.source == Node.Source.Asset ?
                __instance.definition.GetAsset()?.workOrderData : __instance.data;
            if (data == null)
            {
                result.SetResult(__instance.nextNodeID);
                return false;
            }
            string reference = data.isProcGen && data.procGenTemplate ? Utils.RefId(data.procGenTemplate).RefId :
                __instance.source == Node.Source.Asset ? __instance.definition.RefId : data.woRef.RefId;
            if (relay.deciding != null || !Available(__1) || relay.contact != __1 ||
                !relay.session.AcceptAssignment(reference,data.isProcGen,relay.clock.ElapsedMilliseconds))
            {
                result.SetResult(string.Empty);
                return false;
            }
            relay.deciding = result;
            relay.nextNode = __instance.nextNodeID;
            relay.contact = null;
            return false;
        }

        private void Decision(bool accepted)
        {
            var result = deciding;
            deciding = null;
            if (result == null) return;
            acknowledged = accepted;
            if (!accepted) Debug.LogWarning("[Orders] Assignment was not confirmed. Check the shared wrist list.");
            result.SetResult(accepted ? nextNode : string.Empty);
        }

        private int Level => assignmentTrial ? 10000 : ExperienceManager.GetCurrentLevel();

        private IEnumerable<WorkOrderProcTemplate> Templates(Conversation c)
        {
            var identity = c.npc.identity.GetAsset();
            var generator = Singleton<ProcGenWorkOrderManager>.I;
            if (!identity || !generator || !Generated(c) || !Offers(c) || Level < 2) yield break;
            var active = Singleton<WorkOrderManager>.I.runningWorkOrders;
            if (active.Any(o => o.isProcGen && !o.isCompleted && o.assignedNPC == identity)) yield break;
            var group = generator.assignments.GetAsset().assignments.FirstOrDefault(a => a.identity == identity)?.group;
            if (!group) yield break;
            foreach (var t in group.entries)
                if (t && t.minLevel <= Level && (t.maxLevel == -1 || t.maxLevel >= Level) &&
                    !active.Any(o => o.procGenTemplate == t)) yield return t;
        }

        private bool Assign(ulong player,string identity,string reference,bool generated,PoseFrame frame)
        {
            if (!targets.TryGetValue(player,out var actor) || !actor.Active ||
                !contacts.TryGetValue(player,out var c) || !Available(c) || c.npc.identity.RefId != identity ||
                !Offers(c) || !Near(c,frame.Head)) return false;
            contacts.Remove(player);
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || !manager.IsInitialized) return false;
            Data started;
            if (generated)
            {
                var template = Templates(c).FirstOrDefault(t => Utils.RefId(t).RefId == reference);
                if (!template) return false;
                started = Singleton<ProcGenWorkOrderManager>.I.CreateRandomWorkOrderForNPC(
                    c.npc.identity.GetAsset(),Level,true,template);
            }
            else
            {
                Singleton<StoryWorkOrderManager>.I?.FillNPCQuests();
                object[] args = { null };
                if (!(bool)AccessTools.Method(typeof(Conversation),"TryGetNextAvailableStoryWorkOrder").Invoke(c,args) ||
                    !(args[0] is Data offer) || offer.woRef.RefId != reference || offer.isCompleted ||
                    manager.SaveData.CompletedWorkOrdersRefs.Contains(reference)) return false;
                started = manager.CreateWorkOrder(offer);
            }
            if (started == null) return false;
            if (assignmentTrial)
            {
                if (created || manager.runningWorkOrders.Count(o => o.procGenTemplate == started.procGenTemplate) != 1)
                    throw new InvalidOperationException("Duplicate NPC assignment.");
                created = true;
                Debug.Log($"[Orders] PASS host accepted guest assignment {reference}");
            }
            return true;
        }

        private async void EvaluateTrial(Node node)
        {
            string next = await node.Evaluate(selected.npc.Sosig,selected,default);
            if (next != "accepted") throw new InvalidOperationException("Guest assignment declined.");
        }

        private void TrialAssignment(long now)
        {
            if (!requested && now-began >= 650)
            {
                requested = true;
                var generator = Singleton<ProcGenWorkOrderManager>.I;
                var identity = selected.npc.identity.GetAsset();
                var offer = generator.CreateRandomWorkOrderForNPC(identity,Level,false,Templates(selected).First());
                if (offer == null) throw new InvalidOperationException("No procedural guest offer.");
                trialOwner = identity.Name;
                var node = new Node { source=Node.Source.Data, data=offer, nextNodeID="accepted" };
                EvaluateTrial(node);
                Debug.Log($"[Orders] Guest selected assignment {Utils.RefId(offer.procGenTemplate).RefId}");
            }
            if (requested && !displayed && acknowledged && session.OrderBoard != null &&
                OrderCard.Unpack(session.OrderBoard)?.Any(o => o.Procedural && o.Owner == trialOwner) == true)
            {
                displayed = true;
                if (Singleton<WorkOrderManager>.I.runningWorkOrders.Any(o => o.isProcGen && o.assignedNPC == selected.npc.identity.GetAsset()))
                    throw new InvalidOperationException("Unexpected local guest assignment.");
                Debug.Log("[Orders] PASS guest received shared NPC assignment without a local copy.");
            }
        }
    }
}
