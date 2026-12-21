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

        // Only independent roots with no mutable component state or inventory
        // can be reconstructed from the catalogue and native instance seed.
        private static bool SimpleWear(Storable item, int slot, out SerializableObjectRoot root)
        {
            root = null;
            return item && item.wearable && item.wearable.Def && (int)item.wearable.Def.slot == slot &&
                !ItemWearableDef.IsCosmetic(item.wearable.Def.slot) && item.interactable &&
                !item.interactable.IsCompoundBody && item.TryGetComponent(out root) &&
                root.Components.Length == 0 && item.GetComponentsInChildren<SerializableObjectRoot>(true).Length == 1 &&
                !item.GetComponentInChildren<Pocket>(true) && !item.GetComponentInChildren<Bag>(true);
        }

        private void RememberWear(int index)
        {
            var slot = slots[index];
            if (!slot || slot.IsHarnessing || look.Worn[index] == 0) return;
            var stored = slot.GetMainStored();
            if (!stored) return;
            if (!tokens.TryGetValue(stored,out uint token))
            {
                if (nextToken >= 1024 || !SimpleWear(stored,index,out _)) return;
                tokens.Add(stored,token=++nextToken);
                originals.Add(token,stored);
            }
            look.WearTokens[index] = token;
            look.WearSeeds[index] = stored.GetComponent<SerializableObjectRoot>().InstanceSeed;
        }

        internal void RemoveWear(uint token)
        {
            if (!originals.TryGetValue(token,out var stored) || !stored) return;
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
            if (!SimpleWear(trialHat,0,out _)) throw new System.InvalidOperationException("Unsupported trial headwear.");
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
            if (!SimpleWear(item,slot,out var root) || !shared.Deploy(item.interactable))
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
