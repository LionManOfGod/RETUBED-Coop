using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        private sealed class SameRecord : IEqualityComparer<string>
        {
            public bool Equals(string a, string b) => ReferenceEquals(a, b);
            public int GetHashCode(string value) => RuntimeHelpers.GetHashCode(value);
        }

        // Items a player stored on the panel stay there this visit for trading.
        // Everything else belongs in the owner's inventory.
        private readonly HashSet<string> kept = new HashSet<string>(new SameRecord());
        private readonly HashSet<string> refused = new HashSet<string>(new SameRecord());
        private readonly Dictionary<ulong, (OwnOutbox Box, string Record)> leaving = new();
        private long nextLocal;

        private void LinkCash(ulong player, CampaignAccount account)
        {
            if (session.JoiningCash is not { } cash) return;
            wallets.LinkCash(player, CashLink.Open(account, Folder(player), cash.Money, cash.Applied));
        }

        private string NextForSave(ulong player)
        {
            if (!accounts.TryGetValue(player, out var account) || session.HasOffer(player)) return null;
            foreach (var record in account.Stash)
            {
                if (kept.Contains(record) || refused.Contains(record)) continue;
                CompoundObjectState item = null;
                try { item = Load(record); }
                catch (JsonException) { }
                if (item != null && item.Objects.Count != 0 && item.GridSize != Vector2Int.zero) return record;
                refused.Add(record);
                Debug.LogWarning("[OwnSave] An item cannot fit an inventory page. It stays in the co-op stash.");
            }
            return null;
        }

        private (Guid Id, string Record)? StageForSave(ulong player)
        {
            var record = NextForSave(player);
            if (record == null) return null;
            if (!leaving.TryGetValue(player, out var slot)) slot.Box = new OwnOutbox(Folder(player), owners[player]);
            // Finish the delivery that a restart interrupted before starting another.
            if (slot.Record == null)
                record = accounts[player].Stash.FirstOrDefault(r => !kept.Contains(r) && slot.Box.Holds(r)) ?? record;
            slot.Record = record;
            leaving[player] = slot;
            return (slot.Box.Stage(record), record);
        }

        private void FinishForSave(ulong player, Guid id)
        {
            if (!leaving.TryGetValue(player, out var slot) || slot.Box.Id != id) return;
            var stash = accounts[player].Stash;
            for (int i = 0; i < stash.Count; i++)
                if (ReferenceEquals(stash[i], slot.Record)) { accounts[player].Remove(i); break; }
            slot.Box.Clear();
            slot.Record = null;
            leaving[player] = slot;
            session.RefreshStash(player);
            Debug.Log($"[OwnSave] Delivered item host={player == session.LocalId}");
        }

        private void StartDeliveries()
        {
            session.NextDelivery = player =>
            {
                try
                {
                    if (!wallets.CashTotal(player).HasValue || StageForSave(player) is not { } next) return null;
                    var data = OwnSaves.Pack(next.Record);
                    if (data.Length <= PoseSession.MaxDelivery) return (next.Id, data);
                    refused.Add(next.Record);
                }
                catch (IOException error) { Debug.LogWarning("[OwnSave] Delivery delayed. " + error.Message); }
                return null;
            };
            session.DeliveryStored = (player, id) =>
            {
                // The save keeps the receipt, so a failed debit here is retried.
                try { FinishForSave(player, id); }
                catch (IOException error) { Debug.LogWarning("[OwnSave] Delivery debit delayed. " + error.Message); }
            };
        }

        // The host's own items take the same path without the network.
        internal void DeliverLocal(long now)
        {
            if (!OwnSaves.Active || now < nextLocal || session.CampaignSeed.HasValue || session.Sandbox ||
                !Singleton<InventoryManager>.I || !wallets.CashTotal(session.LocalId).HasValue) return;
            nextLocal = now + 250;
            try
            {
                if (StageForSave(session.LocalId) is not { } next) return;
                if (OwnSaves.Store(next.Id, Load(next.Record))) FinishForSave(session.LocalId, next.Id);
            }
            catch (IOException error)
            {
                nextLocal = now + 5000;
                Debug.LogWarning("[OwnSave] Local delivery delayed. " + error.Message);
            }
        }

        // What a cheating host could report: a charge nobody made, then a windfall.
        internal void OwnSaveCheat(bool charge)
        {
            var guest = session.RewardGuests().Single();
            if (!(charge ? wallets.Withdraw(guest, 3, () => true) : wallets.Deposit(guest, uint.MaxValue - 5, 50000)))
                throw new InvalidOperationException("Could not stage a dishonest host.");
            session.PublishBalances(wallets);
        }

        internal void OwnSaveFunds(int money)
        {
            journal.Submit(new Payout {
                Receipt = "own-funds/" + Guid.NewGuid().ToString("N"), Host = owners[session.LocalId],
                Guests = session.RewardGuests().Select(id => owners[id]).ToArray(), Money = money, Items = Array.Empty<string>()
            }, p => JsonConvert.SerializeObject(p));
        }

        internal int[][] TrialSaved(ulong player) =>
            accounts[player].Stash.Select(r => Load(r).Objects.Select(o => o.InstanceSeed).ToArray()).ToArray();

        internal void OwnSaveTrial(CombatItems items, Vector3 position)
        {
            var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/" +
                (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") is "1" or "travel" ? "M3TrenchKnife" : "MetalContainer_Small")), position, Quaternion.identity);
            string record;
            try { record = JsonConvert.SerializeObject(ObjectSerialization.SaveObjectState(fixture), SaveManager.GetJsonSettings()); }
            finally { UnityEngine.Object.Destroy(fixture); }
            var guest = session.RewardGuests().Single();
            journal.Submit(new Payout {
                Receipt = "own-trial/" + Guid.NewGuid().ToString("N"), Host = owners[session.LocalId], Guests = new[] { owners[guest] },
                Money = 13, Meat = 3, Metal = 4, Mustard = 5, Experience = 7, Items = new[] { record }
            }, p => JsonConvert.SerializeObject(p));
            if (!wallets.Withdraw(guest, 5, () => true)) throw new InvalidOperationException("Guest purchase failed.");
            session.PublishBalances(wallets);
        }
    }
}
