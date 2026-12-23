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
        private string trialOwner, trialStory;
        private bool storyTrial;
        private OrderCard trialPreview;

        private void BindAssignments()
        {
            var mode = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ASSIGNMENT");
            storyTrial = trial && mode == "story";
            assignmentTrial = storyTrial || (trial && mode == "1");
            hooks = new Harmony("lionmanofgod.coop.assignments");
            hooks.Patch(AccessTools.Method(typeof(Node),nameof(Node.Evaluate)),
                prefix:new HarmonyMethod(typeof(OrderGreetings),nameof(Choose)));
            hooks.Patch(AccessTools.Method(typeof(Conversation),"TryGetNextAvailableWorkOrder"),
                prefix:new HarmonyMethod(typeof(OrderGreetings),nameof(Preview)));
            room = this;
            if (session.HostEndpoint == null)
            {
                session.GuestAssignment = Assign;
                return;
            }
            hooks.Patch(AccessTools.Method(typeof(Conversation),"TryGetNextAvailableStoryWorkOrder"),
                prefix:new HarmonyMethod(typeof(OrderGreetings),nameof(GuestStory)));
            guestRelay = this;
            session.AssignmentResult = Decision;
        }

        // The guest must not create a second assignment in its local manager.
        // Resume the dialogue only when the host confirms the choice.
        private static bool Choose(Node __instance,Conversation __1,ref Awaitable<string> __result)
        {
            var relay = room;
            if (relay == null) return true;
            if (relay.session.HostEndpoint == null)
            {
                if (__instance.source != Node.Source.Data || __instance.data?.isProcGen != true) return true;
                var resultHost = new AwaitableCompletionSource<string>();
                __result = resultHost.Awaitable;
                var started = relay.StartGenerated(__1,relay.Token(__instance.data));
                resultHost.SetResult(started == null ? string.Empty : __instance.nextNodeID);
                return false;
            }
            var result = new AwaitableCompletionSource<string>();
            __result = result.Awaitable;
            var data = __instance.source == Node.Source.Asset ?
                __instance.definition.GetAsset()?.workOrderData : __instance.data;
            if (data == null)
            {
                result.SetResult(__instance.nextNodeID);
                return false;
            }
            string reference = data.isProcGen ? relay.Token(data) :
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

        // The disposable profile starts mid-tutorial. Omit tutorial rows in
        // a temporary matrix only while native code builds the NPC offers.
        private string laterStory;
        private void WithStoryOffers(Action discover)
        {
            if (!storyTrial || session.HostEndpoint != null) { discover(); return; }
            var table = Singleton<StoryWorkOrderManager>.I.workOrderMatrix;
            var original = table.Matrix;
            var matrix = (WorkOrderDefinition[,])original.Clone();
            int firstGroup = -1;
            for (int row=0;row<matrix.GetLength(0);row++)
            {
                var item = matrix[row,0];
                if (!item) continue;
                var group = item.workOrderData.group;
                if (group < 0) matrix[row,0] = null;
                else if (firstGroup < 0) firstGroup = group;
                else if (group > firstGroup) { laterStory = item.RefId.RefId; break; }
            }
            table.Matrix = matrix;
            try { discover(); }
            finally { table.Matrix = original; }
        }

        private static Data NextStory(Conversation c)
        {
            object[] args = { null };
            return (bool)AccessTools.Method(typeof(Conversation),"TryGetNextAvailableStoryWorkOrder").Invoke(c,args)
                ? args[0] as Data : null;
        }

        private static bool MatchesStory(Data offer, string reference) =>
            offer != null && !offer.isCompleted && offer.woRef.RefId == reference &&
            !Singleton<WorkOrderManager>.I.SaveData.CompletedWorkOrdersRefs.Contains(reference);

        private int Level => assignmentTrial && !storyTrial ? 10000 : ExperienceManager.GetCurrentLevel();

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
            if (assignmentTrial) Debug.Log($"[Orders] Checking guest assignment {reference} for {identity}");
            if (!targets.TryGetValue(player,out var actor) || !actor.Active ||
                !contacts.TryGetValue(player,out var c) || !Available(c) || c.npc.identity.RefId != identity ||
                !Offers(c) || !Near(c,frame.Head)) return false;
            contacts.Remove(player);
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || !manager.IsInitialized) return false;
            Data started;
            if (generated)
            {
                if (assignmentTrial)
                {
                    object[] args = { null };
                    if (!(bool)AccessTools.Method(typeof(Conversation),"TryGetNextAvailableWorkOrder").Invoke(c,args) ||
                        Token((Data)args[0]) != reference || StartGenerated(c,Guid.NewGuid().ToString("N")) != null)
                        throw new InvalidOperationException("Host and guest procedural offers disagree.");
                }
                started = StartGenerated(c,reference);
                if (assignmentTrial && started != null)
                {
                    if (StartGenerated(c,reference) != null) throw new InvalidOperationException("Offer reused.");
                    Debug.Log("[Orders] PASS host preview matched, unknown and consumed offers refused.");
                }
                if (started != null) reference = Utils.RefId(started.procGenTemplate).RefId;
            }
            else
            {
                if (!Singleton<StoryWorkOrderManager>.I) return false;
                WithStoryOffers(Singleton<StoryWorkOrderManager>.I.FillNPCQuests);
                var offer = NextStory(c);
                if (storyTrial)
                {
                    var locked = laterStory ?? throw new InvalidOperationException("No later story found.");
                    if (MatchesStory(offer,locked)) throw new InvalidOperationException("Locked story accepted.");
                    Debug.Log("[Orders] PASS rejected later story " + locked);
                }
                if (!MatchesStory(offer,reference)) return false;
                // CreateWorkOrder adds a copy even when unlocking an asset
                // auto-starts the original. Start the canonical story once.
                AccessTools.Method(typeof(WorkOrderManager),"UnlockWorkOrder")
                    .Invoke(manager,new object[] { offer.woRef, false });
                if (!manager.runningWorkOrders.Any(o => o.woRef.RefId == reference))
                    manager.StartWorkOrder(offer.woRef);
                started = manager.runningWorkOrders.FirstOrDefault(o => o.woRef.RefId == reference);
            }
            if (started == null) return false;
            if (assignmentTrial)
            {
                if (created || manager.runningWorkOrders.Count(o => generated ? o.procGenTemplate == started.procGenTemplate : o.woRef.RefId == reference) != 1)
                    throw new InvalidOperationException("Duplicate NPC assignment.");
                created = true;
                Debug.Log($"[Orders] PASS host accepted guest assignment {reference}");
            }
            return true;
        }

        private async void EvaluateTrial(Node node)
        {
            string next = await node.Evaluate(selected.npc.Sosig,selected,default);
            if (!acknowledged || next != node.nextNodeID) throw new InvalidOperationException("Guest assignment declined.");
        }

        private void TrialAssignment(long now)
        {
            if (!requested && now-began >= 1200)
            {
                requested = true;
                var identity = selected.npc.identity.GetAsset();
                trialStory = storyTrial ? NextStory(selected)?.woRef.RefId : null;
                var node = AccessTools.FieldRefAccess<Conversation,List<SosigNPCConversation>>("runtimeConversations")(selected)
                    .SelectMany(dialog => dialog.nodes).OfType<Node>()
                    .First(n => n.source == Node.Source.Data && n.data != null &&
                        (storyTrial ? n.data.woRef.RefId == trialStory : Token(n.data) != null));
                var offer = node.data;
                trialOwner = storyTrial ? offer.workOrderName : identity.Name;
                if (!storyTrial) trialPreview = CampaignWrist.Capture(offer);
                if (storyTrial)
                {
                    var local = AccessTools.FieldRefAccess<Conversation,List<ExternalReference<WorkOrderDefinition>>>("workOrders")(selected);
                    if (local == null || local.Count != 0 || node.data == offer.woRef.GetAsset().workOrderData)
                        throw new InvalidOperationException("Expected a detached host offer on a guest still in the tutorial.");
                    Debug.Log("[Orders] PASS guest saw host story despite empty local offers.");
                }
                EvaluateTrial(node);
                Debug.Log($"[Orders] Guest selected assignment {trialStory ?? Utils.RefId(offer.procGenTemplate).RefId}");
            }
            if (requested && !displayed && acknowledged && session.OrderBoard != null &&
                OrderCard.Unpack(session.OrderBoard)?.Any(o => storyTrial ? !o.Procedural && o.Title == trialOwner : o.Procedural && o.Owner == trialOwner) == true)
            {
                if (storyTrial && NextStory(selected)?.woRef.RefId == trialStory)
                    throw new InvalidOperationException("Guest still offered the accepted story.");
                if (!storyTrial)
                {
                    var accepted = OrderCard.Unpack(session.OrderBoard).Single(o => o.Procedural && o.Owner == trialOwner);
                    trialPreview.Unlocked = true;
                    var expected = OrderCard.Unpack(OrderCard.Pack(new[]{trialPreview}))[0];
                    if (generatedOffers.ContainsKey(selected.npc.identity.RefId) ||
                        !OrderCard.Pack(new[]{expected}).SequenceEqual(OrderCard.Pack(new[]{accepted})))
                        throw new InvalidOperationException("Guest preview differed from accepted assignment.");
                    Debug.Log("[Orders] PASS procedural dialogue preview matched the shared task and reward.");
                }
                displayed = true;
                if (Singleton<WorkOrderManager>.I.runningWorkOrders.Any(o => storyTrial ? o.woRef.RefId == trialStory : o.isProcGen && o.assignedNPC == selected.npc.identity.GetAsset()))
                    throw new InvalidOperationException("Unexpected local guest assignment.");
                Debug.Log("[Orders] PASS guest received shared NPC assignment without a local copy.");
            }
        }
    }
}
