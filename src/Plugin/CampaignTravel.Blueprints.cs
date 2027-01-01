using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using HarmonyLib;
using UnityEngine;
using UploadData = Footlong.VendOS.VendOS.VendOsSaveData;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        // A room-local bit per item. Only the host sees individual reports.
        // Guests acknowledge the merged list before the Hub changes rooms.
        private string[] blueprintIds;
        private byte[] machineExclusions;
        private uint catalogMark;
        private long nextBlueprintSync;
        private bool machineReady;
        private readonly HashSet<ulong> reportedParty = new HashSet<ulong>();
        private Func<HashSet<string>> localBlueprints;
        private bool readingLocal;
        private const int HeaderBytes = PoseSession.BlueprintHeader;

        private void PatchBlueprints()
        {
            var type = ShuffleAssembly?.GetType("FacilityShuffle");
            if (type == null) return;
            var method = AccessTools.Method(type,"KnownBlueprints");
            if (method == null) return;
            patch.Patch(method,postfix:new HarmonyMethod(typeof(CampaignTravel),nameof(FilterParty)));
            localBlueprints = (Func<HashSet<string>>)Delegate.CreateDelegate(typeof(Func<HashSet<string>>),method);
        }

        internal bool WaitingForPartyCatalog => localBlueprints != null && !client && network.Tracks.Count != 0 &&
            (!machineReady || !reportedParty.SetEquals(network.Tracks.Keys));
        private bool WaitingForBlueprints => WaitingForPartyCatalog &&
            (network.NextRaid != PoseSession.RaidSquads.Off || (HostLevelOptions() & 8) == 0);

        private void SyncBlueprints(long now)
        {
            if (localBlueprints == null || network.Sandbox || network.Returning) return;
            if (network.Tracks.Count == 0)
            {
                if (network.CampaignSeed.HasValue) return;
                machineExclusions = null;
                machineReady = false;
                reportedParty.Clear();
                return;
            }
            if (now < nextBlueprintSync || (!network.Playing && !network.ProfilesReady)) return;
            nextBlueprintSync = now + (machineReady ? 1000 : 100);
            if (!Unattended && (SaveManager.CurrentProfile == null || !Singleton<ExperienceManager>.I ||
                !Singleton<ExperienceManager>.I.levelUpRewards)) return;
            if (blueprintIds == null)
            {
                blueprintIds = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(x => x)
                    .Select(x => x.RefId.RefId).Where(id => !string.IsNullOrEmpty(id))
                    .Distinct(StringComparer.Ordinal).OrderBy(id => id,StringComparer.Ordinal).ToArray();
                catalogMark = 2166136261;
                foreach (var id in blueprintIds)
                {
                    foreach (char ch in id) catalogMark = unchecked((catalogMark ^ ch)*16777619);
                    catalogMark = unchecked(catalogMark*16777619);
                }
                if (blueprintIds.Length > (PoseSession.WordMost-HeaderBytes)*8)
                {
                    Debug.LogWarning("[Blueprints] Large catalog. Only the first items can be excluded from shared offers.");
                    blueprintIds = blueprintIds.Take((PoseSession.WordMost-HeaderBytes)*8).ToArray();
                }
                if (BlueprintTrial) PrepareBlueprintTrial();
            }
            var report = new byte[HeaderBytes + (blueprintIds.Length + 7)/8];
            BitConverter.GetBytes(catalogMark).CopyTo(report,0);
            // A dedicated server has no player collecting blueprints.
            if (!Unattended)
            {
                HashSet<string> local;
                readingLocal = true;
                try { local = localBlueprints(); }
                finally { readingLocal = false; }
                for (int i = 0; i < blueprintIds.Length; i++)
                    if (local.Contains(blueprintIds[i])) report[HeaderBytes+i/8] |= (byte)(1 << (i%8));
            }
            bool ready = network.ExchangeBlueprints(report,reportedParty,out var agreed);
            if (agreed != null) machineExclusions = agreed;
            if (ready && !machineReady) Debug.Log($"[Blueprints] Party filter ready, catalog={blueprintIds.Length}.");
            machineReady = ready;
        }

        // Only exclude items every player knows from temporary machine stock. Never call
        // the upload or blueprint-sharing path with another player's unlocks.
        private static void FilterParty(HashSet<string> __result)
        {
            var c = active;
            if (c == null || c.readingLocal || c.network.Sandbox ||
                !c.network.CampaignSeed.HasValue || c.machineExclusions == null) return;
            __result.Clear();
            for (int i = 0; i < c.blueprintIds.Length; ++i)
                if ((c.machineExclusions[HeaderBytes+i/8] & (1 << (i%8))) != 0) __result.Add(c.blueprintIds[i]);
            if (c.BlueprintTrial) c.CheckBlueprintTrial(__result);
        }

        private readonly string chipCase = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PARTY_CHIPS");
        private bool BlueprintTrial => smoke && chipCase is "both" or "new" or "repeat" or "off" or "xp" &&
            FieldVendos.TrialProfile(client ? "Guest" : "Host");
        private const string BaseItem = "extref://footlong.base/";
        private const string HostItem = BaseItem+"Round_45_70Govt_LRNFP", UnknownItem = BaseItem+"Grenade_M111";
        private string GuestItem => BaseItem + (chipCase == "both" ? "Trapdoor1884" : "Hammer");
        private string SharedItem => BaseItem + (chipCase == "both" ? "Hammer" : "Trapdoor1884");
        private void PrepareBlueprintTrial()
        {
            var config = BepInEx.Bootstrap.Chainloader.PluginInfos[ShuffleId].Instance.Config;
            bool write = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                // Give the guest opposite local settings to test the host's control.
                foreach (var key in new[] { "Only new blueprints","Keep taking blueprints" })
                {
                    if (!config.TryGetEntry<bool>("Options",key,out var setting)) throw new InvalidOperationException(key);
                    setting.Value = (chipCase == "both" || chipCase == "xp" && key == "Only new blueprints" || chipCase == (key == "Only new blueprints" ? "new" : "repeat")) != client;
                }
            }
            finally { config.SaveOnConfigSet = write; }
            var save = SaveManager.CurrentProfile.GetOrCreateComponent<UploadData>("footlong.base","VendOS");
            if (chipCase == "xp")
            {
                var xp = Singleton<ExperienceManager>.I;
                var location = xp.SaveDataLocation;
                var data = SaveManager.CurrentProfile.GetOrCreateComponent<ExperienceManager.ExperienceSaveData>(location.Namespace,location.Name);
                data.Experience = ExperienceManager.GetTotalExperienceForLevel(client ? 6 : 3);
                if (ExperienceManager.GetCurrentLevel() != (client ? 6 : 3)) throw new InvalidOperationException("Trial XP did not apply.");
                return;
            }
            var items = ContentLoadManager.GetAssetsOfType<ItemDef>();
            foreach (string id in new[] { client ? GuestItem : HostItem, SharedItem })
                save.UploadedItems.Add(items.Single(item => item && item.RefId.RefId == id).RefId);
        }

        internal void TestChipRemoval()
        {
            if (!BlueprintTrial || network.StageNumber != 0) return;
            bool fresh = chipCase is "both" or "new" or "xp", repeat = chipCase is "both" or "repeat";
            if (fresh != ((network.LevelOptions & 8) == 0) || repeat != ((network.LevelOptions & 16) == 0))
                throw new InvalidOperationException("Wrong shared blueprint settings.");
            var stations = UnityEngine.Object.FindObjectsByType<Footlong.VendOS.VendOS>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(t => t && t.Vendo && t.Vendo.isActiveAndEnabled && !t.InHubMode && t.UseResources)
                .Select(t => t.Vendo).OrderBy(v => v.transform.position.x).ToArray();
            CHIPSocket[] Sockets(Vendo v) => (CHIPSocket[])AccessTools.Field(typeof(Vendo),"_chipSockets").GetValue(v);
            var machine = stations.OrderByDescending(v => Sockets(v).Count(x => x.CurrentChip)).First();
            var sockets = Sockets(machine);
            var stock = stations.SelectMany(Sockets).Where(s => s.CurrentChip).SelectMany(s => s.CurrentChip.StoredItems)
                .Select(x => x.RefId.RefId).ToArray();
            if (fresh && (stock.Length == 0 || (chipCase == "xp" ? stock.Any(x => XpItems(3).Contains(x)) : stock.Contains(SharedItem)) ||
                (chipCase == "both" && (!stock.Contains(HostItem) || !stock.Contains(GuestItem)))))
                throw new InvalidOperationException("Known offer or empty stock.");
            int original = sockets.Count(x => x.CurrentChip);
            for (int i = original; i < 2; ++i)
                if (!machine.SpawnChip()) throw new InvalidOperationException("Cannot set up a second socket.");
            var pair = sockets.Where(s => s.CurrentChip).Take(2).ToArray();
            if (!pair[0].RemoveChip() || sockets.Any(s => s.SocketLocked == repeat))
                throw new InvalidOperationException("Unexpected first chip lock.");
            bool second = pair[1].RemoveChip();
            if (second != repeat || pair[1].HasChip == repeat) throw new InvalidOperationException("Unexpected second removal.");
            Debug.Log($"[Blueprints] PASS case={chipCase} generated={original} second={second} locked={sockets[0].SocketLocked}");
        }

        private static HashSet<string> XpItems(int level) => new HashSet<string>(
            Singleton<ExperienceManager>.I.levelUpRewards.GetTotalItemsForLevel(level)
                .Where(x => x).Select(x => x.RefId.RefId),StringComparer.Ordinal);

        private void CheckBlueprintTrial(HashSet<string> known)
        {
            var save = SaveManager.CurrentProfile.GetOrCreateComponent<UploadData>("footlong.base","VendOS");
            var missing = AccessTools.Method(ShuffleAssembly.GetType("FacilityShuffle"),"Missing");
            bool Offered(string id) => (bool)missing.Invoke(null,new object[] { known,id });
            if (chipCase == "xp")
            {
                var shared = XpItems(3);
                var extra = XpItems(6);
                extra.ExceptWith(shared);
                bool Eligible(string id) => OfferedWithoutOwnership(id) && !save.UploadedItems.Any(x => x.RefId == id);
                bool OfferedWithoutOwnership(string id) => (bool)missing.Invoke(null,new object[] { new HashSet<string>(),id });
                var common = shared.Where(Eligible).ToArray();
                var guestOnly = extra.Where(Eligible).ToArray();
                if (common.Length == 0 || guestOnly.Length == 0 || common.Any(Offered) || guestOnly.Any(id => !Offered(id)))
                    throw new InvalidOperationException($"XP eligibility failed shared={common.Length} guestOnly={guestOnly.Length}.");
                Debug.Log($"[Blueprints] PASS XP shared={common.Length} guestOnly={guestOnly.Length}");
                return;
            }
            if (!Offered(HostItem) || !Offered(GuestItem) || Offered(SharedItem) || !Offered(UnknownItem) ||
                save.UploadedItems.Any(x => x.RefId == (client ? HostItem : GuestItem)))
                throw new InvalidOperationException("Unexpected campaign blueprint filter or upload.");
            Debug.Log("[Blueprints] PASS host-only, guest-only and unknown eligible, shared excluded, personal uploads separate.");
        }
    }
}
