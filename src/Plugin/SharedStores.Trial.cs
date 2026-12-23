using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private long started, releaseUntil;
        private uint target, product, delivered;
        private bool collected;
        private Store trialShop;
        private StoreCheckOut movedTill;
        private Vector3 originalPoint;
        private Quaternion originalTurn;
        private int originalCount;
        private int price, solo;
        private bool funded;
        private readonly bool starterCheckout;
        private const string StarterProduct = "extref://footlong.base/M3TrenchKnife";
        private Dictionary<uint,CampaignStock.Box> unsold;
        private ulong projectedBuyer;
        private readonly bool handheld;
        private long scanAt;
        private TrackedPose initial;
        public bool Verified { get; private set; }
        public bool Testing => trial && !Verified;
        private bool SplitPurchase => trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SPLIT_PURCHASE") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "write";
        private Dictionary<uint,Guid> paidItems;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (delivered != 0)
            {
                var parcel = shared.States().FirstOrDefault(x => x.Id == delivered);
                var hand = parcel.Pose;
                if (!hand.IsValid) return shared.Request(frame,false,false);
                var eye = new TrackedPose(hand.X,hand.Y+.1f,hand.Z,0,0,0,1);
                return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,eye,hand,hand),
                    false,!collected && now >= releaseUntil);
            }
            if (target == 0)
            {
                var offer = starterCheckout
                    ? shared.States().SingleOrDefault(x => x.Stock.Price > 0 && x.Stock.Quantity == 1 &&
                        shared.Catalog.TryGetValue(x.Stock.Product,out var item) && item.RefId.ToString() == StarterProduct)
                    : shared.States().FirstOrDefault(x => x.Stock.Price > 0);
                if (offer.Id == 0) return shared.Request(frame,false,false);
                initial = offer.Pose;
                target = offer.Id;
                product = offer.Stock.Product;
                price = offer.Stock.Price;
                releaseUntil = now+400;
                Debug.Log($"[Store] Reaching box={target} product={product} price={price}");
            }
            if (!funded && session.LocalBalance == price)
            {
                funded = true;
                releaseUntil = now+350;
            }
            var state = shared.States().FirstOrDefault(x => x.Id == target);
            var p = state.Pose;
            if (!p.IsValid) p = initial;
            var head = new TrackedPose(p.X,p.Y+.05f,p.Z,0,0,0,1);
            var left = p;
            if (handheld && now >= releaseUntil && state.Owner == session.LocalId && !shared.Retired(target))
            {
                var till = tills.First(x => x.type == StoreCheckOut.Type.Handheld);
                var view = shared.DisplayedBox(target);
                var volume = (Volume)scanVolume.GetValue(till);
                var code = view.barCodePoints[0];
                var root = view.gameObject.transform;
                var facing = code.WorldRotation(root)*Vector3.forward;
                var turn = Quaternion.FromToRotation(till.transform.forward,-facing);
                var center = volume.shape == Volume.Shape.Box ? volume.boxBounds.center : volume.shapeCenter;
                var origin = code.WorldPosition(root) - turn*(volume.transform.TransformPoint(center)-till.transform.position);
                var q = turn*till.transform.rotation;
                left = new TrackedPose(origin.x,origin.y,origin.z,q.x,q.y,q.z,q.w);
                if (scanAt == 0) scanAt = now+400;
                if (now >= scanAt)
                {
                    scanAt = now+1200;
                    Debug.Log($"[Store] Handheld requested={RequestScan(till,left)} distance={Vector3.Distance(origin,root.position)}");
                }
            }
            else scanAt = 0;
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,p),false,now >= releaseUntil);
        }

        private void Inspect()
        {
            if (started == 0) { started = now; solo = EconomyManager.CurrentMoney; }
            if (now-started > 20000) throw new TimeoutException($"Store trial stalled box={target} funded={funded} price={price}");
            if (!guest && target == 0)
            {
                foreach (var box in stock)
                {
                    if (!box || !box.Shape.gameObject) continue;
                    var item = box.GetComponent<Interactable>();
                    ulong buyer = shared.CurrentHolder(item,now);
                    if (buyer == 0 || buyer == session.LocalId) continue;
                    target = shared.LooseId(item);
                    trialShop = box.store;
                    originalCount = stock.Count(x => x && x.store == trialShop);
                    if (!shared.Catalog.TryGetId(box.Contents,out product)) throw new InvalidOperationException("Missing product.");
                    price = box.PriceWithDiscount;
                    if (starterCheckout)
                    {
                        if (target == 0 || !HostManaged(trialShop) || MerchantBit(trialShop) != 2 ||
                            !HostShopLifetime.ReadyForSales || !HostShopLifetime.AllowsCheckout(trialShop) ||
                            box.Contents.RefId.ToString() != StarterProduct || price <= 0 || box.ContentsQuantity != 1 ||
                            hidden.Any(x => x && x.store == trialShop) || records.Reopen().Deliveries.Count != 0 ||
                            originalCount < 2 || Rule(trialShop) == CampaignStock.Restock.Always)
                            throw new InvalidOperationException("Expected a projected Starter knife on persistent shelves.");
                        projectedBuyer = buyer;
                        unsold = shelves.Where(p => p.Key && p.Key.store == trialShop && p.Key != box)
                            .ToDictionary(p => shared.LooseId(p.Key.GetComponent<Interactable>()),p => p.Value);
                        if (unsold.Count != originalCount - 1 || unsold.ContainsKey(0))
                            throw new InvalidOperationException("Missing Starter shelf identity.");
                    }
                    if (handheld) break;
                    var till = tills.First(x => x.store == box.store && x.type == StoreCheckOut.Type.Static);
                    Debug.Log("[Store] Host counters " + string.Join(" ",tills.Where(x => x && x.type == StoreCheckOut.Type.Static).Select(x => $"{x.isActiveAndEnabled}{ScanPoint(x)}")));
                    movedTill = till;
                    originalPoint = till.transform.position;
                    originalTurn = till.transform.rotation;
                    var volume = (Volume)AccessTools.Field(typeof(StoreCheckOut),"scanVolume").GetValue(till);
                    var code = box.Shape.barCodePoints[0];
                    var shape = box.Shape.gameObject.transform;
                    var facing = code.WorldRotation(shape)*Vector3.forward;
                    till.transform.rotation = Quaternion.FromToRotation(till.transform.forward,-facing)*till.transform.rotation;
                    var center = volume.shape == Volume.Shape.Box ? volume.boxBounds.center : volume.shapeCenter;
                    till.transform.position += code.WorldPosition(shape)-volume.transform.TransformPoint(center);
                    Debug.Log($"[Store] Testing box={target} product={product} price={price} aligned={Matches(till,box)} denied={box.store.DisallowCheckout()}");
                    break;
                }
            }
            // The host's trial brings its counter to the box. Do the same here.
            if (guest && !handheld && !movedTill && target != 0 && shared.States().Any(x => x.Id == target && x.Owner == session.LocalId))
            {
                var state = shared.States().First(x => x.Id == target);
                movedTill = tills.First(x => x && x.isActiveAndEnabled && x.type == StoreCheckOut.Type.Static);
                Debug.Log("[Store] Guest counters " + string.Join(" ",tills.Where(x => x && x.type == StoreCheckOut.Type.Static).Select(x => $"{x.isActiveAndEnabled}{ScanPoint(x)}")));
                movedTill.transform.position += new Vector3(state.Pose.X,state.Pose.Y,state.Pose.Z)-ScanPoint(movedTill);
            }
            if (!funded || session.LocalBalance != 0 || (guest ? !shared.Retired(target) : shared.FindBody(target) != null)) return;
            var products = shared.States().Where(x => x.Content == product).ToArray();
            if (products.Length == 0) return;
            if (SplitPurchase)
            {
                if (products.Length < 2) return;
                if (products.Length != 2 || EconomyManager.CurrentMoney != solo)
                    throw new InvalidOperationException("Unexpected split purchase.");
                if (guest)
                {
                    // Request just one product even if the snapshots arrive in reverse order.
                    if (delivered == 0)
                    {
                        delivered = products[0].Id;
                        // Retiring the purchased box gates reuse of its grip until release.
                        releaseUntil = now + 300;
                        Debug.Log($"[Store] Releasing box before reaching product={delivered}");
                    }
                    return;
                }
                if (parcels.Count == 2) return;
                var taken = products.Single(x => x.Owner == session.Tracks.Keys.Single());
                var left = products.Single(x => x.Owner == 0);
                var receipt = records.Reopen().Deliveries.Single();
                if (receipt.Product != product || receipt.Id != paidItems[left.Id] ||
                    parcels.Single().Value != receipt.Id || shared.LooseId(parcels.Single().Key) != left.Id ||
                    wallets.Balance(taken.Owner) != 0)
                    throw new InvalidOperationException("Partial pickup retired the wrong receipt or changed payment.");
                Verified = true;
                Debug.Log($"[Store] PASS guest collected {paidItems[taken.Id]:N}, outstanding {receipt.Id:N}");
                Signal("taken",paidItems[taken.Id].ToString("N"));
                Signal("committed",receipt.Id.ToString("N")+" "+product);
                return;
            }
            if (products.Length != 1 || EconomyManager.CurrentMoney != solo)
                throw new InvalidOperationException($"Incorrect delivery count={products.Length}");
            if (delivered == 0)
            {
                delivered = products[0].Id;
                releaseUntil = now+300;
            }
            if (products[0].Id != delivered) throw new InvalidOperationException("Purchased item changed identity.");
            if (products[0].Owner != 0 && (guest ? products[0].Owner == session.LocalId : products[0].Owner != session.LocalId)) collected = true;
            if (!collected || products[0].Owner != 0) return;
            if (!guest) VerifyReload();
            else if (session.Guard.Pay(price,now) != price) throw new InvalidOperationException("The guest's save would refuse this purchase.");
            Debug.Log($"[Store] PASS checkout box={target} product={product} item={products[0].Id} price={price}");
            Verified = true;
        }

        private void VerifyReload()
        {
            if (movedTill) movedTill.transform.SetPositionAndRotation(originalPoint,originalTurn);
            if (starterCheckout)
            {
                // Keep native stock hidden until the regular disconnect observer runs.
                for (int i=0;i<2;i++)
                {
                    if (!RefreshHostShops()) throw new InvalidOperationException("Lost host shop readiness.");
                    var disk = records.Reopen();
                    disk.RequireClean();
                    var saved = disk.Read(Key(trialShop))?.ToList();
                    if (saved == null || saved.Count != unsold.Count || disk.Deliveries.Count != 0 || parcels.Count != 0 ||
                        wallets.Account(projectedBuyer).Balance != 0 || wallets.Balance(session.LocalId) != 0 ||
                        stock.Count(x => x && x.store == trialShop) != unsold.Count)
                        throw new InvalidOperationException("Projected sale did not persist.");
                    foreach (var pair in unsold)
                    {
                        var body = shared.FindBody(pair.Key);
                        if (!body || !body.TryGetComponent<StoreBox>(out var box) || box.store != trialShop ||
                            !stock.Contains(box) || !shelves.TryGetValue(box,out var current) ||
                            !current.Equals(pair.Value) || !saved.Remove(pair.Value))
                            throw new InvalidOperationException("Starter shelf changed on repeat refresh.");
                    }
                }
                Debug.Log($"[ShopSale] PASS Starter before={originalCount} after={unsold.Count} reopens=2 receipts=0");
                return;
            }
            var originals = hidden.Where(x => x && x.store == trialShop).ToArray();
            var expected = shelves.Where(pair => pair.Key && pair.Key.store == trialShop)
                .Select(pair => pair.Value).ToList();
            if (originals.Length != originalCount || expected.Count != originalCount-1 ||
                originals.Any(x => x.Purchased || x.gameObject.activeSelf))
                throw new InvalidOperationException("Unexpected native or co-op stock after purchase.");
            RestoreSolo(true);
            if (originals.Any(x => !x || !x.gameObject.activeSelf || x.Purchased))
                throw new InvalidOperationException("Solo stock changed.");
            records.ReloadTrial();
            if (records.Deliveries.Count != 0 || parcels.Count != 0)
                throw new InvalidOperationException("Collected product still marked for delivery.");
            RefreshStock();
            RefreshStock();
            var rule = Rule(trialShop);
            bool reset = rule == CampaignStock.Restock.Always ||
                rule == CampaignStock.Restock.SoldOut && expected.Count == 0;
            int count = stock.Count(x => x && x.store == trialShop);
            if (count != (reset ? originalCount : expected.Count) || originals.Any(x => x.gameObject.activeSelf))
                throw new InvalidOperationException("Store reload count mismatch.");
            if (!reset)
                foreach (var pair in shelves)
                    if (pair.Key.store == trialShop && !expected.Remove(pair.Value))
                        throw new InvalidOperationException("Unexpected restored product, price or shelf.");
            Debug.Log($"[Store] PASS reload rule={rule} original={originalCount} remaining={count} solo intact");
        }

        private void Rejected(StoreBox box,ulong buyer,int amount)
        {
            if (funded || amount <= 0 || wallets.Balance(buyer) != 0 || box.Purchased ||
                !wallets.Deposit(buyer,uint.MaxValue-3,amount)) throw new InvalidOperationException("Unexpected store rejection.");
            funded = true;
            Debug.Log("[Store] PASS insufficient funds rejected");
        }

        private bool interrupted, retried;

        // Simulate a fall and recovery before the delayed scan commits, while
        // deliberately keeping the same box, grip and pose for the retry.
        private void CheckDelayedScan(Squad.Member member,ulong buyer,int amount,StoreBox box)
        {
            if (wallets.Balance(buyer) != amount || member.Phase != Life.Standing)
                throw new InvalidOperationException("Expected a funded standing buyer.");
            if (interrupted)
            {
                if (box.Purchased || parcels.Count != 0 || records.Reopen().Deliveries.Count != 0 ||
                    wallets.Account(buyer).Balance != amount || shared.LooseId(box.GetComponent<Interactable>()) != target)
                    throw new InvalidOperationException("Interrupted scan changed stock or charged the buyer.");
                if (starterCheckout)
                {
                    if (buyer != projectedBuyer || Checkout(movedTill,box,buyer).MoveNext())
                        throw new InvalidOperationException("Repeated scan accepted during checkout.");
                    Debug.Log("[ShopSale] PASS repeated pending scan refused");
                }
                retried = true;
                Debug.Log("[Store] PASS fresh scan after interrupted checkout with wallet and stock intact");
                return;
            }
            float health = member.Health;
            member.Damage(member.Maximum);
            bool denied = !session.CanInteract(buyer);
            member.Revive();
            member.Health = health;
            if (!denied || !session.CanInteract(buyer))
                throw new InvalidOperationException("Buyer interaction state did not follow the fall.");
            interrupted = true;
            Debug.Log("[Store] Interrupted funded scan before debit.");
        }

        private void Bought(ulong buyer,int amount)
        {
            if (!retried || !funded || amount != price || buyer == session.LocalId || wallets.Balance(buyer) != 0)
                throw new InvalidOperationException("Incorrect buyer.");
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "write")
            {
                if (SplitPurchase)
                {
                    paidItems = parcels.ToDictionary(pair => shared.LooseId(pair.Key),pair => pair.Value);
                    var saved = records.Reopen().Deliveries;
                    if (paidItems.Count != 2 || paidItems.ContainsKey(0) || saved.Count != 2 ||
                        saved.Any(unit => unit.Product != product || !paidItems.ContainsValue(unit.Id)))
                        throw new InvalidOperationException("Missing paid batch.");
                    return;
                }
                Verified = true;
                var sale = records.Deliveries.Single();
                if (sale.Product != product || parcels.Count != 1) throw new InvalidOperationException("Missing paid product.");
                Debug.Log($"[Store] Committed before pickup {sale.Id:N} product={product} price={price}");
                Signal("committed",sale.Id.ToString("N")+" "+product);
                return;
            }
            // Forget every spawned product before the first item broadcast, then
            // rebuild the public pickup entirely from the committed slot.
            var expected = records.Deliveries.Single();
            if (starterCheckout && (expected.Shop != Key(trialShop) || expected.Product != product ||
                records.Reopen().Deliveries.Single().Id != expected.Id || buyer != projectedBuyer))
                throw new InvalidOperationException("Wrong Starter sale receipt.");
            ClearParcels();
            records.ReloadTrial();
            RestoreParcels(trialShop);
            RestoreParcels(trialShop);
            if (parcels.Count != 1 || parcels.Values.Single() != expected.Id ||
                records.Deliveries.Single().Product != product || wallets.Balance(buyer) != 0)
                throw new InvalidOperationException("Uncollected sale recovery failed.");
            Debug.Log("[Store] PASS uncollected sale restored once before pickup.");
        }
    }
}
