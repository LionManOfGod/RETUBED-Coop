using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private readonly Dictionary<Store,HostShopRoll> hostRolls = new();
        private readonly HashSet<Store> hostPublished = new();
        private readonly Dictionary<StoreBox,Store> hostOriginals = new();
        private Store[] hostMerchants;
        private uint hostMask;

        // Call after host seller reconciliation and ReloadWorkorders, before
        // ordinary RefreshStock. Include closed roots to protect native stock.
        internal void BindHostShops(HubManager hub,uint mask)
        {
            if (guest || active != this || !hub || !HubShopRuntime.Projecting(session,true) ||
                hub.gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene() ||
                records == null || hostMerchants != null || (mask & ~30u) != 0)
                throw new InvalidOperationException("Invalid host shop binding.");
            hostMerchants = UnityEngine.Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(s => s && s.gameObject.scene == hub.gameObject.scene && MerchantBit(s) != 0).ToArray();
            if (hostMerchants.Length != 4 || hostMerchants.Select(MerchantBit).Distinct().Count() != 4)
                throw new InvalidOperationException("Ambiguous Hub shop definitions.");
            hostMask = mask;
        }

        private static uint MerchantBit(Store shop)
        {
            if (!shop.storeDef.TryGetAsset(out var def)) return 0;
            uint bit = CampaignTravel.RoomBit(def.facilityFlag.RefId);
            if (bit is not (2u or 4u or 8u or 16u)) return 0;
            string id = bit switch { 2u => "Store_Starter", 4u => "StoreHub_1_PocketMeat",
                8u => "StoreHub_2_FashionMeat", _ => "StoreHub_3_HoardingMeat" };
            if (shop.storeDef.RefId != "extref://footlong.base/Store/" + id)
                throw new InvalidOperationException("Unexpected shop for merchant flag.");
            return bit;
        }

        private void IncludeHostShopTills()
        {
            if (hostMerchants == null) return;
            tills = tills.Concat(hostMerchants.Where(s => s).SelectMany(s =>
                s.GetComponentsInChildren<StoreCheckOut>(true))).Where(t => t).Distinct().ToArray();
        }

        private bool HostManaged(Store shop) => hostMerchants != null && hostMerchants.Contains(shop);

        // A null public mask means not ready. Do not run scans, admit interaction
        // or publish a partial decision before every visible shop is complete.
        internal bool RefreshHostShops()
        {
            if (hostMerchants == null) return true;
            if (active != this || !HubShopRuntime.Projecting(session,true))
                throw new InvalidOperationException("Host shop owner or projection lost.");
            records.RequireClean();
            foreach (var shop in hostMerchants)
            {
                if (!shop || shop.isActiveAndEnabled != ((hostMask & MerchantBit(shop)) != 0))
                    throw new InvalidOperationException("Host shop visibility changed during startup.");
                var originals = (List<StoreBox>)inventory.GetValue(shop);
                foreach (var box in originals)
                {
                    if (!box || box.store != shop) throw new InvalidOperationException("Unknown native stock.");
                    if (box.Purchased || !box.Purchasable || !box.gameObject.activeSelf) continue;
                    if (!box.TryGetComponent<Interactable>(out var item) || item.IsBeingHeldOrJointedBodyIsHeld ||
                        item.IsCompoundBody || shared.LooseId(item) != 0) return false;
                    hostOriginals[box] = shop;
                    hidden.Add(box);
                    box.gameObject.SetActive(false);
                }
            }
            var batches = new Dictionary<Store,IReadOnlyList<CampaignStock.Box>>();
            foreach (var shop in hostMerchants)
            {
                if (!shop.isActiveAndEnabled || hostPublished.Contains(shop)) continue;
                if (shop.DisallowCheckout()) throw new InvalidOperationException("Expected a live Hub seller.");
                var rule = Rule(shop);
                var saved = rule == CampaignStock.Restock.Always ? null : records.Read(Key(shop));
                if (saved != null) { batches.Add(shop,saved); continue; } // Includes legitimately empty shelves.
                if (!hostRolls.TryGetValue(shop,out var roll))
                    hostRolls.Add(shop,roll = new HostShopRoll(session,shop,shared.Catalog));
                if (!roll.Ready) return false;
                batches.Add(shop,roll.Stock);
            }
            if (batches.Count == 0) return true;
            foreach (var pair in batches)
            {
                var shop = pair.Key;
                if (hostRolls.ContainsKey(shop) && Rule(shop) != CampaignStock.Restock.Always)
                    records.Save(Key(shop),Rule(shop),pair.Value.ToArray());
            }
            foreach (var pair in batches)
            {
                // Place uses the actual merchant and the existing lease/price
                // validation. An exception must abort startup and dispose all views.
                foreach (var box in pair.Value) Place(pair.Key,box);
                hostPublished.Add(pair.Key);
            }
            return true;
        }

        private bool RestoreHostBox(StoreBox box)
        {
            if (!box || !box.store) return false;
            if (!hostOriginals.TryGetValue(box,out var owner)) return true;
            return owner && owner == box.store && box.Purchasable && !box.Purchased &&
                ((List<StoreBox>)inventory.GetValue(owner)).Contains(box) &&
                box.TryGetComponent<Interactable>(out var item) &&
                !item.IsBeingHeldOrJointedBodyIsHeld && !item.IsCompoundBody;
        }
    }
}
