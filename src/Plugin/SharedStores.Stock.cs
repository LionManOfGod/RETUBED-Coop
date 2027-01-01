using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private static readonly System.Reflection.FieldInfo inventory = AccessTools.Field(typeof(Store),"boxesForSale");
        private static readonly System.Reflection.FieldInfo packaging = AccessTools.Field(typeof(Store),"boxDef");
        private readonly HashSet<StoreBox> hidden = new HashSet<StoreBox>();
        private readonly HashSet<Store> opened = new HashSet<Store>();
        private readonly HashSet<Store> restored = new HashSet<Store>();
        private readonly Dictionary<StoreBox,CampaignStock.Box> shelves = new Dictionary<StoreBox,CampaignStock.Box>();
        private readonly CampaignStock records;

        private static CampaignStock.Restock Rule(Store shop) => shop.storeDef.GetAsset().restockWhen switch
        {
            StoreDef.RestockWhen.Always => CampaignStock.Restock.Always,
            StoreDef.RestockWhen.AfterCompletingFacilityLevel => CampaignStock.Restock.AfterLevel,
            StoreDef.RestockWhen.AfterSoldOut => CampaignStock.Restock.SoldOut,
            StoreDef.RestockWhen.Never => CampaignStock.Restock.Never,
            _ => throw new InvalidDataException("Unknown shop restock rule.")
        };

        private static string Key(Store shop) => shop.storeDef.RefId.ToString();

        // Host: whoever comes home from a raid, dead or alive, finds the shops as after any other level.
        // The game does it itself when somebody gets out, but not when everybody died.
        internal static int Restocked;
        private void RestockAfterRaid()
        {
            if (!RaidMode.Visited || records == null) return;
            RaidMode.Visited = false;
            int before = records.LevelStockCount;
            records.CompletedLevel();
            Restocked += before;
            Debug.Log($"[Store] Back from a raid. {before} shops restock.");
        }

        private void RefreshStock()
        {
            foreach (var shop in Present.All<Store>())
            {
                if (!shop.isActiveAndEnabled || !shop.storeDef.TryGetAsset(out _)) continue;
                RestoreParcels(shop);
                if (guestShops?.Owns(shop) == true || HostManaged(shop)) continue;
                var native = (List<StoreBox>)inventory.GetValue(shop);
                if (!guest && !session.Playing && opened.Add(shop) && Rule(shop) != CampaignStock.Restock.Always &&
                    records.Read(Key(shop)) is IReadOnlyList<CampaignStock.Box> saved)
                {
                    restored.Add(shop);
                    foreach (var entry in saved) Place(shop,entry);
                    Debug.Log($"[Store] Restored {Key(shop)} boxes={saved.Count}");
                }
                foreach (var box in native)
                {
                    if (!box || !box.Purchasable || box.Purchased || !box.Contents || hidden.Contains(box) ||
                        !box.isActiveAndEnabled || box.GetComponent<Interactable>().IsBeingHeld) continue;
                    if (!guest && !restored.Contains(shop))
                    {
                        if (!shared.Catalog.TryGetId(box.Contents,out var product)) continue;
                        var p = shop.transform.InverseTransformPoint(box.transform.position);
                        var q = Quaternion.Inverse(shop.transform.rotation)*box.transform.rotation;
                        var entry = new CampaignStock.Box(new ItemState.Offer(product,box.ContentsQuantity,box.Price),
                            new TrackedPose(p.x,p.y,p.z,q.x,q.y,q.z,q.w),box.storeSectionID ?? "");
                        Place(shop,entry);
                    }
                    hidden.Add(box);
                    box.gameObject.SetActive(false);
                }
            }
        }

        private void Place(Store shop,CampaignStock.Box entry)
        {
            if (!shared.Catalog.TryGetValue(entry.Offer.Product,out var product) || !product.HasProperty<ItemSellableDef>())
                throw new InvalidDataException("Saved shop product is unavailable.");
            var def = (ExternalReference<ItemDef>)packaging.GetValue(shop);
            var p = entry.Shelf;
            var position = shop.transform.TransformPoint(new Vector3(p.X,p.Y,p.Z));
            var rotation = shop.transform.rotation*new Quaternion(p.Qx,p.Qy,p.Qz,p.Qw);
            var obj = Items.SpawnItem(def.GetAsset(),position,rotation);
            try
            {
                var copy = obj.GetComponent<StoreBox>();
                copy.store = shop;
                copy.storeSectionID = entry.Section;
                copy.customPrice = entry.Offer.Price;
                copy.SetContents(product,SplitPurchase ? 2 : entry.Offer.Quantity);
                if (!shared.StockBox(copy)) throw new InvalidOperationException("Unable to share co-op store box.");
                stock.Add(copy);
                shelves.Add(copy,entry);
            }
            catch
            {
                if (obj) Object.Destroy(obj);
                throw;
            }
        }

        private bool PersistSale(StoreBox sold,ulong buyer,int price,List<GameObject> made = null)
        {
            if (session.Playing) return price == 0 || wallets.Withdraw(buyer,price,() => true);
            var shop = sold.store;
            var remaining = shelves.Where(pair => pair.Key && pair.Key != sold && pair.Key.store == shop)
                .Select(pair => pair.Value).ToArray();
            var rule = Rule(shop);
            if (!shared.Catalog.TryGetId(sold.Contents,out uint product)) return false;
            string key = Key(shop);
            // A fresh shop may have no disk record. Preserve the exact roll
            // before a first debit so recovery cannot reroll the refunded box.
            if (price > 0 && rule != CampaignStock.Restock.Always && records.Read(key) == null)
            {
                if (!shelves.ContainsKey(sold)) return false;
                records.Save(key,rule,shelves.Where(pair => pair.Key && pair.Key.store == shop)
                    .Select(pair => pair.Value).ToArray());
            }
            if (made == null) return records.Purchase(wallets,buyer,buyer == session.LocalId,price,key,rule,remaining);
            var batch = new CampaignStock.Delivery[made.Count];
            for (int i=0;i<batch.Length;i++)
            {
                var t = made[i].transform;
                var p = shop.transform.InverseTransformPoint(t.position);
                var q = Quaternion.Inverse(shop.transform.rotation)*t.rotation;
                batch[i] = new CampaignStock.Delivery(Guid.NewGuid(),key,product,
                    new TrackedPose(p.x,p.y,p.z,q.x,q.y,q.z,q.w));
            }
            Action staged = null;
            if (trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CHECKOUT_WRITE") == "1")
                staged = PrepareInterruptedSale(shop,buyer,price,batch.Single());
            if (!records.Purchase(wallets,buyer,buyer == session.LocalId,price,key,rule,remaining,batch,staged)) return false;
            for (int i=0;i<batch.Length;i++) Track(made[i].GetComponent<Interactable>(),batch[i].Id);
            return true;
        }

        private void RestoreSolo(bool reload = false)
        {
            IncludeGuestShopTills();
            IncludeHostShopTills();
            // Unity does not send OnTriggerExit for destroyed colliders.
            // Drop outstanding overlaps before giving control back to solo.
            foreach (var till in tills)
                if (till && till.type == StoreCheckOut.Type.Static)
                {
                    var nearby = (List<StoreBox>)AccessTools.Field(typeof(StoreCheckOut),"nearbyBoxes").GetValue(till);
                    nearby.RemoveAll(box => !box || hidden.Contains(box) || stock.Contains(box) || !box.isActiveAndEnabled);
                }
            foreach (var box in stock)
                if (box)
                {
                    var item = box.GetComponent<Interactable>();
                    if (reload) { shared.Consume(item); continue; }
                    if (item && item.IsBeingHeld) item.ForceDrop();
                    box.gameObject.SetActive(false);
                    Object.Destroy(box.gameObject);
                }
            foreach (var box in hidden)
            {
                if (guest ? RestoreGuestBox(box) : RestoreHostBox(box)) box.gameObject.SetActive(true);
                else if (guestOwners.ContainsKey(box) || hostOriginals.ContainsKey(box))
                    HubShopRuntime.MerchantLost();
            }
            guestOwners.Clear();
            GuestShopsReady = false;
            hostOriginals.Clear();
            hostRolls.Clear();
            hostPublished.Clear();
            hidden.Clear();
            restored.Clear();
            opened.Clear();
            stock.Clear();
            shelves.Clear();
        }
    }
}
