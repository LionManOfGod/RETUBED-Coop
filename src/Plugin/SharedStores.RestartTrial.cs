using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private bool desktopGrab;
        private int retryFrame;
        private readonly List<Throwable> looseCoins = new List<Throwable>();

        // Start with loose trial coins so Create succeeds even while the
        // delivery file is locked. Only AddChild encounters a receipt.
        private Interactable Scoop(InteractionHand hand,uint content)
        {
            var paid = parcels.Keys.ToArray();
            if (paid.Length != 2 || !shared.Catalog.TryGetValue(content,out var def))
                throw new InvalidOperationException("Expected two outstanding coins.");
            var profile = paid[0].throwable.multiGrabProfile;
            if (!profile || profile.maxItemCount < 3)
                throw new InvalidOperationException("Coin bundle cannot accept a third coin.");
            if (retryFrame == 0)
            {
                foreach (var item in paid)
                {
                    if (shared.StageCash(def,item.transform,out var loose) == null)
                        throw new InvalidOperationException("Could not stage loose trial coin.");
                    looseCoins.Add(loose.throwable);
                }
            }
            // On retry, start with one paid coin and scoop the remaining
            // one. Verify the exact receipt still outstanding between grabs.
            var initial = new List<Throwable> { looseCoins[0],retryFrame == 0 ? looseCoins[1] : paid[0].throwable };
            var bundle = MultiGrabInstance.Create(profile,initial,hand,false);
            if (!bundle || bundle.children.Count != 2 || hand.HoldingInteractable != bundle.GetComponent<Interactable>())
                throw new InvalidOperationException("Initial coin bundle was not held.");
            if (retryFrame != 0 && (parcels.Count != 1 || records.Reopen().Deliveries.Single().Id != parcels[paid[1]]))
                throw new InvalidOperationException("Initial grab retired the wrong receipt.");
            bundle.AddChild(paid[1].throwable,false);
            if (bundle.children.Count != 3 || !bundle.children.Contains(paid[1].throwable))
                throw new InvalidOperationException("Scoop did not attach the outstanding coin.");
            return bundle.GetComponent<Interactable>();
        }

        private string movedKey;

        internal void CheckMovedReceipt(uint machine,uint product,bool spawned)
        {
            var unit = records.Deliveries.Single();
            movedKey ??= unit.Shop;
            if (unit.Shop != movedKey || records.NeedsRecovery || !records.Reopen().Deliveries.Single().Equals(unit) ||
                !unit.MatchesCash(machine,50,product,true) || unit.MatchesCash(machine,50,product,false) ||
                File.ReadAllText(Proof("committed")) != unit.Id.ToString("N")+" "+product ||
                parcels.Count != (spawned ? 1 : 0) || placed.Count != parcels.Count ||
                (spawned && (!placed.Contains(unit.Id) || !parcels.ContainsValue(unit.Id) ||
                    !parcels.Keys.Single().isActiveAndEnabled)) ||
                (!spawned && shared.States().Any(s => s.Content == product)))
                throw new InvalidOperationException("Moved ATM receipt or pickup state changed.");
        }

        internal void ConfirmCashTrial(uint machine,int amount,uint product)
        {
            var saved = records.Reopen().Deliveries;
            int count = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BUNDLE") == "1" ? 2 : 1;
            if (saved.Count != count || parcels.Count != count || saved.Any(p =>
                p.Shop != CampaignStock.OutletKey(machine,amount) || p.Product != product || !parcels.ContainsValue(p.Id)))
                throw new InvalidOperationException("Unexpected cash receipt.");
            string ids = string.Join(",",saved.Select(p => p.Id.ToString("N")));
            Debug.Log($"[ATM] Committed before pickup {ids} product={product} amount={amount}");
            Signal("committed",ids+" "+product);
        }

        internal void InterruptDeposit(ulong holder,uint product,bool staged = false)
        {
            if (records.Reopen().Deliveries.Count != 0 || wallets.Balance(holder) != (staged ? 0 : 50) ||
                wallets.Balance(session.LocalId) != 0) throw new InvalidOperationException("Unexpected ATM credit.");
            Debug.Log(staged ? "[ATM] Deposit staged before account replacement." : "[ATM] Deposit retry committed before coin removal.");
            Signal("committed","deposit "+product);
            // The disposable host watcher must interrupt this exact boundary.
            System.Threading.Thread.Sleep(15000);
            throw new TimeoutException("Deposit interruption watcher failed.");
        }

        private static string Proof(string name) =>
            Path.Combine(Environment.GetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB"),name);

        private static void Signal(string name,string value)
        {
            File.WriteAllText(Proof(name+".tmp"),value);
            File.Move(Proof(name+".tmp"),Proof(name));
        }

        private const uint ColdKnife = 2439917064;
        private uint coldParcelId;
        private Guid coldReceipt;

        private Store ColdStarterShop()
        {
            var shop = hostPublished.Single(s => s && Key(s) == "extref://footlong.base/Store/Store_Starter");
            var buyer = session.Tracks.Keys.Single();
            if (trial || !shop.isActiveAndEnabled || hostRolls.ContainsKey(shop) ||
                Rule(shop) != CampaignStock.Restock.AfterLevel || session.LocalBalance != 0 ||
                wallets.Account(buyer)?.Balance != 0 || wallets.Account(session.LocalId)?.Balance != 0 ||
                wallets.Balance(buyer) != 0 || wallets.Balance(session.LocalId) != 0)
                throw new InvalidOperationException("Expected persisted Starter stock and paid buyer.");
            return shop;
        }

        private void CheckColdShelves(Store shop,CampaignStock disk)
        {
            disk.RequireClean();
            var saved = disk.Read(Key(shop))?.ToList();
            if (saved == null || saved.Count != 16 || !saved.SequenceEqual(records.Read(Key(shop))) ||
                saved.Any(x => x.Offer.Product == ColdKnife))
                throw new InvalidOperationException("Unexpected restored Starter stock.");
            foreach (var box in stock.Where(x => x && x.store == shop))
                if (!box.isActiveAndEnabled || box.Purchased || !shelves.TryGetValue(box,out var offer) ||
                    !shared.Catalog.TryGetValue(offer.Offer.Product,out var productDef) || box.Contents != productDef ||
                    box.ContentsQuantity != offer.Offer.Quantity || !saved.Remove(offer))
                    throw new InvalidOperationException("Restored Starter box differs from shelf.");
            if (saved.Count != 0) throw new InvalidOperationException("Missing restored Starter boxes.");
        }

        // Check the live body and durable receipt before both the locked attempt
        // and its retry. A second knife of the same model cannot stand in for it.
        private void CheckColdGrab(Interactable parcel,Guid receipt)
        {
            var shop = ColdStarterShop();
            records.RequireClean();
            var disk = records.Reopen();
            CheckColdShelves(shop,disk);
            var sale = records.Deliveries.Single();
            var knife = shared.States().Single(x => x.Content == ColdKnife);
            if (sale.Id != receipt || sale.Product != ColdKnife || sale.Shop != Key(shop) ||
                !sale.Equals(disk.Deliveries.Single()) || !placed.SetEquals(new[] { receipt }) ||
                !parcel || parcel.IsBeingHeldOrJointedBodyIsHeld || parcels[parcel] != receipt ||
                (parcel.virtualRigidbody && shared.InUse(parcel.virtualRigidbody)) ||
                knife.Id == 0 || knife.Owner != 0 || shared.FindBody(knife.Id) != parcel ||
                !shared.Catalog.TryGetValue(ColdKnife,out var def) || def.RefId.ToString() != StarterProduct ||
                (retryFrame != 0 && (knife.Id != coldParcelId || receipt != coldReceipt)))
                throw new InvalidOperationException("Unverified restored Starter delivery.");
            ObserveColdKnife(knife,receipt,parcel);
        }

        internal void CheckColdStarter()
        {
            if (coldStep != ColdStep.Released || trial || session.LocalBalance != 0 || !session.HasPage || !session.ProfilesReady ||
                session.Tracks.Count != 1 || shared.States().Count(x => x.Content == ColdKnife) != 1)
                throw new InvalidOperationException("Unexpected restored Starter product or balance.");
            if (guest)
            {
                Debug.Log("[ShopCold] PASS guest product=2439917064 count=1 balance=0");
                return;
            }
            var shop = ColdStarterShop();
            if (retryFrame == 0 || coldParcelId == 0 || shared.States().Single(x => x.Content == ColdKnife).Id != coldParcelId)
                throw new InvalidOperationException("Missing original Starter pickup.");
            for (int i = 0; i < 2; i++)
            {
                if (!RefreshHostShops()) throw new InvalidOperationException("Lost restored shop readiness.");
                RestoreParcels(shop);
                var disk = records.Reopen();
                CheckColdShelves(shop,disk);
                if (disk.Deliveries.Count != 0 || records.Deliveries.Count != 0 || parcels.Count != 0 ||
                    shared.States().Single(x => x.Content == ColdKnife).Id != coldParcelId)
                    throw new InvalidOperationException("Unexpected restored Starter shelves or receipts.");
            }
            Debug.Log("[ShopCold] PASS host product=2439917064 count=1 remaining=16 reopens=2 receipts=0");
        }

        private Action PrepareInterruptedSale(Store shop,ulong buyer,int amount,CampaignStock.Delivery unit)
        {
            if (!FieldVendos.TrialProfile("Host") || guest || buyer != session.Tracks.Keys.Single() ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") != "write" ||
                amount <= 0 || wallets.Balance(buyer) != amount || records.Deliveries.Count != 0 ||
                Rule(shop) == CampaignStock.Restock.Always)
                throw new InvalidOperationException("Expected a funded guest purchase on persistent trial shelves.");
            var before = shelves.Where(p => p.Key && p.Key.store == shop).Select(p => p.Value).ToArray();
            if (before.Length < 2 || !before.Any(b => b.Offer.Product == unit.Product))
                throw new InvalidOperationException("Missing original shelf.");
            var saved = records.Reopen().Read(Key(shop));
            if (saved == null || !before.SequenceEqual(saved))
                throw new InvalidOperationException("Missing pre-sale inventory.");
            return () =>
            {
                Debug.Log($"[Store] Staged checkout product={unit.Product} price={amount} boxes={before.Length}");
                Signal("committed",$"refund {unit.Product} {amount} {before.Length} {unit.Shop} {unit.Id:N}");
                System.Threading.Thread.Sleep(15000);
                throw new TimeoutException("Checkout write watcher failed.");
            };
        }

        private bool VerifyRefund(string[] proof,uint content)
        {
            int amount = int.Parse(proof[2]), count = int.Parse(proof[3]);
            if (shared.States().Any(x => x.Content == content))
                throw new InvalidOperationException("Unpaid product present after refund.");
            if (!shared.States().Any(x => x.Stock.Product == content && x.Stock.Price == amount)) return false;
            if (guest)
            {
                if (session.LocalBalance == amount && !File.Exists(Proof("observed")))
                    Signal("observed",content.ToString());
            }
            else if (File.Exists(Proof("observed")))
            {
                var disk = records.Reopen();
                var expected = disk.Read(proof[4]);
                var actual = shelves.Where(x => x.Key && Key(x.Key.store) == proof[4]).Select(x => x.Value).ToList();
                if (expected?.Count != count || actual.Count != count || !expected.All(b => actual.Remove(b)) ||
                    disk.Deliveries.Count != 0 || wallets.Balance(session.LocalId) != 0 ||
                    wallets.Balance(session.Tracks.Keys.Single()) != amount)
                    throw new InvalidOperationException("Refund changed shelves, delivery count or balances.");
                Debug.Log($"[Store] PASS restored {count} original boxes and guest balance {amount} without delivery.");
                Signal("collected",content.ToString());
            }
            return false;
        }

        internal bool CheckRestart(Player player,string phase,bool coldStarter = false)
        {
            if (phase == "write") return guest && File.Exists(Proof("committed"));
            if (coldStarter && coldStep != ColdStep.Waiting && (guest || coldStep != ColdStep.Ready))
                return AdvanceColdGrip(player);
            if (SharedAtms.BlockedHandoff && File.Exists(Proof("blocked"))) return FinishBlockedHandoff();
            if (!coldStarter && File.Exists(Proof("collected")))
            {
                if (guest && SharedAtms.HandoffTrial && (session.LocalBalance != 50 ||
                    shared.States().Any(x => x.Content == uint.Parse(File.ReadAllText(Proof("collected")))))) return false;
                if (guest && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PARTIAL") == "1" &&
                    (session.LocalBalance != 0 || shared.States().Any(x => x.Content == uint.Parse(File.ReadAllText(Proof("collected"))))))
                    return false;
                if (guest && !File.Exists(Proof("finished"))) Signal("finished","seen");
                return File.Exists(Proof("finished"));
            }
            if (!session.HasPage || !session.ProfilesReady || session.Tracks.Count != 1) return false;
            var proof = File.ReadAllText(Proof("committed")).Split(' ');
            if (coldStarter && (proof.Length != 2 || proof[1] != "2439917064" ||
                !Guid.TryParseExact(proof[0],"N",out var receipt) || receipt == Guid.Empty ||
                SharedAtms.HandoffTrial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SCOOP") == "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PARTIAL") == "1"))
                throw new InvalidOperationException("Unexpected Starter replay fixture.");
            uint content = uint.Parse(proof[1]);
            if (proof[0] == "refund") return VerifyRefund(proof,content);
            if (proof[0] == "deposit")
            {
                if (shared.States().Any(x => x.Content == content))
                    throw new InvalidOperationException("Deposited coin was restored.");
                if (guest)
                {
                    if (session.LocalBalance == 50 && !File.Exists(Proof("observed")))
                        Signal("observed",content.ToString());
                }
                else if (File.Exists(Proof("observed")))
                {
                    if (records.Reopen().Deliveries.Count != 0 || wallets.Balance(session.LocalId) != 0 ||
                        wallets.Balance(session.Tracks.Keys.Single()) != 50)
                        throw new InvalidOperationException("Deposit replay changed the credited holder.");
                    Signal("collected",content.ToString());
                }
                return false;
            }
            var ids = proof[0].Split(',').Select(value => Guid.ParseExact(value,"N")).ToArray();
            if (guest)
            {
                if (!File.Exists(Proof("observed")) && session.LocalBalance == 0 &&
                    shared.States().Count(x => x.Content == content && x.Owner == 0) == ids.Length)
                {
                    if (coldStarter) ObserveColdKnife(shared.States().Single(x => x.Content == ColdKnife),ids.Single(),null);
                    Signal("observed",content.ToString());
                }
                return false;
            }
            if (SharedAtms.HandoffTrial && SharedAtms.CheckHandoff(content))
            {
                if (records.Reopen().Deliveries.Count != 0) throw new InvalidOperationException("Outstanding cash after handoff.");
                if (SharedAtms.BlockedHandoff) Signal("blocked",SharedAtms.RefusedCoin + " " + content);
                else Signal("collected",content.ToString());
                return false;
            }
            if (!File.Exists(Proof("observed")) || parcels.Count == 0) return false;
            if (parcels.Count != ids.Length || ids.Any(id => !parcels.ContainsValue(id)) ||
                records.Deliveries.Any(p => p.Product != content) || wallets.Balance(session.Tracks.Keys.Single()) != 0)
                throw new InvalidOperationException("Restored purchase or wallet changed.");
            var parcel = parcels.Keys.First();
            var hand = player.RightInteractionHand;
            if (hand.IsHoldingSomething) return false;
            if (Time.frameCount < retryFrame) return false;
            if (coldStarter) CheckColdGrab(parcel,ids.Single());
            // Desktop hands lack the motion samples used by grip audio and
            // the VR collider that is normally repositioned on release.
            var collider = hand.collider;
            bool scoop = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SCOOP") == "1";
            void Grab()
            {
                if (scoop) { parcel = Scoop(hand,content); return; }
                if (ids.Length == 1) { hand.ForceGrab(parcel); return; }
                var coins = parcels.Keys.Select(item => item.throwable).ToList();
                if (!coins[0].multiGrabProfile) throw new InvalidOperationException("Missing native coin multi-grab profile.");
                var bundle = MultiGrabInstance.Create(coins[0].multiGrabProfile,coins,hand,false);
                if (!bundle || bundle.children.Count != ids.Length)
                    throw new InvalidOperationException("Incomplete multi-grab.");
                parcel = bundle.GetComponent<Interactable>();
            }
            try
            {
                hand.collider = null;
                desktopGrab = true;
                if (retryFrame == 0)
                {
                    using (records.LockPickupTrial())
                    {
                        Grab();
                        if (hand.IsHoldingSomething || parcel.IsBeingHeld || parcels.Count != ids.Length ||
                            !records.Reopen().Deliveries.Select(p => p.Id).OrderBy(id => id).SequenceEqual(ids.OrderBy(id => id)))
                            throw new InvalidOperationException("Pickup escaped a failed save.");
                    }
                    Debug.Log("[Store] PASS host pickup blocked while save locked.");
                    // The native container dissolves on the frame after a release.
                    retryFrame = Time.frameCount + 3;
                    return false;
                }
                Grab();
                if (hand.HoldingInteractable != parcel || parcels.Count != 0 || records.Reopen().Deliveries.Count != 0)
                    throw new InvalidOperationException("Host pickup retry did not commit.");
                if (coldStarter)
                {
                    BeginColdGrip(hand);
                    return false;
                }
                if (SharedAtms.HandoffTrial)
                {
                    AvatarSource.PrepareDesktopHands(player);
                    SharedAtms.BeginHandoff(hand,parcel);
                    return false;
                }
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PARTIAL") == "1")
                {
                    try { SharedAtms.TrialBundle(hand,parcel); }
                    finally { if (hand.HoldingInteractable) hand.HoldingInteractable.ForceDrop(); }
                }
                else parcel.ForceDrop();
            }
            finally
            {
                desktopGrab = false;
                hand.collider = collider;
            }
            if (movedKey != null && (records.Reopen().Deliveries.Count != 0 || placed.Count != 0))
                throw new InvalidOperationException("Moved ATM receipt returned on second reopen.");
            Debug.Log($"[Store] PASS restored public product={content} collected once.");
            if (scoop)
            {
                Debug.Log("[ATM] PASS locked scoop dropped the bundle, retry collected only the remaining coin.");
                Signal("scooped",content.ToString());
            }
            else if (ids.Length > 1) Debug.Log($"[ATM] PASS native multi-grab collected {ids.Length} coins together.");
            Signal("collected",content.ToString());
            return false;
        }
    }
}
