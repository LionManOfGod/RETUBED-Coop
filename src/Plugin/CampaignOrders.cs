using System;
using System.IO;
using Footlong;
using Footlong.Save;
using UnityEngine;
using Data = WorkOrderManager.WorkOrderSaveData;

namespace RetubedCoop
{
    // Never point a live save component at the co-op slot. Native autosaves
    // (including guest and range activity) must stay in disposable userdata.
    internal sealed class CampaignOrders
    {
        private readonly string path;
        private readonly bool trial;
        private long next;
        private bool active;
        private const string Probe = "retubed.coop.test.objective";

        public CampaignOrders(string folder, bool trial)
        {
            path = Path.Combine(folder, "WorkOrders");
            this.trial = trial;
        }

        private static void Copy(Data source, Data target)
        {
            target.SeenWorkOrdersRefs.Clear();
            target.SeenWorkOrdersRefs.UnionWith(source.SeenWorkOrdersRefs);
            target.CompletedWorkOrdersRefs.Clear();
            target.CompletedWorkOrdersRefs.UnionWith(source.CompletedWorkOrdersRefs);
            target.UnlockedWorkOrdersRefs.Clear();
            target.UnlockedWorkOrdersRefs.UnionWith(source.UnlockedWorkOrdersRefs);
            target.RunningWorkOrdersRefs.Clear();
            target.RunningWorkOrdersRefs.UnionWith(source.RunningWorkOrdersRefs);
            target.TransientWorkOrdersProcTemplate.Clear();
            target.TransientWorkOrdersProcTemplate.AddRange(source.TransientWorkOrdersProcTemplate);
            target.CompletedObjectives.Clear();
            target.CompletedObjectives.UnionWith(source.CompletedObjectives);
            target.UnlockedObjectives.Clear();
            target.UnlockedObjectives.UnionWith(source.UnlockedObjectives);
            target.ObjectiveProgress.Clear();
            foreach (var pair in source.ObjectiveProgress) target.ObjectiveProgress.Add(pair.Key, pair.Value);
            target.ObjectiveProgressTarget.Clear();
            foreach (var pair in source.ObjectiveProgressTarget) target.ObjectiveProgressTarget.Add(pair.Key, pair.Value);
            target.UnlockedWorkOrderGroups.Clear();
            foreach (var pair in source.UnlockedWorkOrderGroups) target.UnlockedWorkOrderGroups.Add(pair.Key, pair.Value);
        }

        public static Data Snapshot(WorkOrderManager manager)
        {
            manager.SaveAllWorkorders();
            var snapshot = new Data();
            Copy(manager.SaveData, snapshot);
            return snapshot;
        }

        public void Open(Data beforeGuest, bool returning)
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || manager.SaveData == null) throw new InvalidOperationException("Missing host work orders.");
            var current = manager.SaveData;
            Data Load(string stem)
            {
                ISaveComponent saved = new Data();
                saved.Initialize(current.Scope, stem);
                if (new FileInfo(saved.FilePath).Length < 18)
                    throw new InvalidDataException("Truncated work order gzip file.");
                try { saved.LoadFromFile(); }
                catch (Newtonsoft.Json.JsonReaderException ex)
                {
                    throw new InvalidDataException("Malformed work order JSON.", ex);
                }
                return (Data)saved;
            }
            Data restore = OrderCheckpoint.Read(path, Load, out bool recovered) ?? beforeGuest;
            if (recovered) Debug.LogWarning("[Orders] Recovered host work orders from the previous checkpoint.");
            // Make the in-memory value different so a no-op restore cannot pass.
            if (trial && returning) current.ObjectiveProgress[Probe] = -1;
            if (trial && returning && (restore == null || !restore.ObjectiveProgress.TryGetValue(Probe, out int value) || value != 17))
                throw new InvalidOperationException("Host work order checkpoint missing.");
            if (restore != null)
            {
                Copy(restore, current);
                manager.runningWorkOrders.Clear();
                manager.ReloadWorkorders();
                manager.UpdateWristUI();
                Singleton<StoryWorkOrderManager>.I?.FillNPCQuests();
                Debug.Log("[Orders] Restored host work orders.");
            }
            if (trial && !returning) current.ObjectiveProgress[Probe] = 17;
            if (trial && returning)
            {
                if (current.ObjectiveProgress[Probe] != 17) throw new InvalidOperationException("Host objective restore failed.");
                Debug.Log("[Orders] PASS native host work order checkpoint restored.");
            }
            active = true;
        }

        public void TestRangeIsolation()
        {
            if (trial) Singleton<WorkOrderManager>.I.SaveData.ObjectiveProgress[Probe] = 99;
        }

        public void Save(long now, bool force = false)
        {
            if (!active || (!force && now < next)) return;
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || manager.SaveData == null) return;
            next = now + 5000;
            var snapshot = Snapshot(manager);
            ISaveComponent pending = snapshot;
            pending.Initialize(manager.SaveData.Scope, path + ".pending");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            pending.SaveToFile();
            string destination = path + OrderCheckpoint.Extension;
            if (File.Exists(destination)) File.Replace(pending.FilePath, destination, destination + ".bak");
            else File.Move(pending.FilePath, destination);
        }
    }
}
