using System;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using UnityEngine;
using UploadData = Footlong.VendOS.VendOS.VendOsSaveData;

namespace RetubedCoop
{
    internal sealed partial class PersonalRewards
    {
        private string uploadTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_CAMPAIGN") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_UPLOAD") is "write" or "read"
                ? Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_UPLOAD") : null;

        private bool uploadAdded;

        private string UploadTrialRole()
        {
            bool guest = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_HOST"));
            string role = guest ? "Guest" : "Host";
            var folder = new DirectoryInfo(directory).Parent?.Parent;
            if (uploadTrial != Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") ||
                folder?.Parent?.Name != "profiles" || folder.Parent.Parent?.Name != "Pair"+role ||
                folder.Parent.Parent.Parent?.Name != "lab" ||
                !Guid.TryParse(folder.Name,out var fixture) || fixture == Guid.Empty ||
                fixture.ToString() != Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                !string.Equals(folder.FullName,Path.GetFullPath(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA")),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("VendOS trial requires isolated pair travel profiles.");
            return role;
        }

        private static ExternalReference RequireItem(string name)
        {
            if (!ExternalReference.TryCreate("extref://footlong.base/"+name,out var item) ||
                !item.TryGetAsset<ItemDef>(out _))
                throw new InvalidOperationException("Missing installed upload trial item "+name);
            return item;
        }

        private void SeedUploadBaseline()
        {
            UploadTrialRole();
            var current = SaveManager.CurrentProfile.GetOrCreateComponent<UploadData>("footlong.base","VendOS");
            current.UploadedItems.Add(RequireItem("Hammer"));
        }

        private void CheckUploadTrial(PoseSession session)
        {
            if (session.Playing || session.CampaignSeed.HasValue)
                throw new InvalidOperationException("VendOS upload proof missing before departure.");
            if (session.UploadScope == Guid.Empty) return;
            string role = UploadTrialRole();
            bool guest = role == "Guest";

            if (live == null || uploads.Scope != session.UploadScope ||
                !SaveManager.CurrentProfile.TryGetComponent<UploadData>("footlong.base","VendOS",out var native) ||
                !ReferenceEquals(native,live))
                throw new InvalidOperationException("VendOS profile or campaign scope unavailable.");
            string name = guest ? "M4A1" : "M1911A1";
            var mine = RequireItem(name);
            var other = RequireItem(guest ? "M1911A1" : "M4A1");
            if (baseline.Contains(mine) || baseline.Contains(other) || native.UploadedItems.Contains(other))
                throw new InvalidOperationException("VendOS trial started with existing or another player's uploads.");
            if (uploadTrial == "write" && !uploadAdded)
            {
                // Reproduce the native UploadPanel commit. Let the ordinary
                // PersonalRewards update observe and persist it on the next tick.
                if (uploads.Items.Count != 0 || !native.UploadedItems.Add(mine))
                    throw new InvalidOperationException("Expected a fresh VendOS upload.");
                native.SetDirtyAndSave();
                uploadAdded = true;
                return;
            }
            var reopened = new UploadJournal();
            reopened.Bind(directory,profile,session.UploadScope);
            if (!native.UploadedItems.Contains(mine) || reopened.Items.Single() != mine.RefId ||
                uploads.Items.Single() != mine.RefId)
                throw new InvalidOperationException("VendOS native and personal upload records differ.");
            // Load a detached component, bypassing the profile's live cache.
            native.SaveImmediate();
            var file = ((ISaveComponent)native).FilePath;
            const string suffix = ".json.gz";
            if (!file.EndsWith(suffix,StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected native VendOS save path.");
            var disk = new UploadData();
            ISaveComponent saved = disk;
            saved.Initialize(native.Scope,file.Substring(0,file.Length-suffix.Length));
            saved.LoadFromFile();
            if (!disk.UploadedItems.SetEquals(baseline) || !disk.UploadedItems.Contains(RequireItem("Hammer")) ||
                !native.UploadedItems.Contains(mine) || native.UploadedItems.Contains(other))
                throw new InvalidOperationException("VendOS native save leaked or discarded personal uploads.");
            UpdateUploads(Guid.Empty,false);
            if (!native.UploadedItems.SetEquals(disk.UploadedItems))
                throw new InvalidOperationException("Disconnect retained an active campaign upload.");
            UpdateUploads(session.UploadScope,false);
            if (!native.UploadedItems.Contains(mine) || native.UploadedItems.Contains(other))
                throw new InvalidOperationException("Reopening failed to restore isolated uploads.");
            Debug.Log($"[VendOS] PASS isolated native save {uploadTrial} role={role}");
            Debug.Log($"[VendOS] PASS personal upload {uploadTrial} role={role} item={name}");
            uploadTrial = null;
        }
    }
}
