using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Footlong.Content;
using Assignment = WorkOrderManager.WorkOrderSaveData.TransientWorkOrderSaveData;
using Footlong;
using Footlong.Save;
using UnityEngine;
using Data = WorkOrderManager.WorkOrderSaveData;

namespace RetubedCoop
{
    // Never point a live save component at the co-op slot. Native autosaves
    // (including guest and range activity) must stay in disposable userdata.
    internal sealed partial class CampaignOrders
    {
        // Native reload creates new WorkOrderData objects. Persist each receipt
        // alongside the ordered list of assignments in the same compressed file.
        private sealed class Checkpoint : Data
        {
            [Newtonsoft.Json.JsonProperty]
            public string[] CoopReceipts { get; set; }

            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
            public ArmsDeposit PendingFirearm { get; set; }

            [Newtonsoft.Json.JsonProperty]
            public Dictionary<ExternalReference,int> CoopFlags { get; set; }

            [Newtonsoft.Json.JsonProperty]
            public SavedRoll[] CoopRolls { get; set; }

            internal void Validate()
            {
                if (CoopRolls != null)
                {
                    if (CoopReceipts == null || CoopRolls.Length != TransientWorkOrdersProcTemplate.Count)
                        throw new InvalidDataException("Invalid procedural assignment count.");
                    for (int i=0;i<CoopRolls.Length;i++)
                        CoopRolls[i]?.Build(TransientWorkOrdersProcTemplate[i]);
                }
                if (CoopReceipts == null) return; // Older co-op slots.
                if (CoopReceipts.Length != TransientWorkOrdersProcTemplate.Count ||
                    CoopReceipts.Any(id => !Guid.TryParseExact(id, "N", out _)) ||
                    CoopReceipts.Distinct(StringComparer.OrdinalIgnoreCase).Count() != CoopReceipts.Length)
                    throw new InvalidDataException("Invalid procedural work order receipts.");
            }
        }

        private readonly Dictionary<Assignment, string> receipts = new Dictionary<Assignment, string>();

        private string Receipt(Assignment assignment)
        {
            if (!receipts.TryGetValue(assignment, out string id))
                receipts.Add(assignment, id = Guid.NewGuid().ToString("N"));
            return id;
        }

        internal string PreparePayout(WorkOrderDefinition.WorkOrderData order)
        {
            if (!order.procGenTemplate) return "generated/" + Guid.NewGuid().ToString("N");
            if (!active) throw new InvalidOperationException("Host orders have not loaded.");
            if (!storage.FlushRewards()) throw new IOException("Cannot checkpoint another assignment until pending rewards are saved.");
            var manager = Singleton<WorkOrderManager>.I;
            // The native manager enforces one active assignment per template.
            var template = Utils.RefId(order.procGenTemplate).RefId;
            var assignment = manager.SaveData.TransientWorkOrdersProcTemplate.Single(a => a.template.RefId == template);
            string receipt = Receipt(assignment);
            if (!Save(0, true)) throw new IOException("Cannot save the assignment receipt before payout.");
            return "generated/" + receipt;
        }

        private readonly string path;
        private readonly bool trial;
        private long next;
        private bool active;
        private const string Probe = "retubed.coop.test.objective";

        private readonly CampaignStorage storage;

        public CampaignOrders(string folder, bool trial, CampaignStorage storage)
        {
            this.storage = storage;
            storage.Orders = this;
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
            var snapshot = new Checkpoint { CoopFlags = CaptureFlags() };
            Copy(manager.SaveData, snapshot);
            // Native Save adds flags but never removes them on a repeat of
            // the same template. Only persist flags for this assignment.
            foreach (var order in manager.runningWorkOrders.Where(o => o.isProcGen && o.procGenTemplate))
                foreach (var goal in order.objectives)
                {
                    string key = order + "_" + goal.id;
                    if (!goal.isCompleted) snapshot.CompletedObjectives.Remove(key);
                    if (!goal.isUnlocked) snapshot.UnlockedObjectives.Remove(key);
                }
            return snapshot;
        }

        private static Data LoadCheckpoint(Data current, string stem)
        {
            ISaveComponent saved = new Checkpoint();
            saved.Initialize(current.Scope, stem);
            if (new FileInfo(saved.FilePath).Length < 18)
                throw new InvalidDataException("Truncated work order gzip file.");
            try { saved.LoadFromFile(); }
            catch (Newtonsoft.Json.JsonReaderException ex)
            {
                throw new InvalidDataException("Malformed work order JSON.", ex);
            }
            ((Checkpoint)saved).Validate();
            return (Data)saved;
        }

        // Keep the chosen snapshot (including a missing primary or legacy fallback)
        // across frames. ReloadWorkorders must see the same flags that selected the NPC.
        private sealed class HubRestore
        {
            internal readonly Data Current, BeforeGuest, Restore;
            internal readonly Dictionary<ExternalReference,int> Flags;
            internal readonly long Started;

            internal HubRestore(string path, Data current, Data beforeGuest, long now)
            {
                Current = current;
                BeforeGuest = beforeGuest;
                Started = now;
                if (OwnSaves.Active)
                {
                    // The player's save is the current truth. An older co-op
                    // checkpoint must never replace solo progress. Reloading the
                    // same data binds running tasks to the co-op payout hooks.
                    Restore = Snapshot(Singleton<WorkOrderManager>.I);
                    return;
                }
                Restore = OrderCheckpoint.Read(path, stem => LoadCheckpoint(current,stem), out bool recovered) ?? beforeGuest;
                if (recovered) Debug.LogWarning("[Orders] Recovered host work orders from the previous checkpoint.");
                Flags = (Restore as Checkpoint)?.CoopFlags ?? (beforeGuest as Checkpoint)?.CoopFlags;
            }
        }

        private HubRestore prepared;
        internal HostMerchantFlags MerchantFlags;

        private HubRestore PrepareRestore(Data beforeGuest, long now)
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || manager.SaveData == null) throw new InvalidOperationException("Missing host work orders.");
            if (prepared == null) prepared = new HubRestore(path,manager.SaveData,beforeGuest,now);
            else if (!ReferenceEquals(prepared.Current,manager.SaveData) || !ReferenceEquals(prepared.BeforeGuest,beforeGuest))
                throw new InvalidOperationException("Host work order source changed during Hub preparation.");
            return prepared;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<HubManager,ExternalReference<FacilityFlagDef>> CannedFlag =
            HarmonyLib.AccessTools.FieldRefAccess<HubManager,ExternalReference<FacilityFlagDef>>("cannedMeatFlag");

        internal static void SeedRescueTrial(HubManager hub,bool guest=false)
        {
            if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host") || CannedMeatVisible(hub))
                throw new InvalidOperationException("Expected a locked disposable host.");
            FlagManager.SetFlagValue(CannedFlag(hub).GetAsset(),2);
        }

        internal static bool CannedMeatVisible(HubManager hub) => CannedMeatVisible(hub,null);

        private static bool CannedMeatVisible(HubManager hub, Dictionary<ExternalReference,int> flags)
        {
            var reference = CannedFlag(hub);
            var flag = reference.GetAsset();
            if (!flag) throw new InvalidOperationException("Missing Canned Meat campaign flag.");
            if (flags == null) return FlagManager.GetFlagValue(flag) == 2;
            // A missing entry in a saved dictionary means the native initial value,
            // never the local avatar's value from a previous slot.
            int value = flags.TryGetValue(flag.RefId,out int saved) ? saved : flag.InitialValue;
            return Mathf.Clamp(value,flag.MinValue,flag.MaxValue) == 2;
        }

        internal bool TryPrepareHub(Data beforeGuest, long now)
        {
            var pending = PrepareRestore(beforeGuest,now);
            var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
            if (hub)
            {
                if (MerchantFlags != null)
                {
                    MerchantFlags.Prepare(pending,ReferenceEquals(pending.Restore,pending.BeforeGuest)
                        ? null : (pending.Restore as Checkpoint)?.CoopFlags);
                    if (!MerchantFlags.PrepareMerchants(hub))
                    {
                        if (now - pending.Started >= 10000)
                            throw new TimeoutException("Host shop baseline was not ready.");
                        return false;
                    }
                }
                // Only enable here. Projection after Open owns hiding local-only NPCs.
                if (!CannedMeatVisible(hub,pending.Flags)) return true;
                if (hub.cannedMeat)
                {
                    if (!hub.cannedMeat.activeSelf) hub.cannedMeat.SetActive(true);
                    var npc = hub.cannedMeat.GetComponentInChildren<SosigNPCSpawner>(true);
                    // GenericWorkOrderScript can bind directly or subscribe to onSpawn
                    // once the native Start callback has registered this exact spawner.
                    if (npc && npc.isActiveAndEnabled && SosigNPCSpawner.All.Contains(npc)) return true;
                }
            }
            if (now - pending.Started >= 10000)
                throw new TimeoutException("Canned Meat spawner did not register before Hub restoration.");
            return false;
        }

        public void Open(Data beforeGuest, bool returning)
        {
            var pending = PrepareRestore(beforeGuest,0);
            prepared = null;
            var manager = Singleton<WorkOrderManager>.I;
            var current = pending.Current;
            var restore = pending.Restore;
            var checkFlag = trial && !returning ? FlagTrial(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_FLAGS")) : null;
            // Make the in-memory value different so a no-op restore cannot pass.
            if (trial && returning) current.ObjectiveProgress[Probe] = -1;
            if (trial && returning && (restore == null || !restore.ObjectiveProgress.TryGetValue(Probe, out int value) || value != 17))
                throw new InvalidOperationException("Host work order checkpoint missing.");
            if (restore != null)
            {
                receipts.Clear();
                if (restore is Checkpoint checkpoint && checkpoint.CoopReceipts != null)
                    for (int i = 0; i < checkpoint.CoopReceipts.Length; i++)
                    {
                        var assignment = restore.TransientWorkOrdersProcTemplate[i];
                        receipts.Add(assignment, checkpoint.CoopReceipts[i]);
                        if (checkpoint.CoopRolls?[i] is SavedRoll roll) rolls.Add(assignment,roll);
                    }
                // A legacy slot opened after guest play must not inherit guest unlocks.
                RestoreFlags(pending.Flags);
                if (restore is Checkpoint saved && saved.PendingFirearm != null)
                    ResolveFirearm(saved);
                Copy(restore, current);
                manager.runningWorkOrders.Clear();
                manager.ReloadWorkorders();
                manager.UpdateWristUI();
                Singleton<StoryWorkOrderManager>.I?.FillNPCQuests();
                Debug.Log("[Orders] Restored host work orders.");
            }
            checkFlag?.Invoke();
            if (trial && !returning) current.ObjectiveProgress[Probe] = 17;
            if (trial && returning)
            {
                if (current.ObjectiveProgress[Probe] != 17) throw new InvalidOperationException("Host objective restore failed.");
                TestRecovery(stem => LoadCheckpoint(current,stem), current);
                Debug.Log("[Orders] PASS native host work order checkpoint restored.");
            }
            active = true;
            if (restore is Checkpoint recovered && recovered.PendingFirearm != null && !Save(0,true))
                throw new IOException("Cannot settle the pending firearms checkpoint.");
        }

        private void TestRecovery(Func<string, Data> load, Data current)
        {
            string folder = Directory.CreateDirectory(path + ".test-" + Guid.NewGuid().ToString("N")).FullName;
            string stem = Path.Combine(folder, "WorkOrders");
            string primary = stem + OrderCheckpoint.Extension;
            var sample = new Checkpoint { CoopFlags = CaptureFlags() };
            Copy(current, sample);
            var template = ContentLoadManager.GetAssetsOfType<WorkOrderProcTemplate>().First();
            var npc = ContentLoadManager.GetAssetsOfType<NPCIdentity>().First();
            var assignment = new Assignment(Utils.RefId(template), Utils.RefId(npc));
            sample.TransientWorkOrdersProcTemplate.Add(assignment);
            sample.CoopReceipts = sample.TransientWorkOrdersProcTemplate.Select(Receipt).ToArray();
            ISaveComponent save = sample;
            save.Initialize(current.Scope, stem);
            save.SaveToFile();
            File.Move(primary, primary + ".bak");
            byte[] damage = { 31, 139, 8 };
            File.WriteAllBytes(primary, damage);
            var restored = (Checkpoint)OrderCheckpoint.Read(stem, load, out bool recovered);
            if (!recovered || restored.ObjectiveProgress[Probe] != 17 ||
                restored.CoopReceipts.Last() != Receipt(assignment) ||
                ((Checkpoint)load(stem)).CoopReceipts.Last() != Receipt(assignment) ||
                !File.ReadAllBytes(primary).SequenceEqual(File.ReadAllBytes(primary + ".bak")) ||
                !File.ReadAllBytes(Directory.GetFiles(folder, "*.corrupt.*").Single()).SequenceEqual(damage))
                throw new InvalidOperationException("Native checkpoint recovery failed.");
            receipts.Remove(assignment);
            Debug.Log("[Orders] PASS damaged checkpoint recovered with procedural receipts and quarantine.");
        }

        public void TestRangeIsolation()
        {
            if (trial) Singleton<WorkOrderManager>.I.SaveData.ObjectiveProgress[Probe] = 99;
        }

        // Unity invokes OnApplicationQuit before destroying the plugin. The
        // second callback can run after the native flag manager has gone.
        private bool quitAttempted, quitSaved;
        private long retryReturn;

        // Reopening creates a new session from disk. Keep the live manager
        // until its final snapshot has actually replaced the previous file.
        internal bool TrySaveReturn(long now)
        {
            if (!active || quitSaved) return true;
            if (now < retryReturn) return false;
            if (!Save(now,true))
            {
                retryReturn = now + 2000;
                Debug.LogWarning("[Orders] Waiting for host task storage before reopening the Hub.");
                return false;
            }
            if (retryReturn != 0) Debug.Log("[Orders] Host task checkpoint saved after retry.");
            quitSaved = true;
            return true;
        }

        internal void SaveFinal(long now, bool quitting)
        {
            if (quitSaved || !active || prepared != null) return;
            if (quitAttempted && (!Singleton<FlagManager>.I || !Singleton<WorkOrderManager>.I))
            {
                // The original checkpoint failure was already reported. Keep
                // the independent reward journal retry without taking a partial
                // snapshot from destroyed native objects.
                if (storage.RewardsUnsaved && !storage.FlushRewards())
                    throw new IOException("Could not flush outstanding co-op rewards at shutdown.");
                return;
            }
            quitAttempted |= quitting;
            bool written = Save(now, true);
            if (!quitAttempted) return;
            if (!written)
                throw new IOException(storage.RewardsUnsaved
                    ? "Cannot checkpoint host orders with unsaved rewards at shutdown."
                    : "Cannot checkpoint host orders without live work order data at shutdown.");
            quitSaved = true;
        }

        public bool Save(long now, bool force = false)
        {
            if (!active || prepared != null || (!force && (retryReturn != 0 || now < next))) return false;
            // Never persist task removal ahead of its reward. Regular retries
            // run on the host tick. Travel, disconnect and shutdown try once more.
            if (storage.RewardsUnsaved && (!force || !storage.FlushRewards())) return false;
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || manager.SaveData == null) return false;
            next = now + 5000;
            var snapshot = (Checkpoint)Snapshot(manager);
            snapshot.PendingFirearm = preparingFirearm;
            snapshot.CoopReceipts = snapshot.TransientWorkOrdersProcTemplate.Select(Receipt).ToArray();
            snapshot.CoopRolls = snapshot.TransientWorkOrdersProcTemplate
                .Select(a => rolls.TryGetValue(a,out var roll) ? roll : null).ToArray();
            ISaveComponent pending = snapshot;
            pending.Initialize(manager.SaveData.Scope, path + ".pending");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                pending.SaveToFile();
                string destination = path + OrderCheckpoint.Extension;
                if (File.Exists(destination)) File.Replace(pending.FilePath, destination, destination + ".bak");
                else File.Move(pending.FilePath, destination);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Orders] Task checkpoint deferred after " + error.GetType().Name);
                return false;
            }
            return true;
        }
    }
}
