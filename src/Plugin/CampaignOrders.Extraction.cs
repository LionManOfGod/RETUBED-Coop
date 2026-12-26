using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using UnityEngine;
using Order = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class CampaignOrders
    {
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
