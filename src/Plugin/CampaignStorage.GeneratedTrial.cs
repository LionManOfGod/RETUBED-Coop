using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        private void TrialGeneratedRewards(CampaignOrders orders, Dictionary<ulong, CampaignAccount> before)
        {
            if (!trial) throw new InvalidOperationException("Disposable campaign required.");
            var manager = Singleton<WorkOrderManager>.I;
            var generator = Singleton<ProcGenWorkOrderManager>.I;
            // ReloadWorkorders uses level 10000. Choose an eligible NPC and an
            // unused template so that this assignment can be regenerated there.
            var candidate = (from entry in generator.assignments.GetAsset().assignments
                             where entry.identity && entry.@group &&
                                !manager.runningWorkOrders.Any(o => o.isProcGen && o.assignedNPC == entry.identity)
                             from t in entry.@group.entries
                             where t && t.minLevel <= 10000 && (t.maxLevel == -1 || t.maxLevel >= 10000) &&
                                !manager.runningWorkOrders.Any(o => o.procGenTemplate == t)
                             select new { npc = entry.identity, template = t }).First();
            Data Start() => generator.CreateRandomWorkOrderForNPC(candidate.npc, 10000, true, candidate.template)
                ?? throw new InvalidOperationException("Generated assignment failed to start.");
            void Complete(Data order, int expectedMoney)
            {
                order.showToastOnCompletion = false;
                order.reward = new WorkOrderDefinition.WorkOrderReward { money = 5, experienceReward = 2 };
                manager.CompleteWorkOrder(order);
                foreach (var pair in before)
                {
                    var reopened = new CampaignAccount(Folder(pair.Key), owners[pair.Key]);
                    if (reopened.Balance != pair.Value.Balance + expectedMoney ||
                        reopened.Experience != pair.Value.Experience + (expectedMoney / 5) * 2)
                        throw new InvalidDataException("Generated assignment payout mismatch on disk.");
                }
            }

            var first = Start();
            Complete(first, 5);
            // PreparePayout saved the still-active assignment just before paying.
            // Simulate losing the subsequent removal while retaining both balances.
            orders.Open(null, false);
            var replay = manager.runningWorkOrders.Single(o => o.procGenTemplate == candidate.template);
            if (ReferenceEquals(first, replay)) throw new InvalidOperationException("Expected a fresh native instance.");
            Complete(replay, 5);
            var repeat = Start();
            Complete(repeat, 10);
            Complete(repeat, 10);
            orders.Save(0, true);
            Debug.Log("[Orders] PASS generated assignment replay and same-template repeat paid exactly twice.");
        }
    }
}
