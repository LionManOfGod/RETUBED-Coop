using System;
using System.Collections.Generic;
using System.IO;
using Footlong;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private readonly Dictionary<Interactable,Guid> parcels = new Dictionary<Interactable,Guid>();
        private readonly HashSet<Guid> placed = new HashSet<Guid>();

        private static bool BeforeGrab(InteractionHand __instance, Interactable __0) =>
            active == null || !__0 || __instance.HoldingInteractable || active.Collect(__0);

        private bool Collect(Interactable item)
        {
            if (!parcels.TryGetValue(item,out var id)) return true;
            try
            {
                if (!records.Collect(id)) return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Store] Pickup delayed until the slot is writable. " + ex.Message);
                return false;
            }
            parcels.Remove(item);
            placed.Remove(id);
            return true;
        }

        private void Track(Interactable item, Guid id)
        {
            parcels.Add(item,id);
            placed.Add(id);
        }

        private static void LoadMagazine(GameObject obj, ItemDef def)
        {
            if (def.TryGetProperty<ItemRoundContainerDef>(out var ammo))
                obj.GetComponentInChildren<Magazine>()?.LoadWithRound(ammo.DefaultRound);
        }

        private void RestoreParcels(Store shop)
        {
            if (guest || session.Playing || records.Deliveries.Count == 0) return;
            string key = Key(shop);
            foreach (var unit in records.Deliveries)
            {
                if (unit.Shop != key || placed.Contains(unit.Id) ||
                    !shared.Catalog.TryGetValue(unit.Product,out var def)) continue;
                if (!shared.HasDeliverySpace) return;
                var p = unit.Pose;
                var obj = Items.SpawnItem(def,shop.transform.TransformPoint(new Vector3(p.X,p.Y,p.Z)),
                    shop.transform.rotation * new Quaternion(p.Qx,p.Qy,p.Qz,p.Qw));
                if (!obj) continue;
                var item = obj.GetComponent<Interactable>();
                try
                {
                    LoadMagazine(obj,def);
                    if (!shared.DeliverProduct(item,def)) return;
                    Track(item,unit.Id);
                    Debug.Log($"[Store] Restored uncollected product={unit.Product}");
                }
                finally
                {
                    if (!placed.Contains(unit.Id))
                    {
                        obj.SetActive(false);
                        Object.Destroy(obj);
                    }
                }
            }
        }

        private void ClearParcels()
        {
            foreach (var item in parcels.Keys)
                if (item) shared.Consume(item);
            parcels.Clear();
            placed.Clear();
        }
    }
}
