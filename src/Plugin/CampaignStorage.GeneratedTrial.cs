using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        private static Data StartTrialAssignment(Action<WorkOrderProcTemplate> configure = null)
        {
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
                             orderby t.objectives.Sum(g => (g.constraintGroups?.Count ?? 0) + (g.resetConditionGroups?.Count ?? 0)) descending
                             select new { npc = entry.identity, template = t }).First();
            configure?.Invoke(candidate.template);
            return generator.CreateRandomWorkOrderForNPC(candidate.npc, 10000, true, candidate.template)
                ?? throw new InvalidOperationException("Generated assignment failed to start.");
        }

        private static void PayTrial(CombatItems items,Data order)
        {
            order.showToastOnCompletion = false;
            order.reward = new WorkOrderDefinition.WorkOrderReward {
                money = 5, experienceReward = 2, meat = 3, metal = 4, mustard = 1
            };
            order.reward.rewardItemdefs.Add((ExternalReference<ItemDef>)items.TrialItem("extref://footlong.base/MetalContainer_Small").RefId);
            Singleton<WorkOrderManager>.I.CompleteWorkOrder(order);
        }

        private string parkedTemplate;

        internal void StartParkedAssignment()
        {
            if (!trial || parkedTemplate != null) throw new InvalidOperationException("Expected a fresh disposable Hub.");
            parkedTemplate = Utils.RefId(StartTrialAssignment().procGenTemplate).RefId;
        }

        internal void PayParkedAssignment(CombatItems items)
        {
            if (!trial || parkedTemplate == null) throw new InvalidOperationException("Missing trial assignment.");
            var guest = session.RewardGuests().Single();
            if (!session.Parked(guest)) throw new InvalidOperationException("Guest is still connected.");
            var order = Singleton<WorkOrderManager>.I.runningWorkOrders.Single(o => o.procGenTemplate &&
                Utils.RefId(o.procGenTemplate).RefId == parkedTemplate);
            CampaignAccount Read(ulong id) => new CampaignAccount(Folder(id),owners[id]);
            var before = new[] { session.LocalId,guest }.ToDictionary(id => id,Read);
            PayTrial(items,order);
            PayTrial(items,order);
            string loot = null;
            foreach (var pair in before)
            {
                var prior = pair.Value;
                var account = Read(pair.Key);
                if (account.Balance != prior.Balance + 5 || account.Experience != prior.Experience + 2 ||
                    account.Meat != prior.Meat + 3 || account.Metal != prior.Metal + 4 ||
                    account.Mustard != prior.Mustard + 1 || account.Stash.Count != prior.Stash.Count + 1 ||
                    (loot != null && account.Stash.Last() != loot))
                    throw new InvalidDataException("Parked squad payment mismatch.");
                loot = account.Stash.Last();
            }
            var saved = Read(guest);
            Debug.Log($"[Orders] PASS parked reward cash={saved.Balance} xp={saved.Experience} meat={saved.Meat} metal={saved.Metal} mustard={saved.Mustard}");
        }

        private static void AdvanceTrial(Data order,int prior)
        {
            var step = order.objectives.First();
            var script = UnityEngine.Object.FindObjectsByType<ProcGenWorkOrderScript>(FindObjectsSortMode.None)
                .Single(s => s.workOrderData.procGenID == order.procGenID);
            var live = script.workOrderData.objectives.First();
            if (!live.useProgress || live.completeProgress <= 1 || live.progress != prior ||
                step.progress != prior || live.isCompleted || step.isCompleted)
                throw new InvalidDataException("Missing partial progress before contribution.");
            script.IncreaseProgress(live);
            if (live.progress != prior+1 || step.progress != prior+1)
                throw new InvalidDataException("Partial progress did not advance on both native task copies.");
            Debug.Log($"[Orders] PASS contribution {order}/{order.procGenID} {prior}->{live.progress}/{live.completeProgress}");
        }

        private FileStream blockedReward;

        private static string TrialConditions(Data order)
        {
            var fields = new List<int> { order.procGenID };
            foreach (var step in order.objectives)
            {
                var goal = order.procGenTemplate.objectives[step.id];
                fields.Add(step.completeProgress);
                fields.Add(goal.constraintGroups?.FindIndex(g => ReferenceEquals(g.constraints,step.constraints)) ?? -1);
                fields.Add(goal.resetConditionGroups?.FindIndex(g => ReferenceEquals(g.resetConditions,step.resetConditions)) ?? -1);
            }
            return string.Join(",",fields);
        }

        // In disposable profiles, fail the real guest account write after the host
        // has committed. Only the normal campaign files survive into the next run.
        internal void TrialInterruptedReward(CombatItems items, CampaignOrders orders, bool recover)
        {
            if (!trial) throw new InvalidOperationException("Disposable campaign required.");
            var manager = Singleton<WorkOrderManager>.I;
            var host = session.LocalId;
            var guest = session.RewardGuests().Single();
            var evidence = Path.Combine(slot,"trial-assignment.txt");
            CampaignAccount Read(ulong id) => new CampaignAccount(Folder(id),owners[id]);
            int initialHostXp = recover ? int.Parse(File.ReadAllLines(evidence)[2]) : Read(host).Experience;
            CampaignAccount Check(ulong id,int count,string receipt)
            {
                var account = Read(id);
                if (account.Balance != 5*count || account.Experience != (id == host ? initialHostXp : 0) + 2*count ||
                    account.Meat != 3*count || account.Metal != 4*count || account.Mustard != count ||
                    account.Stash.Count != count || account.Paid(receipt) != (count > 0))
                    throw new InvalidDataException("Interrupted payout mismatch for " + (id == host ? "host" : "guest"));
                return account;
            }
            if (!recover)
            {
                var first = StartTrialAssignment();
                AdvanceTrial(first,0);
                string template = Utils.RefId(first.procGenTemplate).RefId;
                string pending = Path.Combine(Folder(guest),owners[guest].ToString("N") + ".account.new");
                blockedReward = new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                bool blockJournal = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BLOCK_JOURNAL") == "1";
                using var locked = blockJournal ? new FileStream(PendingReward + ".new",FileMode.CreateNew,
                    FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose) : null;
                PayTrial(items,first);
                string record = blockJournal ? Directory.GetFiles(Folder(host),"work-order-*.pending").Single() : PendingReward;
                if (File.Exists(record) && !journal.HasUnsaved)
                {
                    var payout = Newtonsoft.Json.JsonConvert.DeserializeObject<Payout>(File.ReadAllText(record));
                    if (payout.Host != owners[host] || payout.Guests.Single() != owners[guest] ||
                        !payout.Receipt.StartsWith("generated/",StringComparison.Ordinal) ||
                        Check(host,1,payout.Receipt).Stash.Single() != payout.Items.Single())
                        throw new InvalidDataException("Incorrect pending squad reward.");
                    Check(guest,0,payout.Receipt);
                    File.WriteAllLines(evidence,new[] { template,payout.Receipt,initialHostXp.ToString(),TrialConditions(first),"partial" });
                    Debug.Log("[Orders] PASS host paid and guest write interrupted.");
                    return;
                }
                throw new InvalidOperationException("Expected a blocked guest account.");
            }

            var saved = File.ReadAllLines(evidence);
            var replay = manager.runningWorkOrders.Single(o => o.procGenTemplate &&
                Utils.RefId(o.procGenTemplate).RefId == saved[0]);
            if (saved.Length > 3)
            {
                if (saved[3] != TrialConditions(replay))
                    throw new InvalidDataException("Task conditions changed across process restart.");
                Debug.Log("[Orders] PASS original task ID, counts and filter indexes after restart.");
            }
            if (journal.Count != 0 || orders.PreparePayout(replay) != saved[1])
                throw new InvalidDataException("Generated assignment receipt changed on restart.");
            void Verify(int count)
            {
                if (!Check(host,count,saved[1]).Stash.SequenceEqual(Check(guest,count,saved[1]).Stash))
                    throw new InvalidDataException("Different squad loot after recovery.");
            }
            Verify(1);
            if (saved.Length > 4 && saved[4] == "partial") AdvanceTrial(replay,1);
            var npc = replay.assignedNPC;
            var templateAgain = replay.procGenTemplate;
            PayTrial(items,replay);
            Verify(1);
            var repeat = Singleton<ProcGenWorkOrderManager>.I.CreateRandomWorkOrderForNPC(npc,10000,true,templateAgain);
            PayTrial(items,repeat);
            Verify(2);
            Debug.Log("[Orders] PASS restart recovered one payout and paid the next assignment once.");
        }

        private void TrialGeneratedRewards(CampaignOrders orders, Dictionary<ulong, CampaignAccount> before)
        {
            if (!trial) throw new InvalidOperationException("Disposable campaign required.");
            var manager = Singleton<WorkOrderManager>.I;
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

            using var sequence = new SequenceTrial();
            var first = StartTrialAssignment(sequence.Configure);
            sequence.Exercise(first,false);
            Complete(first, 5);
            // PreparePayout saved the still-active assignment just before paying.
            // Simulate losing the subsequent removal while retaining both balances.
            orders.Open(null, false);
            var replay = manager.runningWorkOrders.Single(o => o.procGenTemplate == first.procGenTemplate);
            if (ReferenceEquals(first, replay)) throw new InvalidOperationException("Expected a fresh native instance.");
            if (first.procGenID != replay.procGenID || first.objectives.Count != replay.objectives.Count ||
                first.objectives.Where((step,i) => step.completeProgress != replay.objectives[i].completeProgress ||
                    !ReferenceEquals(step.constraints,replay.objectives[i].constraints) ||
                    !ReferenceEquals(step.resetConditions,replay.objectives[i].resetConditions)).Any())
                throw new InvalidDataException("Reload changed procedural task conditions.");
            int groups = first.procGenTemplate.objectives.Sum(g => (g.constraintGroups?.Count ?? 0) + (g.resetConditionGroups?.Count ?? 0));
            if (groups == 0) throw new InvalidOperationException("No procedural filters exercised.");
            Debug.Log($"[Orders] PASS restored procedural ID, counts and filters across {groups} candidate groups.");
            sequence.Exercise(replay,true);
            Complete(replay, 5);
            var repeat = Singleton<ProcGenWorkOrderManager>.I.CreateRandomWorkOrderForNPC(first.assignedNPC,10000,true,first.procGenTemplate);
            sequence.Exercise(repeat,false);
            Complete(repeat, 10);
            Complete(repeat, 10);
            orders.Save(0, true);
            Debug.Log("[Orders] PASS generated assignment replay and same-template repeat paid exactly twice.");
        }
    }
}
