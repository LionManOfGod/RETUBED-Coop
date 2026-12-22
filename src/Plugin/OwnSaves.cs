using System;
using Math = System.Math;
using Footlong.Content;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.PortCompat;
using Footlong.Save;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    // Normal Play. Every player keeps the save slot they chose in the main
    // menu. Co-op records live inside that slot, so deleting or copying the
    // slot takes them along. The lab scripts keep their disposable profiles.
    internal static class OwnSaves
    {
        internal const string Namespace = "retubed.coop";
        internal static bool Active { get; private set; }

        internal static string Begin()
        {
            string id = Guid.NewGuid().ToString("D");
            void Set(string key, string value) => Environment.SetEnvironmentVariable("RETUBED_COOP_" + key, value);
            Set("SESSION", id);
            Set("DATA", RecompPaths.PersistentDataPath);
            Set("MENU", "1");
            Set("SMOKE", "0");
            Set("PAIR", "0");
            Set("HOST", "");
            Set("BIND", "127.0.0.1");
            Set("SLOT", "1");
            Set("RESUME", "0");
            Set("CAMPAIGN", "0");
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_VOICE"))) Set("VOICE", "Listen");
            Active = true;
            return id;
        }

        private static string SlotFolder => Path.Combine(RecompPaths.PersistentDataPath, "SaveData",
            "Profile" + SaveManager.CurrentProfileIndex);

        internal static string CampaignFolder()
        {
            if (SaveManager.CurrentProfileIndex < 0) throw new InvalidOperationException("Choose a save slot first.");
            return Path.Combine(SlotFolder, Namespace, "campaign");
        }

        private static readonly HashSet<int> backedUp = new HashSet<int>();

        // One zip per slot and game launch, taken before co-op touches it.
        internal static void Backup()
        {
            int slot = SaveManager.CurrentProfileIndex;
            if (slot < 0) throw new InvalidOperationException("Choose a save slot first.");
            if (backedUp.Contains(slot)) return;
            SaveManager.CurrentProfile.Save(true);
            if (Directory.Exists(SlotFolder))
            {
                string folder = Path.Combine(RecompPaths.PersistentDataPath, "CoopBackups");
                Directory.CreateDirectory(folder);
                string prefix = "Profile" + slot + "-";
                string file = Path.Combine(folder, prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
                ZipFile.CreateFromDirectory(SlotFolder, file + ".new");
                File.Move(file + ".new", file);
                foreach (var old in Directory.GetFiles(folder, prefix + "*.zip").OrderByDescending(f => f, StringComparer.Ordinal).Skip(5))
                    File.Delete(old);
                Debug.Log("[OwnSave] Backed up save slot " + (slot + 1) + ".");
            }
            backedUp.Add(slot);
        }

        internal static SaveLedger Ledger => SaveManager.CurrentProfile.GetOrCreateComponent<SaveLedger>(Namespace, "Ledger");
        internal static EconomyManager.EconomySaveData Economy =>
            SaveManager.CurrentProfile.GetOrCreateComponent<EconomyManager.EconomySaveData>("footlong.base", "Economy");
        internal static InventoryManager.InventorySaveData Inventory =>
            SaveManager.CurrentProfile.GetOrCreateComponent<InventoryManager.InventorySaveData>("footlong.base", "Inventory");

        internal static (int Money, int Applied) Cash(Guid host) => (Economy.Money, Ledger.Get(host).Cash);

        internal static bool Has(Guid delivery) => Ledger.Delivered.Contains(delivery.ToString("N"));

        // The item and its receipt are written together before the host is told
        // to remove its copy.
        internal static bool Store(Guid delivery, CompoundObjectState item)
        {
            if (Has(delivery)) return true;
            if (!Singleton<InventoryManager>.I || item == null || item.Objects.Count == 0 || item.GridSize == Vector2Int.zero) return false;
            var inventory = Inventory;
            var ledger = Ledger;
            inventory.DumpQueue.Add(item);
            ledger.Delivered.Add(delivery.ToString("N"));
            if (ledger.Delivered.Count > 4000) ledger.Delivered.RemoveRange(0, 1000);
            inventory.SetDirty();
            ledger.SetDirty();
            SaveManager.CurrentProfile.Save(true);
            Debug.Log("[OwnSave] Item added to this save's inventory.");
            return true;
        }

        internal static byte[] Pack(string json)
        {
            using var output = new MemoryStream();
            using (var zip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true))
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                zip.Write(bytes, 0, bytes.Length);
            }
            return output.ToArray();
        }

        internal static bool Receive(Guid delivery, byte[] data)
        {
            try
            {
                using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
                using var output = new MemoryStream();
                var buffer = new byte[16384];
                for (int n; (n = zip.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    output.Write(buffer, 0, n);
                    if (output.Length > 8 * 1024 * 1024) throw new InvalidDataException("Oversized item.");
                }
                return Store(delivery, JsonConvert.DeserializeObject<CompoundObjectState>(
                    Encoding.UTF8.GetString(output.ToArray()), SaveManager.GetJsonSettings()));
            }
            catch (Exception error)
            {
                Debug.LogWarning("[OwnSave] The host is still holding an item. " + error.Message);
                return false;
            }
        }
    }

    // What this save has already received from each host.
    internal sealed class SaveLedger : VersionedJsonSaveComponent
    {
        internal sealed class Credit
        {
            [JsonProperty] public int Cash;
            [JsonProperty] public int Meat;
            [JsonProperty] public int Metal;
            [JsonProperty] public int Mustard;
            [JsonProperty] public int Experience;
        }

        protected override int Version => 0;
        [JsonProperty] internal Dictionary<string, Credit> Hosts { get; } = new Dictionary<string, Credit>();
        [JsonProperty] internal List<string> Delivered { get; } = new List<string>();

        internal Credit Get(Guid key)
        {
            if (!Hosts.TryGetValue(key.ToString("N"), out var credit)) Hosts.Add(key.ToString("N"), credit = new Credit());
            return credit;
        }
    }

    // Pays the difference between the host's running totals and what this save
    // has applied. Nothing is taken back when the session ends.
    internal sealed class OwnRewards
    {
        internal void Update(PoseSession session)
        {
            if (session.Sandbox || SaveManager.CurrentProfileIndex < 0 || !Singleton<EconomyManager>.I) return;
            if (session.UploadScope != Guid.Empty && session.CashTotal is int total)
            {
                var credit = OwnSaves.Ledger.Get(session.UploadScope);
                if (total != credit.Cash)
                {
                    var economy = OwnSaves.Economy;
                    long money = (long)economy.Money + total - credit.Cash;
                    economy.Money = (int)Math.Max(0, Math.Min(int.MaxValue, money));
                    credit.Cash = total;
                    economy.SetDirty();
                    OwnSaves.Ledger.SetDirtyAndSave();
                }
            }
            if (session.RewardId == Guid.Empty) return;
            var paid = OwnSaves.Ledger.Get(session.RewardId);
            var earned = session.Earned;
            int meat = Math.Max(0, earned.Meat - paid.Meat), metal = Math.Max(0, earned.Metal - paid.Metal),
                mustard = Math.Max(0, earned.Mustard - paid.Mustard);
            if ((meat | metal | mustard) != 0)
            {
                paid.Meat += meat;
                paid.Metal += metal;
                paid.Mustard += mustard;
                OwnSaves.Ledger.SetDirty();
                EconomyManager.AddCurrency(new Currencies { Meat = meat, Metal = metal, Mustard = mustard });
            }
            int xp = session.EarnedXP - paid.Experience;
            // A level-up needs the game's own reward display to be loaded.
            if (xp > 0 && Singleton<ExperienceManager>.I && Singleton<ActivityTracker>.I)
            {
                paid.Experience += xp;
                OwnSaves.Ledger.SetDirty();
                ExperienceManager.AwardExperience(xp);
            }
        }
    }
}
