using System;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;
using Take = Footlong.SosigBehaviorTakeItemFromPlayer;

namespace RetubedCoop
{
    internal sealed partial class OrderDeliveries
    {
        private readonly bool testing;
        private bool done, taken, tucked, rejected;
        private long holdAt;
        private uint redrawn, secondItem;
        private bool releaseGrip;
        private uint testId;
        private long began, handoff;
        private SosigNPCConversationRuntime target;
        private OrderCreditTrial objective;
        private Take behavior;
        private Interactable testItem;
        internal bool RewardTrial { get; }
        internal bool Paid => RewardTrial && done;
        internal bool Ready => !testing || (!RewardTrial && !ThreatTrial && done);

        internal PoseFrame Reach(PoseFrame frame)
        {
            if (ThreatTwo) return ReachTwo(frame);
            if (releaseGrip)
            {
                releaseGrip = false;
                return shared.Request(frame,false,false);
            }
            if (!testing || !target || done || redrawn == 0) return frame;
            var state = shared.States().FirstOrDefault(s => s.Id == redrawn);
            if (state.Id == 0) return frame;
            var p = target.npc.Sosig.body.HeadLink.transform.position + Vector3.forward*1.1f;
            if (state.Owner == session.LocalId && testId == 0)
            {
                testId = state.Id;
                holdAt = clock.ElapsedMilliseconds;
            }
            var head = new TrackedPose(p.x,p.y,p.z,0,1,0,0);
            float distance = testId == 0 || clock.ElapsedMilliseconds-holdAt < 1800 ? .1f : .6f;
            var hand = new TrackedPose(p.x,p.y-.2f,p.z-distance,0,1,0,0);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,head,hand),false,true);
        }

        internal void Test(long now,uint itemId,CampaignStorage storage,CampaignOrders orders)
        {
            if (!testing || done) return;
            if (ThreatTwo) { TestTwo(now,storage,orders); return; }
            if (ThreatTrial) { TestThreat(now,storage,orders); return; }
            if (RewardTrial)
            {
                if (secondItem == 0)
                    secondItem = shared.States().FirstOrDefault(s => s.Id != 0 && s.Id != itemId &&
                        shared.Catalog[s.Content].name == "MetalContainer_Small").Id;
                if (round == 1) itemId = secondItem;
            }
            redrawn = itemId;
            if (began == 0) began = now;
            if (now-began > (RewardTrial ? 55000 : 18000)) throw new InvalidOperationException($"NPC handoff timed out item={testId} taken={taken}.");
            if (!target)
            {
                target = Object.FindObjectsByType<SosigNPCConversationRuntime>(FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.npc && c.npc.Alive && c.npc.identity.GetAsset().Name == "Fore Meat");
                if (!target) return;
            }
            if (session.HostEndpoint != null)
            {
                if (testId != 0 && shared.Retired(testId) && !shared.States().Any(s => s.Id == testId))
                {
                    Debug.Log($"[Delivery] PASS guest retired shared offer {testId}");
                    if (RewardTrial && round == 0)
                    {
                        if (secondItem == 0 || secondItem == testId) throw new InvalidOperationException("Missing second delivery fixture.");
                        round++;
                        testId = 0;
                        releaseGrip = true;
                    }
                    else done = true;
                }
                return;
            }
            if (RewardTrial && listed != null) { VerifyPayout(storage,orders,now); return; }
            if (!behavior)
            {
                var s = shared.States().FirstOrDefault(o => o.Id == itemId);
                if (s.Id == 0) return;
                testItem = shared.FindBody(itemId);
                if (!testItem) return;
                if (s.Owner == 0)
                {
                    // Present the loose fixture by the NPC before the guest grips it.
                    var point = target.npc.Sosig.body.HeadLink.transform.position + Vector3.forward - Vector3.up*.2f;
                    testItem.Rigidbody.position += point-testItem.transform.position;
                    testItem.Rigidbody.linearVelocity = Vector3.zero;
                    return;
                }
                if (s.Owner == session.LocalId || s.Hand != Side.Right) return;
                testId = s.Id;
                if (RewardTrial)
                {
                    if (now-began >= 5000) StartPayout(storage,orders);
                    return;
                }
                objective = new OrderCreditTrial();
                behavior = ScriptableObject.CreateInstance<Take>();
                behavior.brain = target.npc.Sosig.brain;
                behavior.shouldTakeItem = objective.Delivery(target.npc.Sosig.identity,
                    testItem.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset());
            }
            if (!taken)
            {
                var frame = session.Tracks.Values.First().Latest;
                var head = new Vector3(frame.Head.X,frame.Head.Y,frame.Head.Z);
                if ((head-target.npc.Sosig.body.HeadLink.transform.position).sqrMagnitude < 2f &&
                    Mathf.Abs(frame.Head.Z-frame.RightHand.Z) < .2f && frame.RightGrip.Id == testId)
                {
                    if (behavior.PriorityTick(0) >= 0) throw new InvalidOperationException("Tucked hand accepted.");
                    tucked = true;
                    return;
                }
                if (behavior.PriorityTick(0) < 0) return;
                if (!rejected)
                {
                    if (!tucked) throw new InvalidOperationException("Missing tucked hand sample.");
                    objective.RejectDelivery(behavior);
                    rejected = true;
                    Debug.Log("[Delivery] PASS rejected tucked hand, locked objective and wrong item.");
                    return;
                }
                if (objective.Delivered || !shared.FindBody(testId)) throw new InvalidOperationException("Priority probe consumed item.");
                behavior.OnStart();
                behavior.Tick(0);
                if (!objective.Delivered || shared.FindBody(testId))
                    throw new InvalidOperationException("Guest handoff did not retire the item and advance the objective.");
                taken = true;
                handoff = now;
                return;
            }
            behavior.Tick(.6f);
            if (testItem || now-handoff < 1200) return;
            if (!objective.Delivered || shared.FindBody(testId)) throw new InvalidOperationException("Repeated handoff.");
            done = true;
            Debug.Log($"[Delivery] PASS host credited guest and NPC consumed shared offer {testId}");
        }

        private void EndTrial()
        {
            if (RewardTrial && Singleton<EventTracker>.I) Singleton<EventTracker>.I.OnEventTracked.RemoveListener(ObserveGive);
            if (ThreatTwo && Singleton<EventTracker>.I) Singleton<EventTracker>.I.OnEventTracked.RemoveListener(ObserveTwo);
            if (ThreatTrial && Singleton<EventTracker>.I) Singleton<EventTracker>.I.OnEventTracked.RemoveListener(ObserveThreat);
            objective?.Dispose();
            if (behavior) Object.Destroy(behavior);
        }
    }
}
