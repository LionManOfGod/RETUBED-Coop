using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private RetainedGear[] retainedEntries;
        internal static bool RestartStacks => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_STACKS") == "1";

        internal void RestoreRetained(RetainedGear[] entries)
        {
            if (entries == null || retainedEntries != null) return;
            if (entries.Length != Appearance.DropSlots) throw new InvalidOperationException("Invalid retained loadout.");
            var seen = new HashSet<uint>();
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                if (entry.Token == 0 || entry.Token > 1024 || !seen.Add(entry.Token) ||
                    originals.ContainsKey(entry.Token) || weaponOriginals.ContainsKey(entry.Token))
                    throw new InvalidOperationException("Conflicting retained gear token.");
                nextToken = System.Math.Max(nextToken,entry.Token);
            }

            // The host has already excluded shared drops. Never register these
            // local objects with SharedItems, even when they need a floor pickup.
            retainedEntries = (RetainedGear[])entries.Clone();
            var carriers = new Storable[Appearance.PhysicalSlots];
            var facing = Quaternion.Euler(0,player.Head.eulerAngles.y,0);
            var feet = player.Head.position;
            feet.y = player.Playspace.position.y;
            int loose = 0;
            Vector3 Pickup() => feet + facing * new Vector3((loose%5-2)*.15f,.35f+.12f*(loose/10),.42f+.22f*((loose/5)%2));

            for (int i=0; i<carriers.Length; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                if (entry.Snapshot != null || !catalog.TryGetValue(entry.Content,out var def) ||
                    !def.TryGetProperty<ItemWearableDef>(out var wear) || (int)wear.slot != i ||
                    ItemWearableDef.IsCosmetic(wear.slot))
                    throw new InvalidOperationException("Invalid retained wearable.");
                var obj = Items.SpawnItem(def,Pickup(),Quaternion.identity);
                var item = obj ? obj.GetComponent<Storable>() : null;
                if (!SupportedWear(item,i,out var serial))
                {
                    if (obj) { obj.SetActive(false); Object.Destroy(obj); }
                    throw new InvalidOperationException("Unsupported retained wearable.");
                }
                serial.InstanceSeed = entry.Seed;
                tokens.Add(item,entry.Token);
                originals.Add(entry.Token,item);
                var slot = slots[i];
                if (slot && slot.CanStore(item)) slot.Store(item,false);
                if (!slot || slot.GetMainStored() != item) { loose++; continue; }
                carriers[i] = item;
                // Capture the original sources before attaching any child gear.
                carrierPockets[item] = item.GetComponentsInChildren<Pocket>(true);
                if (i == 4) packGrids[item] = item.GetComponentsInChildren<GridStorage>(true);
            }

            for (int i=carriers.Length; i<entries.Length; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                Interactable restored = null;
                if (entry.Snapshot == null || !SpawnPersonal(entry.Content,entry.Snapshot,Pickup(),
                    body => { restored = body; return true; }))
                    throw new InvalidOperationException("Failed to restore retained personal item.");
                weaponTokens.Add(restored,entry.Token);
                weaponOriginals.Add(entry.Token,restored);
                var carrier = (uint)entry.Carrier < carriers.Length ? carriers[entry.Carrier] : null;
                var stored = restored.Root.GetComponent<Storable>();
                if (i >= Appearance.PhysicalSlots+Appearance.Capacity || !stored || !carrier ||
                    !StoreRetained(carrier,stored,entry)) loose++;
            }
            gearAt = 0;
            Debug.Log($"[Rejoin] Restored private gear count={seen.Count} loose={loose}");
        }

        private bool StoreRetained(Storable carrier, Storable item, RetainedGear entry)
        {
            if (entry.Grid)
            {
                if (packGrids.TryGetValue(carrier,out var grids))
                    foreach (var grid in grids)
                        if (grid && grid.DumpStore(item,false)) return true;
                return false;
            }
            // The original pocket index is not transmitted. Prefer the belt's
            // gun holsters for firearms and leave them free for other items.
            var pockets = carrierPockets[carrier];
            foreach (var pocket in pockets.Where(p => p && !p.virtualPocket)
                .OrderByDescending(p => p.Occupied)
                .ThenByDescending(p => p.name.Contains("Holster") == (entry.Snapshot.Gun != null)))
            {
                // CanStore checks stack compatibility and remaining capacity.
                // Merged children live inside the stored wrapper.
                if (pocket.IsHarnessing || !pocket.CanStore(item)) continue;
                pocket.Store(item,false);
                if (item.IsInStorage || (item.interactable.throwable && item.interactable.throwable.IsMultiGrabChild))
                    return true;
            }
            return false;
        }

        internal void CheckRetainedTrial()
        {
            int expected = RestartStacks ? 12 : 8;
            if (retainedEntries == null || retainedEntries.Count(e => e != null) != expected)
                throw new InvalidOperationException($"Expected {expected} retained entries.");
            Gear();
            foreach (int i in new[] {0,2,3,4})
            {
                var entry = retainedEntries[i];
                if (entry == null || look.WearTokens[i] != entry.Token || look.WearSeeds[i] != entry.Seed ||
                    look.Worn[i] != entry.Content || slots[i].GetMainStored() != originals[entry.Token])
                    throw new InvalidOperationException("Missing retained wearable at slot " + i);
            }
            int pistol = 0, chest = 0, pack = 0, loot = 0;
            var stacks = new Dictionary<int,MultiGrabInstance>();
            foreach (var entry in retainedEntries.Skip(Appearance.PhysicalSlots))
            {
                if (entry == null) continue;
                var body = weaponOriginals[entry.Token];
                var item = body.Root.GetComponent<Storable>();
                int index = Array.IndexOf(pocketRoots,body,0,look.Count);
                if (!item || !item.IsInStorage || index < 0 || entry.Carrier < 0 ||
                    (look.PocketMasks[entry.Carrier] & (1u << index)) == 0 ||
                    entry.Grid != (index >= look.VisibleCount) ||
                    look.Items[index] != entry.Content || weaponTokens[body] != entry.Token)
                    throw new InvalidOperationException("Retained item not in its native carrier.");
                var actual = PrivateExtraction.Capture(body.gameObject,catalog);
                var a = new byte[ExtractedItem.Maximum];
                var b = new byte[ExtractedItem.Maximum];
                if (actual == null || actual.Write(a) != entry.Snapshot.Write(b) || !a.SequenceEqual(b))
                    throw new InvalidOperationException("Retained item seed, ammunition or attachments changed.");
                if (RestartStacks && body.throwable && body.throwable.IsMultiGrabChild)
                {
                    var stack = body.throwable.parentMultiGrab;
                    if (!stack || stack.children.Count != 2 || !stack.children.Contains(body.throwable) ||
                        (stacks.TryGetValue(entry.Carrier,out var prior) && prior != stack))
                        throw new InvalidOperationException("Split or incomplete retained stack.");
                    stacks[entry.Carrier] = stack;
                    Debug.Log($"[Rejoin] Stack seed={actual.Seed} carrier={entry.Carrier} grid={entry.Grid}");
                    continue;
                }
                if (entry.Carrier == 3 && actual.Gun != null && actual.Gun.Chamber != 0 && !actual.Gun.Fired &&
                    actual.Gun.Mounts.Length == 1 && actual.Rounds?.Length == 3) pistol++;
                if (entry.Carrier == 2 && actual.Gun == null && actual.Rounds?.Length == 5) chest++;
                if (entry.Grid && actual.Gun == null && actual.Rounds?.Length == 2) pack++;
                if (entry.Grid && actual.Gun == null && actual.Rounds == null) loot++;
            }
            if (pistol != 1 || chest != 1 || pack != 1 || loot != 1)
                throw new InvalidOperationException("Incomplete retained trial loadout.");
            if (RestartStacks && (stacks.Count != 2 || !stacks.ContainsKey(4) ||
                !(stacks.ContainsKey(3) || stacks.ContainsKey(2))))
                throw new InvalidOperationException("Expected pocket and backpack stacks.");
            Debug.Log($"[Rejoin] PASS restored {expected} private items with populated belt, rig, pack and headwear.");
        }
    }
}
