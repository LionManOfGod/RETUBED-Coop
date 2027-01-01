using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using Footlong.Content;
using UnityEngine;
using Order = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class CampaignOrders
    {
        // Persist the expected append in the same checkpoint as the old counter.
        // A failed append leaves zero credit. A successful native objective save
        // replaces both together. Never dispatch gameplay or payout events in the Hub.
        private sealed class ArmsDeposit
        {
            public Guid Buyer;
            public int Index;
            public string RecordHash;
        }
        private ArmsDeposit preparingFirearm;

        private static string RecordHash(string record)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(record)));
        }

        private static bool IsSingleFirearm(CompoundObjectState state) =>
            state.Objects.Count(part => part.ItemDef.GetAsset<ItemDef>() is ItemDef def && def &&
                def.TryGetProperty<ItemWorkOrderMetadataDef>(out var metadata) &&
                metadata.Category == ItemWorkOrderMetadataDef.ItemWorkOrderCategory.Firearm) == 1;

        internal void PrepareFirearm(CampaignAccount account, CompoundObjectState state, string record, long now)
        {
            if (!active || OwnSaves.Active) return;
            var manager = Singleton<WorkOrderManager>.I;
            var order = manager.runningWorkOrders.FirstOrDefault(o => o.isRunning && !o.isCompleted &&
                !o.isProcGen && o.woRef.RefId == ArmsRef);
            if (order == null || order.objectives.Count() != 1) return;
            var goal = order.objectives.Single();
            // Only intermediate increments. Completion belongs to the native reward flow.
            if (goal.id != 0 || goal.completeProgress != 3 || goal.progress < 0 || goal.progress >= 2 ||
                goal.isCompleted || goal.objectiveAction != EventTracker.EventType.FacilityItemExtractedViaTube ||
                goal.constraints.Count() != 1 || goal.constraints.Single()._itemCategory !=
                ItemWorkOrderMetadataDef.ItemWorkOrderCategory.Firearm || !IsSingleFirearm(state)) return;
            preparingFirearm = new ArmsDeposit { Buyer = account.Owner, Index = account.Stash.Count,
                RecordHash = RecordHash(record) };
            try
            {
                if (!Save(now,true)) throw new IOException("Cannot checkpoint the pending firearm.");
            }
            finally { preparingFirearm = null; }
        }

        private void ResolveFirearm(Checkpoint saved)
        {
            var pending = saved.PendingFirearm;
            if (pending.Buyer == Guid.Empty || pending.Index < 0 || string.IsNullOrEmpty(pending.RecordHash) ||
                !saved.RunningWorkOrdersRefs.Contains(ArmsRef) || saved.CompletedWorkOrdersRefs.Contains(ArmsRef) ||
                saved.CompletedObjectives.Contains(ArmsKey) ||
                !saved.ObjectiveProgress.TryGetValue(ArmsKey,out int progress) || progress < 0 || progress >= 2 ||
                !saved.ObjectiveProgressTarget.TryGetValue(ArmsKey,out int target) || target != 3)
                throw new InvalidDataException("Invalid pending firearm checkpoint.");
            var account = new CampaignAccount(Path.Combine(Path.GetDirectoryName(path),"guests"),pending.Buyer);
            if (!account.Exists || account.Stash.Count < pending.Index)
                throw new InvalidDataException("Missing firearm buyer account or stash history.");
            if (account.Stash.Count == pending.Index) return;
            var record = account.Stash[pending.Index];
            if (RecordHash(record) != pending.RecordHash)
                throw new InvalidDataException("Pending firearm does not match the buyer stash.");
            saved.ObjectiveProgress[ArmsKey] = progress + 1;
            Debug.Log("[Orders] Recovered one committed firearm objective.");
        }

        // Capture values, not references alone. Native event listeners update the
        // same objective objects in place and may reset, unlock or retire a task.
        private static Func<bool> WatchProgress(WorkOrderManager manager)
        {
            var orders = manager.runningWorkOrders;
            var before = orders.Select(o => (o,o.isRunning,o.isCompleted,o.isUnlocked)).ToArray();
            var steps = orders.SelectMany(o => o.objectives)
                .Select(g => (g,g.progress,g.completeProgress,g.isCompleted,g.isUnlocked)).ToArray();
            return () => !before.SequenceEqual(manager.runningWorkOrders.Select(o => (o,o.isRunning,o.isCompleted,o.isUnlocked))) ||
                !steps.SequenceEqual(manager.runningWorkOrders.SelectMany(o => o.objectives)
                    .Select(g => (g,g.progress,g.completeProgress,g.isCompleted,g.isUnlocked)));
        }

        internal void CreditExtraction(ulong player, CompoundObjectState state, long now, Order probe, bool arms)
        {
            // The account has committed. A checkpoint error must never resubmit
            // the extraction, restore its physical copy or dispatch events twice.
            var manager = Singleton<WorkOrderManager>.I;
            if (probe != null)
            {
                if (!trial || !FieldVendos.TrialProfile("Host") || !manager || manager.runningWorkOrders.Contains(probe))
                    throw new InvalidOperationException("Expected a disposable objective fixture.");
                // Let native SaveAllWorkorders visit the existing trial handler's
                // goals for just this synchronous dispatch, without a new listener.
                manager.runningWorkOrders.Add(probe);
            }
            try
            {
                Func<bool> changed = null;
                try { if (active && manager) changed = WatchProgress(manager); }
                catch (Exception error) when (!trial) { Debug.LogException(error); }
                if (arms) CheckArmsTrial("before");
                OrderCredit.Extracted(player,state);
                if (changed == null || changed())
                {
                    if (!Save(now,true))
                    {
                        if (probe != null || arms) throw new IOException("Missing extraction checkpoint.");
                        Debug.LogWarning("[Orders] Guest objective checkpoint deferred.");
                    }
                    else if (probe != null) CheckTrialExtraction("saved");
                    else if (arms) CheckArmsTrial("saved");
                }
                else if (probe != null || arms) throw new InvalidOperationException("Guest objectives did not advance.");
            }
            finally
            {
                if (probe != null) manager.runningWorkOrders.Remove(probe);
            }
        }

        internal void CreditCarried(ulong player, IReadOnlyList<Footlong.Content.ItemDef> items, long now)
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager) return;
            var changed = active ? WatchProgress(manager) : null;
            foreach (var item in items) OrderCredit.CarriedOut(player, item);
            if ((changed == null || changed()) && !Save(now,true)) Debug.LogWarning("[Orders] Carried loot checkpoint deferred.");
        }

        internal void CheckTrialExtraction(string phase)
        {
            if (!trial || !FieldVendos.TrialProfile("Host"))
                throw new InvalidOperationException("Expected a disposable host profile.");
            var data = Singleton<WorkOrderManager>.I.SaveData;
            foreach (string key in new[] { "extref://retubed.coop/Trial_5", "extref://retubed.coop/Trial_6" })
            {
                if (!data.ObjectiveProgress.TryGetValue(key,out var value) || value != 3 ||
                    data.CompletedObjectives.Contains(key))
                    throw new InvalidDataException($"Unexpected {phase} guest objective {key} progress={value}.");
            }
            Debug.Log($"[Orders] PASS {phase} guest objectives tube=3 extraction=3");
        }
    }
}
