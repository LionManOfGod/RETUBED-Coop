using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private readonly Dictionary<Storable,uint> tokens = new();
        private readonly Dictionary<uint,Storable> originals = new();
        private uint nextToken;
        private Storable trialHat;

        // A rig is rebuilt empty. Each occupied source pocket needs an
        // independent, successful drop before the host claims the rig.
        private static bool SupportedWear(Storable item, int slot, out SerializableObjectRoot root)
        {
            root = null;
            if (!item || !item.wearable || !item.wearable.Def || (int)item.wearable.Def.slot != slot ||
                ItemWearableDef.IsCosmetic(item.wearable.Def.slot) || !item.interactable ||
                item.interactable.IsCompoundBody || !item.TryGetComponent(out root) ||
                item.GetComponentsInChildren<SerializableObjectRoot>(true).Length != 1 ||
                item.GetComponentInChildren<Bag>(true) || item.GetComponentInChildren<GridStorage>(true)) return false;
            foreach (var component in root.Components)
                if (!(component.Target is Pocket)) return false;
            return true;
        }

        private readonly Dictionary<Storable,Pocket[]> carrierPockets = new();

        private bool TryPocketMask(Storable stored,int slot,out uint mask)
        {
            mask = 0;
            if (!carrierPockets.TryGetValue(stored,out var sources))
            {
                if (!SupportedWear(stored,slot,out _)) return false;
                carrierPockets.Add(stored,sources = stored.GetComponentsInChildren<Pocket>(true));
            }
            foreach (var source in sources)
            {
                if (!source || source.virtualPocket || source.IsHarnessing) return false;
                if (!source.Occupied) continue;
                var entry = source.GetMainStored();
                if (!entry || slot < 2 || slot > 4) return false;
                var root = SharedItems.Primary(entry.interactable);
                if (!root) return false;
                int index = System.Array.IndexOf(pocketRoots,root,0,look.Count);
                if (index < 0 || (mask & (1u << index)) != 0) return false;
                mask |= 1u << index;
            }
            return true;
        }

        private void RememberWear(int index)
        {
            var slot = slots[index];
            if (!slot || slot.IsHarnessing || look.Worn[index] == 0) return;
            var stored = slot.GetMainStored();
            if (!stored || !TryPocketMask(stored,index,out uint mask)) return;
            if (!tokens.TryGetValue(stored,out uint token))
            {
                if (nextToken >= 1024) return;
                tokens.Add(stored,token=++nextToken);
                originals.Add(token,stored);
            }
            look.PocketMasks[index] = mask;
            look.WearTokens[index] = token;
            look.WearSeeds[index] = stored.GetComponent<SerializableObjectRoot>().InstanceSeed;
        }

        internal void RemoveWear(uint token)
        {
            if (!originals.TryGetValue(token,out var stored) || !stored) return;
            if (carrierPockets.TryGetValue(stored,out var sources))
            {
                // A guest may have changed pockets during the outage. Release
                // any new contents locally before retiring the original carrier.
                foreach (var source in sources)
                {
                    if (!source || !source.Occupied) continue;
                    var item = source.GetMainStored();
                    if (!item) continue;
                    source.Remove(item);
                    item.interactable.Root.transform.position = player.Head.position + Vector3.down*.5f;
                }
                if (trialHat && sources.Length > 0)
                    Debug.Log($"[Disconnect] Cleared guest carrier {stored.name}");
                carrierPockets.Remove(stored);
            }
            stored.inStorage?.Remove(stored);
            if (stored.interactable.IsBeingHeld) stored.interactable.ForceDrop();
            stored.gameObject.SetActive(false);
            Object.Destroy(stored.gameObject);
            originals.Remove(token);
            tokens.Remove(stored);
            if (trialHat == stored) Debug.Log("[Disconnect] PASS removed original guest headwear.");
            gearAt = 0;
        }

        internal void EquipDisconnectTrial()
        {
            if (!slots[0].Occupied)
                slots[0].Store(Items.SpawnItem(catalog.TrialItem("extref://footlong.base/SosigHeadwear_HardHat"),
                    player.Head.position+Vector3.up,Quaternion.identity).GetComponent<Storable>(),false);
            trialHat = slots[0].GetMainStored();
            EquipTrialPistol();
            EquipTrialMagazine();
            Gear();
            foreach (int i in new[]{2,3})
            {
                var stored = slots[i].GetMainStored();
                var components = stored.GetComponent<SerializableObjectRoot>().Components;
                Debug.Log($"[Disconnect] Rig slot={i} mask={look.PocketMasks[i]} token={look.WearTokens[i]} components={string.Join(",",System.Array.ConvertAll(components,c => c.Target?.GetType().Name))}");
            }
            if (!SupportedWear(trialHat,0,out _)) throw new System.InvalidOperationException("Unsupported trial headwear.");
        }

        internal bool DropWear(SharedItems shared,int slot,uint content,int seed,TrackedPose head)
        {
            if (content == 0 || !catalog.TryGetValue(content,out var def) ||
                !def.TryGetProperty<ItemWearableDef>(out var wearable) || (int)wearable.slot != slot ||
                ItemWearableDef.IsCosmetic(wearable.slot)) return false;
            var point = new Vector3(head.X,head.Y,head.Z) + Vector3.down*(.1f + .09f*slot);
            var obj = Items.SpawnItem(def,point,Quaternion.identity);
            if (!obj) return false;
            var item = obj.GetComponent<Storable>();
            if (!SupportedWear(item,slot,out var root) || !shared.Deploy(item.interactable))
            {
                Object.Destroy(obj);
                return false;
            }
            root.InstanceSeed = seed;
            Debug.Log($"[Disconnect] Dropped wearable slot={slot} item={def.name} seed={seed}");
            return true;
        }
    }
}
