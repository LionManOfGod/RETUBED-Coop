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

        private static void BeforeGrab(InteractionHand __instance, Interactable __0, out bool __state)
        {
            __state = active != null && __0 && !__instance.HoldingInteractable;
            if (__state && active.desktopGrab) __0.disableHandlingAudio.Set(20);
        }

        // A rejected or interrupted Grab must not retire the public receipt.
        // Keep ATM contact gated until the actual holder has been confirmed.
        private static void AfterGrab(InteractionHand __instance, Interactable __0, bool __state)
        {
            if (__state && active != null && __0 && __instance.IsHoldingSomething &&
                __instance.HoldingInteractable == __0 && !active.Collect(__0)) __0.ForceDrop();
        }

        // A held bundle can scoop another coin without grabbing its root
        // again. Keep the initial Create batch atomic across its AddChild calls.
        [ThreadStatic] private static bool buildingBundle;
        private static void BeginBundle(out bool __state)
        {
            __state = buildingBundle;
            buildingBundle = true;
        }

        private static void EndBundle(bool __state) => buildingBundle = __state;

        private static void AfterScoop(MultiGrabInstance __instance)
        {
            if (!buildingBundle) AfterBundle(__instance);
        }

        // Create can grab an empty root and attach the coins afterwards.
        // Check the finished bundle before any physics or network update.
        private static void AfterBundle(MultiGrabInstance __result)
        {
            if (active == null || !__result || active.parcels.Count == 0) return;
            var root = __result.GetComponent<Interactable>();
            if (root && root.IsBeingHeld && !active.Collect(root)) root.ForceDrop();
        }

        // Only a successful grab can release a delivery. A slot contact must
        // never clear a receipt independently of the holder's wallet write.
        internal bool AwaitingPickup(Interactable item) => parcels.ContainsKey(item);

        private bool Collect(Interactable item)
        {
            if (parcels.Count == 0) return true;
            // A native multi-grab holds its compound root instead of the
            // individual coins. Commit the entire grab in one replacement.
            var bundle = item.GetComponent<MultiGrabInstance>();
            var members = new List<Interactable>();
            if (parcels.ContainsKey(item)) members.Add(item);
            if (bundle)
                foreach (var child in bundle.children)
                    if (child && child.TryGetComponent<Interactable>(out var part) && parcels.ContainsKey(part))
                        members.Add(part);
            if (members.Count == 0) return true;
            try
            {
                if (!records.Collect(members.ConvertAll(member => parcels[member]).ToArray())) return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Store] Pickup delayed until the slot is writable. " + ex.Message);
                return false;
            }
            foreach (var member in members)
            {
                placed.Remove(parcels[member]);
                parcels.Remove(member);
            }
            return true;
        }

        private void Track(Interactable item, Guid id)
        {
            parcels.Add(item,id);
            placed.Add(id);
        }

        internal bool PayCash(ulong player,uint machine,int amount,ItemDef coin,Transform outlet)
        {
            if (!shared.Catalog.TryGetId(coin,out var product)) return false;
            var receipt = Guid.NewGuid();
            Interactable item = null;
            if (!records.PayCash(wallets,player,player == session.LocalId,machine,amount,product,receipt,
                () => shared.StageCash(coin,outlet,out item))) return false;
            Track(item,receipt);
            return true;
        }

        internal bool HasPending => records.Deliveries.Count > placed.Count;

        internal void RestoreCash(uint machine,int amount,ItemDef coin,Transform outlet,bool soleOutlet)
        {
            if (!shared.Catalog.TryGetId(coin,out var product)) return;
            string key = CampaignStock.OutletKey(machine,amount);
            foreach (var unit in records.Deliveries)
            {
                if (placed.Contains(unit.Id) || !unit.MatchesCash(machine,amount,product,soleOutlet)) continue;
                if (shared.StageCash(coin,outlet,out var item) == null) return;
                Track(item,unit.Id);
                if (unit.Shop != key) Debug.Log($"[ATM] Recovered moved outlet amount={amount} product={product}");
                Debug.Log($"[ATM] Restored uncollected cash amount={amount} product={product}");
            }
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
