using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;
using Event = Footlong.EventTracker.EventType;

namespace RetubedCoop
{
    internal sealed partial class OrderDeliveries
    {
        private Data scriptOrder, listed, previousScript, previousListed;
        private int round;
        private string receipt;
        private int credited;
        private CampaignAccount[] prior;

        private void ObserveGive(Event kind,object source,object[] data)
        {
            if (kind != Event.Give) return;
            if (OrderCredit.Actor(kind,data) == null || ++credited != 1)
                throw new InvalidOperationException("Expected exactly one guest delivery.");
            Debug.Log("[Delivery] Native NPC took guest item.");
        }

        private void StartPayout(CampaignStorage storage,CampaignOrders orders)
        {
            prior = storage.DeliveryAccounts();
            var npc = target.npc.Sosig.identity;
            var item = testItem.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset();
            var generator = Singleton<ProcGenWorkOrderManager>.I;
            var template = generator.assignments.GetAsset().assignments.First(a => a.identity == npc)
                .group.entries.First(t => t && t.minLevel <= 10000 && (t.maxLevel == -1 || t.maxLevel >= 10000));
            var data = generator.CreateRandomWorkOrderForNPC(npc,10000,false,template);
            if (data == null) throw new InvalidOperationException("Missing procedural delivery template.");
            data.objectives.Clear();
            data.objectives.Add(new WorkOrderDefinition.WorkOrderObjective {
                id=0, objectiveAction=Event.Give, objectiveName="Give", assignedNPC=npc,
                assosciatedWorkOrderData=data, isProcGen=true, isAlwaysUnlocked=true, isUnlocked=true,
                useProgress=true, completeProgress=1, constraints=new List<EventFilter> {
                    new EventFilter { objectType=EventFilter.ObjectType.SosigIdentity, preposition=EventFilter.Preposition.Is, sosigIdentity=npc },
                    new EventFilter { objectType=EventFilter.ObjectType.Object, preposition=EventFilter.Preposition.Is, itemDef=item }
                }
            });
            data.showToastOnCompletion = false;
            data.reward = new WorkOrderDefinition.WorkOrderReward {
                money=13, meat=3, metal=4, mustard=5, experienceReward=7
            };
            data.reward.rewardItemdefs.Add((ExternalReference<ItemDef>)item.RefId);
            scriptOrder = data;
            listed = Singleton<WorkOrderManager>.I.CreateWorkOrder(data);
            if (listed == null || ReferenceEquals(listed,data)) throw new InvalidOperationException("Expected a separate listed order.");
            var nextReceipt = orders.PreparePayout(listed);
            if (round == 1)
            {
                if (previousScript.procGenTemplate != data.procGenTemplate || nextReceipt == receipt)
                    throw new InvalidOperationException("Expected a new receipt on the same template.");
                var manager = Singleton<WorkOrderManager>.I;
                manager.CompleteWorkOrder(previousListed);
                manager.CompleteWorkOrder(previousScript);
                if (!manager.runningWorkOrders.Contains(listed) || listed.isCompleted || data.isCompleted ||
                    orders.PreparePayout(listed) != nextReceipt)
                    throw new InvalidOperationException("Old callback closed the new delivery.");
                Debug.Log("[Delivery] PASS prior completion preserved the next assignment.");
            }
            receipt = nextReceipt;
            Singleton<EventTracker>.I.OnEventTracked.AddListener(ObserveGive);
            Debug.Log("[Delivery] Waiting for native NPC and work order scheduler.");
        }

        private void VerifyPayout(CampaignStorage storage,CampaignOrders orders,long now)
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (credited != 1 || testItem || manager.runningWorkOrders.Contains(listed)) return;
            if (handoff == 0) handoff = now;
            if (now-handoff < 1000) return;
            if (!listed.isCompleted || !scriptOrder.isCompleted || scriptOrder.objectives[0].progress != 1 ||
                listed.objectives[0].progress != 1 || !listed.objectives[0].isCompleted ||
                !scriptOrder.objectives[0].isCompleted ||
                shared.FindBody(testId)) throw new InvalidOperationException("Incomplete native delivery.");
            var template = Utils.RefId(listed.procGenTemplate).RefId;
            if (manager.SaveData.TransientWorkOrdersProcTemplate.Any(a => a.template.RefId == template))
                throw new InvalidOperationException("Completed delivery still active.");
            // Replay both callback sources only after the native scheduler paid.
            CheckAccounts(storage);
            manager.CompleteWorkOrder(scriptOrder);
            manager.CompleteWorkOrder(listed);
            CheckAccounts(storage);
            orders.Save(0,true);
            Debug.Log($"[Delivery] PASS native delivery paid both accounts once for shared offer {testId}");
            Singleton<EventTracker>.I.OnEventTracked.RemoveListener(ObserveGive);
            if (round == 0)
            {
                if (secondItem == 0 || secondItem == testId) throw new InvalidOperationException("Missing second host fixture.");
                previousListed = listed;
                previousScript = scriptOrder;
                listed = scriptOrder = null;
                credited = 0;
                testId = 0;
                handoff = 0;
                round++;
            }
            else done = true;
        }

        private void CheckAccounts(CampaignStorage storage)
        {
            var after = storage.DeliveryAccounts();
            for (int i=0;i<2;i++)
            {
                var a = prior[i];
                var b = after[i];
                // The timed tutorial may finish during either handoff.
                const string tutorial = "extref://footlong.base/wo_001_confirmdigitcount";
                int tutorialXp = !a.Paid(tutorial) && b.Paid(tutorial) ? 25 : 0;
                if (a.Owner != b.Owner || a.Paid(receipt) || !b.Paid(receipt) || b.Balance != a.Balance+13 ||
                    b.Experience != a.Experience+7+tutorialXp || b.Meat != a.Meat+3 || b.Metal != a.Metal+4 ||
                    b.Mustard != a.Mustard+5 || b.Stash.Count != a.Stash.Count+1 ||
                    b.Stash.Last() != after[0].Stash.Last())
                    throw new InvalidOperationException($"Delivery payout mismatch account={i} money={b.Balance-a.Balance} xp={b.Experience-a.Experience} stash={b.Stash.Count-a.Stash.Count}");
            }
        }
    }

    internal sealed partial class CampaignStorage
    {
        internal CampaignAccount[] DeliveryAccounts()
        {
            if (!trial) throw new InvalidOperationException("Expected disposable accounts.");
            return new[] { session.LocalId,session.RewardGuests().Single() }
                .Select(id => new CampaignAccount(Folder(id),owners[id])).ToArray();
        }
    }
}
