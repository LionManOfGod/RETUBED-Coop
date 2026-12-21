using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Footlong;
using Footlong.Content;
using Footlong.ProcGen;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        private sealed class Payout
        {
            public Guid Host;
            public Guid[] Guests;
            public string Receipt;
            public int Money, Meat, Metal, Mustard, Experience;
            public string[] Items;

            internal void Apply(CampaignAccount account) =>
                account.Reward(Receipt, Money, Meat, Metal, Mustard, Experience, Items);
        }

        private string PendingReward => Path.Combine(slot, "work-order.pending");

        // Replay a partially committed squad payout before opening any live wallets.
        private void RecoverReward()
        {
            if (!File.Exists(PendingReward)) return;
            var payout = JsonConvert.DeserializeObject<Payout>(File.ReadAllText(PendingReward));
            payout.Apply(new CampaignAccount(Path.Combine(slot, "host"), payout.Host));
            foreach (var owner in payout.Guests)
                payout.Apply(new CampaignAccount(Path.Combine(slot, "guests"), owner));
            File.Delete(PendingReward);
        }

        private static string SerializeLoot(LootItem loot)
        {
            var root = LootSpawning.SpawnLootItem(loot, Vector3.zero, Quaternion.identity);
            if (!root) throw new InvalidDataException("Work order loot failed to spawn.");
            try
            {
                var state = ObjectSerialization.SaveObjectState(root);
                if (state == null || state.Objects.Count == 0) throw new InvalidDataException("Empty work order loot.");
                return JsonConvert.SerializeObject(state, SaveManager.GetJsonSettings());
            }
            finally { UnityEngine.Object.Destroy(root); }
        }

        internal void TrialReward(CombatItems items, CampaignOrders orders)
        {
            if (!trial) throw new InvalidOperationException("Disposable campaign required.");
            var manager = Singleton<WorkOrderManager>.I;
            var source = manager.runningWorkOrders.First(o => !o.isProcGen && !string.IsNullOrEmpty(o.woRef.RefId));
            var data = new WorkOrderDefinition.WorkOrderData {
                workOrderName = "Squad payout trial", woRef = source.woRef, showToastOnCompletion = false,
                reward = new WorkOrderDefinition.WorkOrderReward {
                    money = 13, meat = 3, metal = 4, mustard = 5, experienceReward = 7
                }
            };
            data.reward.rewardItemdefs.Add((ExternalReference<ItemDef>)items.TrialItem("extref://footlong.base/MetalContainer_Small").RefId);
            var before = session.RewardGuests().Prepend(session.LocalId).ToDictionary(id => id, id =>
                new CampaignAccount(Folder(id), owners[id]));
            if (before.Count != 2) throw new InvalidOperationException("Missing reward participant.");
            int solo = EconomyManager.CurrentMoney;
            TrialGeneratedRewards(orders, before);
            manager.CompleteWorkOrder(data);
            manager.CompleteWorkOrder(data);
            if (solo != EconomyManager.CurrentMoney) throw new InvalidOperationException("Duplicate native payout.");
            string last = null;
            foreach (var id in session.RewardGuests().Prepend(session.LocalId))
            {
                var reopened = new CampaignAccount(Folder(id), owners[id]);
                var prior = before[id];
                if (reopened.Stash.Count != prior.Stash.Count + 1 || reopened.Experience != prior.Experience + 11 ||
                    reopened.Meat != prior.Meat + 3 || reopened.Metal != prior.Metal + 4 ||
                    reopened.Mustard != prior.Mustard + 5 || reopened.Balance != prior.Balance + 23 ||
                    (last != null && last != reopened.Stash.Last()))
                    throw new InvalidDataException("Work order reward mismatch on disk.");
                last = reopened.Stash.Last();
            }
            Debug.Log("[Orders] PASS identical reward loot, XP, resources and money after duplicate completion.");
        }

        internal void Award(string receipt, WorkOrderDefinition.WorkOrderReward reward, List<LootItem> loot)
        {
            if (File.Exists(PendingReward)) throw new InvalidOperationException("Unfinished work order payout.");
            if (accounts[session.LocalId].Paid(receipt)) return;
            var guests = session.RewardGuests().ToArray();
            var payout = new Payout {
                Receipt = receipt, Host = owners[session.LocalId], Guests = guests.Select(id => owners[id]).ToArray(),
                Money = reward.money, Meat = reward.meat, Metal = reward.metal, Mustard = reward.mustard,
                Experience = reward.experienceReward, Items = loot.Select(SerializeLoot).ToArray()
            };
            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(payout));
            using (var stream = new FileStream(PendingReward + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            File.Move(PendingReward + ".new", PendingReward);
            foreach (var id in guests.Prepend(session.LocalId))
            {
                payout.Apply(accounts[id]);
                wallets.Refresh(id);
                session.RefreshStash(id);
            }
            File.Delete(PendingReward);
            session.PublishBalances(wallets);
            Debug.Log($"[Orders] Full payout players={1+guests.Length} items={payout.Items.Length} money={payout.Money} XP={payout.Experience}");
        }
    }
}
