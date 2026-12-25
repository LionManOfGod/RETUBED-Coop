using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    // What this player lets others do.
    internal static class Sharing
    {
        internal enum Who { NoOne, Friends, Anyone }
        internal const int Stash = 0, Items = 1, Upgrades = 2, Spawner = 3, Gear = 4, Uses = 5;
        // This is for the Hub. In a run everybody shares what is there.
        internal static readonly Who[] Allowed = Enumerable.Repeat(Who.Friends, Uses).ToArray();
        internal static Func<ulong, bool> IsFriend;
        internal static string With = "";

        // A guest hears the others only through the host, who could speak for them. So the host has to be allowed too.
        internal static ulong Host;

        internal static bool May(int use, ulong id) => One(use, id) && (Host == 0 || Host == id || One(use, Host));
        private static bool One(int use, ulong id) =>
            Allowed[use] == Who.Anyone || Allowed[use] == Who.Friends && IsFriend?.Invoke(id) == true;
    }

    // A guest's own things that went to other players. The host only says that somebody kept
    // one, and nothing proves it. So the record stays in this save, and its owner can have it back.
    internal sealed class TakenItems : VersionedJsonSaveComponent
    {
        internal sealed class Entry
        {
            [JsonProperty] internal string Id, Name, With, Item;
            // The parts that have not come home yet.
            [JsonProperty] internal List<int> Seeds = new List<int>();
            // Put down in a run that is not over. Dying there loses it, as it does alone.
            [JsonProperty] internal bool Run;
        }

        internal const int Max = 60;
        protected override int Version => 0;
        [JsonProperty] internal List<Entry> Entries { get; } = new List<Entry>();
        internal static int Added { get; private set; }

        internal static TakenItems Own => SaveManager.CurrentProfile.GetOrCreateComponent<TakenItems>(OwnSaves.Namespace, "Taken");
        private static bool Ready => OwnSaves.Active && SaveManager.CurrentProfileIndex >= 0;

        // Writes nothing to disk yet. Whoever removes the item saves both together.
        internal static void Add(CompoundObjectState item, bool run)
        {
            if (!Ready || item?.Objects == null || item.Objects.Count == 0) return;
            item.GridSize = Vector2Int.Max(item.GridSize, Vector2Int.one);
            var own = Own;
            var seeds = item.Objects.Select(o => o.InstanceSeed).Where(s => s != 0).Distinct().ToList();
            own.Entries.RemoveAll(e => e.Seeds.Count != 0 && e.Seeds.All(seeds.Contains)); // An older state of the same thing.
            own.Entries.Add(new Entry
            {
                Id = Guid.NewGuid().ToString("N"), Name = NameOf(item), With = Sharing.With, Seeds = seeds, Run = run,
                Item = Convert.ToBase64String(OwnSaves.Pack(JsonConvert.SerializeObject(item, SaveManager.GetJsonSettings())))
            });
            if (own.Entries.Count > Max) own.Entries.RemoveRange(0, own.Entries.Count - Max);
            own.SetDirty();
            Added++;
            Debug.Log("[Taken] Kept a record of " + own.Entries[own.Entries.Count - 1].Name + ".");
        }

        private static string NameOf(CompoundObjectState item)
        {
            if (!item.Objects[0].ItemDef.TryGetAsset<ItemDef>(out var def)) return "Item";
            return def.TryGetProperty<ItemSpawnerDef>(out var shown) && !string.IsNullOrEmpty(shown.ItemName) ? shown.ItemName : def.name.Replace('_', ' ');
        }

        // These parts are with their owner again.
        internal static void Home(IEnumerable<int> seeds)
        {
            if (!Ready) return;
            var own = Own;
            if (own.Entries.Count == 0) return;
            var back = new HashSet<int>(seeds);
            bool changed = false;
            foreach (var entry in own.Entries.ToArray())
            {
                if (entry.Seeds.RemoveAll(back.Contains) == 0) continue;
                changed = true;
                if (entry.Seeds.Count == 0) own.Entries.Remove(entry);
            }
            if (changed) own.SetDirty();
        }

        internal static void Home(CompoundObjectState item)
        {
            if (item?.Objects != null) Home(item.Objects.Select(o => o.InstanceSeed));
        }

        // The run is over. What was put down in it is lost with its owner.
        internal static void EndRun(bool alive)
        {
            if (!Ready || !Own.Entries.Any(e => e.Run)) return;
            var own = Own;
            if (!alive) own.Entries.RemoveAll(e => e.Run);
            foreach (var entry in own.Entries) entry.Run = false;
            own.SetDirtyAndSave();
            Debug.Log($"[Taken] The run is over. alive={alive} kept={own.Entries.Count}");
        }

        // Both changes reach the disk in the same save.
        internal static bool TakeBack(Entry entry)
        {
            var own = Own;
            int at = own.Entries.IndexOf(entry);
            if (at < 0) return false;
            CompoundObjectState item;
            try { item = OwnSaves.Unpack(Convert.FromBase64String(entry.Item)); }
            catch (Exception error) { Debug.LogWarning("[Taken] Could not read an item. " + error.Message); return false; }
            own.Entries.RemoveAt(at);
            own.SetDirty();
            if (OwnSaves.Store(new Guid(entry.Id), item)) { Debug.Log("[Taken] " + entry.Name + " is back in the inventory."); return true; }
            own.Entries.Insert(at, entry);
            return false;
        }
    }
}
