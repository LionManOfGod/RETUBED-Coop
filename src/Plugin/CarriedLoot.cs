using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // The game counts loot for work orders that somebody walks out with, not only what goes up a tube. It asks
    // its own player only. So each guest keeps the host told what loot they wear and have in pockets and bags, and the host counts it
    // when everybody leaves alive. A report at the exit itself would arrive after the host has left.
    internal static class CarriedLoot
    {
        private static readonly Dictionary<ulong, string[]> reports = new Dictionary<ulong, string[]>();
        internal static Action<ulong, IReadOnlyList<ItemDef>> Credit;
        internal const int Max = 400;

        internal static void Clear() { reports.Clear(); Credit = null; }

        // Guest: every piece of loot on this player, with what is inside bags and pockets. As Facility.ScanExtractedItemRecursive.
        internal static string[] Mine(Player player)
        {
            var seen = new HashSet<SerializableObjectRoot>();
            var found = new List<string>();
            void Look(GameObject root)
            {
                foreach (var part in root.GetComponentsInChildren<SerializableObjectRoot>())
                {
                    if (!seen.Add(part)) continue;
                    if (part.ScoreableLoot && part.ItemDef.TryGetAsset(out var kind) && kind) found.Add(kind.RefId.RefId);
                    if (part.TryGetComponent<Wearable>(out var worn) && worn.pockets != null)
                        foreach (var pocket in worn.pockets) if (pocket && pocket.Occupied && pocket.GetMainStored() is { } inside && inside) Look(inside.gameObject);
                    if (part.TryGetComponent<Bag>(out var bag) && bag.storageGrids != null)
                        foreach (var storage in bag.storageGrids) foreach (var inside in storage.grid.GetStored().ToArray()) if (inside) Look(inside.gameObject);
                }
            }
            foreach (var item in player.GetAllStorables().ToArray())
                if (item && !(item.GetComponent<Interactable>() is { } thing && thing && (LevelRecycler.IsActivePreview(thing) || Handovers.Echo(thing)))) Look(item.gameObject);
            found.Sort(StringComparer.Ordinal);
            return found.Take(Max).ToArray();
        }

        internal static byte[] Pack(string[] loot) => Encoding.UTF8.GetBytes(string.Join("\n", loot));

        internal static void Told(ulong player, byte[] data, int from)
        {
            reports[player] = Encoding.UTF8.GetString(data, from, data.Length - from).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(Max).ToArray();
        }

        // Host, just before leaving. A trial does it earlier as well.
        internal static int Reported => reports.Values.Sum(r => r.Length);

        internal static void Leave(bool alive, bool again = false)
        {
            var credit = Credit;
            var told = reports.ToArray();
            if (!again) Clear();
            if (!alive || credit == null) return;
            foreach (var (player, loot) in told.Select(t => (t.Key, t.Value)))
            {
                if (loot.Length == 0) continue;
                var wanted = new HashSet<string>(loot);
                var defs = new Dictionary<string, ItemDef>();
                foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>()) if (def && wanted.Contains(def.RefId.RefId)) defs[def.RefId.RefId] = def;
                var items = loot.Where(defs.ContainsKey).Select(l => defs[l]).ToArray();
                try { credit(player, items); }
                catch (Exception error) { Debug.LogWarning("[Orders] Could not count carried loot. " + error); continue; }
                Debug.Log($"[Orders] Player={player} carried out {items.Length} of {loot.Length} pieces of loot.");
            }
        }
    }
}
