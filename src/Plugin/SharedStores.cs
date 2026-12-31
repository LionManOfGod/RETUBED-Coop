using System;
using System.Collections;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedStores : IDisposable
    {
        private static SharedStores active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.checkout");
        private static readonly System.Reflection.MethodInfo barcode = AccessTools.Method(typeof(StoreCheckOut),"IsScanningBarCode");
        private readonly PoseSession session;
        private readonly Squad squad;
        private readonly Wallets wallets;
        private readonly SharedItems shared;
        private readonly bool guest, trial;
        private readonly HashSet<StoreBox> stock = new HashSet<StoreBox>();
        private StoreCheckOut[] tills = Array.Empty<StoreCheckOut>();
        private long now, nextSearch, nextScan;
        private readonly HashSet<StoreBox> pending = new HashSet<StoreBox>();
        private Store saving;

        public SharedStores(PoseSession session,Squad squad,Wallets wallets,SharedItems shared,bool guest,bool smoke,CampaignStock records)
        {
            this.session = session;
            this.squad = squad;
            this.wallets = wallets;
            this.shared = shared;
            this.guest = guest;
            this.records = records;
            string test = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STORE");
            trial = smoke && !session.Playing && test is "1" or "handheld";
            handheld = trial && test == "handheld";
            starterCheckout = trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_RESCUED") == "slot";
            if (starterCheckout && (handheld || !FieldVendos.TrialProfile(guest ? "Guest" : "Host") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS") != Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GIVE") != "hidden" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") != "1" ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE"))))
                throw new InvalidOperationException("Invalid projected checkout fixture.");
            active = this;
            try
            {
                if (guest) patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"UpdateHandheld"),
                    prefix:new HarmonyMethod(typeof(SharedStores),nameof(BeforeTrigger)),
                    postfix:new HarmonyMethod(typeof(SharedStores),nameof(AfterTrigger)));
                else
                {
                    session.Scanned += RemoteScan;
                    if (!session.Playing)
                    {
                        RestockAfterRaid();
                        shared.AcceptPickup = Collect;
                        patch.Patch(AccessTools.Method(typeof(MultiGrabInstance),nameof(MultiGrabInstance.Create),
                            new[] { typeof(MultiGrabProfile),typeof(MultiGrabProfile.MultiGrabPose),
                                typeof(List<Throwable>),typeof(InteractionHand),typeof(bool) }),
                            prefix:new HarmonyMethod(typeof(SharedStores),nameof(BeginBundle)),
                            postfix:new HarmonyMethod(typeof(SharedStores),nameof(AfterBundle)),
                            finalizer:new HarmonyMethod(typeof(SharedStores),nameof(EndBundle)));
                        patch.Patch(AccessTools.Method(typeof(MultiGrabInstance),nameof(MultiGrabInstance.AddChild)),
                            postfix:new HarmonyMethod(typeof(SharedStores),nameof(AfterScoop)));
                        patch.Patch(AccessTools.Method(typeof(InteractionHand),"Grab"),
                            prefix:new HarmonyMethod(typeof(SharedStores),nameof(BeforeGrab)),
                            postfix:new HarmonyMethod(typeof(SharedStores),nameof(AfterGrab)));
                    }
                }
                patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"Scan"),
                    prefix:new HarmonyMethod(typeof(SharedStores),nameof(Scan)));
                patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"UpdateStatic"),
                    prefix:new HarmonyMethod(typeof(SharedStores),nameof(Static)));
                patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"Update"),
                    postfix:new HarmonyMethod(typeof(SharedStores),nameof(Balance)));
                if (!guest) patch.Patch(AccessTools.Method(typeof(StoreBox),nameof(StoreBox.Open)),
                    prefix:new HarmonyMethod(typeof(SharedStores),nameof(OpenShared)));
                patch.Patch(AccessTools.Method(typeof(Store),"SaveCurrentStock"),
                    prefix:new HarmonyMethod(typeof(SharedStores),nameof(Save)));
            }
            catch { Dispose(); throw; }
        }

        private static bool Static() => active == null;
        private static bool Save(Store __instance) => active == null || active.saving != __instance;
        private static void Balance(TMP_Text ___moneyBalanceDisplay)
        {
            if (active != null && ___moneyBalanceDisplay)
                ___moneyBalanceDisplay.text = active.session.LocalBalance.ToString("N0");
        }

        private static bool Scan(StoreCheckOut __instance, StoreBox __0, ref IEnumerator __result)
        {
            if (active == null) return true;
            __result = active.Checkout(__instance,__0,active.session.LocalId);
            return false;
        }

        private static bool Matches(StoreCheckOut till,StoreBox box,TrackedPose? scanner = null) =>
            till && till.isActiveAndEnabled && box && box.isActiveAndEnabled && box.Purchasable &&
            !box.Purchased && box.Contents && till.store && till.store == box.store &&
            (scanner.HasValue ? Inside(till,box.Shape,scanner.Value) : (bool)barcode.Invoke(till,new object[]{box}));

        public void Update(long time,bool ready)
        {
            now = time;
            // A seller died here. The shops stay shut until this Hub is loaded again.
            if (!trial && (guestShops != null || hostMerchants != null) && HubShopRuntime.Faulted) { GuestShopsReady = false; return; }
            if (guestShops != null)
            {
                GuestShopsReady = HideGuestShopStock();
                if (!GuestShopsReady) return;
            }
            if (hostMerchants != null)
            {
                if (!RefreshHostShops()) return;
                HostShopLifetime.AdmitSales();
            }
            if (now >= nextSearch)
            {
                nextSearch = now + 1000;
                tills = Present.All<StoreCheckOut>();
                stock.RemoveWhere(box => !box);
                RefreshStock();
                foreach (var box in stock) if (box) box.UpdatePriceDisplay();
            }
            if (trial && ready && !Verified) Inspect();
            if (now < nextScan) return;
            nextScan = now+50;
            if (guest) { NoteCounter(); return; }
            foreach (var box in stock)
            {
                if (!box || pending.Contains(box)) continue;
                var holder = shared.CurrentHolder(box.GetComponent<Interactable>(),now);
                if (holder == 0 || !session.CanInteract(holder) || !BuyerAdmitted(holder)) continue;
                foreach (var till in tills)
                {
                    if (!till || till.type != StoreCheckOut.Type.Static || !Matches(till,box)) continue;
                    till.StartCoroutine((IEnumerator)AccessTools.Method(typeof(StoreCheckOut),"ScanFX").Invoke(till,null));
                    till.StartCoroutine(Checkout(till,box,holder));
                    break;
                }
            }
        }

        // The host charges for a box held at a counter without a request, so
        // this player's own save has to expect that payment.
        private void NoteCounter()
        {
            foreach (var s in shared.States())
            {
                if (!s.Stock.ForSale || s.Owner != session.LocalId) continue;
                var box = new Vector3(s.Pose.X,s.Pose.Y,s.Pose.Z);
                foreach (var till in tills)
                    if (till && till.isActiveAndEnabled && till.type == StoreCheckOut.Type.Static &&
                        Vector3.Distance(ScanPoint(till),box) < 1f)
                    {
                        session.AskToBuy(s.Id,s.Stock.Price,now);
                        break;
                    }
            }
        }

        private static Vector3 ScanPoint(StoreCheckOut till)
        {
            var volume = (Volume)scanVolume.GetValue(till);
            return volume ? volume.transform.TransformPoint(volume.shape == Volume.Shape.Box
                ? volume.boxBounds.center : volume.shapeCenter) : till.transform.position;
        }

        private bool BuyerAdmitted(ulong buyer) => buyer == session.LocalId ||
            session.AllowsMenuBuyer(now,hostMerchants == null ? (uint?)null : hostMask);

        private IEnumerator Checkout(StoreCheckOut till,StoreBox box,ulong buyer,TrackedPose? scanner = null)
        {
            if (guest || !BuyerAdmitted(buyer) || !session.CanInteract(buyer) || !stock.Contains(box) || !Matches(till,box,scanner) || !session.ProfilesReady) yield break;
            if ((hostMerchants != null && !HostShopLifetime.AllowsCheckout(box.store))) yield break;
            var item = box.GetComponent<Interactable>();
            var member = squad.StandingMember(buyer);
            if (member == null) yield break;
            uint revision = member.InteractionRevision;
            int price = box.PriceWithDiscount;
            var product = box.Contents;
            int quantity = box.ContentsQuantity;
            uint epoch = shared.StockEpoch(item);
            // A counter sells what is held up to it.
            bool byHand = till.type == StoreCheckOut.Type.Handheld;
            bool Offered() => byHand ? Free(item,buyer) : shared.CurrentHolder(item,now) == buyer;
            if (epoch == 0 || price < 0 || !Offered() || !pending.Add(box)) yield break;
            try
            {
                yield return new WaitForSeconds((float)AccessTools.Field(typeof(StoreCheckOut),"scanDelay").GetValue(till));
                if (active != this || !BuyerAdmitted(buyer) || !session.CanInteract(buyer) || !Matches(till,box,scanner) || box.PriceWithDiscount != price ||
                    box.Contents != product || box.ContentsQuantity != quantity || (byHand ? shared.StockEpoch(item) == 0 : !shared.Matches(item,epoch)) ||
                    !Offered() || !session.ProfilesReady) yield break;
                if (trial && funded) CheckDelayedScan(member,buyer,price,box);
                if (member.InteractionRevision != revision || (hostMerchants != null && !HostShopLifetime.AllowsCheckout(box.store))) yield break;
                // In normal play the buyer keeps the sold box and opens it, as in solo.
                bool sealedBox = OwnSaves.Active;
                bool paid = price <= wallets.Balance(buyer) && !box.store.DisallowCheckout() &&
                    (sealedBox ? PaySealed(box,buyer,price) : Deliver(box,buyer,price));
                if (!paid)
                {
                    Play(till,"errorSound");
                    box.store.FailedPurchase(box);
                    if (trial) Rejected(box,buyer,price);
                    while (till.type == StoreCheckOut.Type.Static && active == this && Matches(till,box) && shared.CurrentHolder(item,now) == buyer) yield return null;
                    yield break;
                }
                stock.Remove(box);
                shelves.Remove(box);
                saving = box.store;
                try
                {
                    box.Purchase();
                    box.store.Purchased(box);
                }
                finally
                {
                    saving = null;
                    if (sealedBox) shared.Sell(item,buyer);
                    else shared.Consume(item);
                }
                session.PublishBalances(wallets);
                Play(till,"purchaseSound");
                if (trial) Bought(buyer,price);
            }
            finally { pending.Remove(box); }
        }

        private static void Play(StoreCheckOut till,string sound) =>
            Singleton<Audio>.I.PlaySound((FMODUnity.EventReference)AccessTools.Field(typeof(StoreCheckOut),sound).GetValue(till),till.transform);

        // Deliver the contents directly. A partial batch is rolled back before
        // the next item broadcast, so nobody can collect an unpaid item.
        private bool Deliver(StoreBox box,ulong buyer,int price)
        {
            var made = new List<GameObject>();
            bool complete = false;
            try
            {
                if (box.ContentsQuantity < 1 || box.ContentsQuantity > 100) return false;
                for (int i=0; i<box.ContentsQuantity; ++i)
                {
                    var obj = Items.SpawnItem(box.Contents,box.transform.position + Vector3.up*.04f*i,box.transform.rotation);
                    if (!obj) return false;
                    made.Add(obj);
                    LoadMagazine(obj,box.Contents);
                    if (!shared.DeliverProduct(obj.GetComponent<Interactable>(),box.Contents)) return false;
                }
                return complete = PersistSale(box,buyer,price,made);
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                Debug.LogError($"[Store] Sale cancelled, stock save failed: {error.Message}");
                return false;
            }
            finally
            {
                if (!complete)
                    foreach (var obj in made)
                        if (obj.TryGetComponent<Interactable>(out var item)) shared.Consume(item);
                        else Object.Destroy(obj);
            }
        }

        public void Dispose()
        {
            if (active == this) active = null;
            session.Scanned -= RemoteScan;
            shared.AcceptPickup = null;
            try
            {
                try { ReleaseColdGrip(); }
                finally { ClearParcels(); RestoreSolo(); }
            }
            finally { patch.UnpatchSelf(); }
        }
    }
}
