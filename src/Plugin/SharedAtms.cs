using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The desktop player pulls held objects back to the spawn point each tick.
    [DefaultExecutionOrder(31000)]
    internal sealed class BundleSlotTrial : MonoBehaviour
    {
        internal Rigidbody Body;
        internal Vector3 Target;

        private void FixedUpdate()
        {
            if (!Body) return;
            Body.rotation = Quaternion.identity;
            Body.position = Target - Body.centerOfMass;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
        }
    }

    internal sealed partial class SharedAtms : IDisposable
    {
        private sealed class Machine
        {
            public ATM Ui;
            public Transform Outlet;
            public CoinSlot Slot;
            public uint Id;
            public long NextDeposit;
            public bool Working => Ui && Ui.isActiveAndEnabled && Slot && Slot.isActiveAndEnabled &&
                !(bool)Error.GetValue(Ui);
        }

        private static readonly System.Reflection.FieldInfo Error = AccessTools.Field(typeof(ATM), "error");
        private readonly Dictionary<ATM, Machine> machines = new Dictionary<ATM, Machine>();
        private readonly Dictionary<CoinSlot, Machine> slots = new Dictionary<CoinSlot, Machine>();
        private readonly Dictionary<uint, Machine> ids = new Dictionary<uint, Machine>();
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.atm");
        private readonly PoseSession session;
        private readonly Wallets wallets;
        private readonly SharedStores hub;
        private long nextRecovery;
        private uint trialCoin;
        private readonly SharedItems shared;
        private readonly Func<ulong, bool> standing;
        private readonly bool guest, trial;
        private readonly Player player;
        private static SharedAtms active;
        private long now, sendAt, started, grabbed, paidAt;
        private Vector3 slotPoint;
        private Machine test;
        private uint firstCoin;
        private TrackedPose initial;
        private bool requested, credited, paid, finished;
        public bool Verified => finished;

        public SharedAtms(PoseSession session, Wallets wallets, SharedItems shared, Player player,
            Func<ulong, bool> standing, bool guest, bool trial, SharedStores hub)
        {
            handoff = HandoffTrial;
            this.session = session;
            this.wallets = wallets;
            this.hub = guest || session.Playing ? null : hub;
            movedReader = this.hub != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MOVED_ATM") == "1" &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "read" &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CASH") == "1" &&
                FieldVendos.TrialProfile("Host");
            this.shared = shared;
            this.standing = standing;
            this.player = player;
            this.guest = guest;
            this.trial = trial;
            blockedHandoff = handoff && ValidateBlockedHandoff();
            foreach (var ui in Object.FindObjectsByType<ATM>(FindObjectsSortMode.None))
            {
                var outlet = (Transform)AccessTools.Field(typeof(ATM), "withdrawTransform").GetValue(ui);
                var slot = (CoinSlot)AccessTools.Field(typeof(ATM), "depositSlot").GetValue(ui);
                if (!outlet || !slot) continue;
                uint id = 2166136261;
                var p = outlet.position;
                foreach (float v in new[] { p.x, p.y, p.z })
                    id = unchecked((id ^ (uint)Mathf.RoundToInt(v * 100)) * 16777619);
                var machine = new Machine { Ui = ui, Outlet = outlet, Slot = slot, Id = id };
                ids.Add(id, machine);
                slots.Add(slot, machine);
                machines.Add(ui, machine);
                if (trial || handoff)
                {
                    test = machine;
                    var option = Array.Find(ui.denominations, x => x.amount == 50);
                    if (option == null || !option.coin.TryGetAsset(out var def) || !shared.Catalog.TryGetId(def,out trialCoin))
                        throw new InvalidOperationException("Missing test denomination.");
                }
            }
            if ((trial || handoff) && test == null) throw new InvalidOperationException("Missing Hub ATM.");
            if (handoff)
            {
                slotPoint = test.Slot.GetComponentsInChildren<Collider>().First(c => c.isTrigger).bounds.center;
                Debug.Log($"[ATM] Handoff slot={slotPoint} outlet={test.Outlet.position}");
            }
            if (machines.Count == 0) return;
            try
            {
                active = this;
                session.WithdrawalRequested += Withdraw;
                patch.Patch(AccessTools.Method(typeof(ATM), nameof(ATM.Withdraw)),
                    prefix: new HarmonyMethod(typeof(SharedAtms), nameof(LocalWithdraw)));
                patch.Patch(AccessTools.Method(typeof(ATM), "Update"),
                    postfix: new HarmonyMethod(typeof(SharedAtms), nameof(ShowBalance)));
                patch.Patch(AccessTools.Method(typeof(CoinSlot), "OnTriggerStay"),
                    prefix: new HarmonyMethod(typeof(SharedAtms), nameof(Contact)));
            }
            catch { Dispose(); throw; }
        }

        private static void ShowBalance(ATM __instance, TMP_Text ___balanceText, GameObject ___withdrawMenu)
        {
            var bank = active;
            if (bank == null || !bank.machines.ContainsKey(__instance)) return;
            int balance = bank.session.LocalBalance;
            ___balanceText.text = balance.ToString("N0");
            if (___withdrawMenu.activeSelf)
                foreach (var d in __instance.denominations) d.withdrawButton.interactable = d.amount <= balance;
        }

        private static bool LocalWithdraw(ATM __instance, int __0)
        {
            var bank = active;
            if (bank == null || !bank.machines.TryGetValue(__instance, out var machine)) return true;
            if (!machine.Working) return false;
            if (bank.guest) bank.session.Withdraw(machine.Id, __0, bank.now);
            else bank.Withdraw(bank.session.LocalId, machine.Id, __0, default);
            return false;
        }

        private void Withdraw(ulong who, uint id, int amount, PoseFrame pose)
        {
            if (guest || !ids.TryGetValue(id, out var machine) || !machine.Working || !standing(who)) return;
            var eye = who == session.LocalId ? player.Head.position : new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z);
            if (!(trial && who == session.LocalId) && Vector3.Distance(eye, machine.Outlet.position) > 2.5f) return;
            var d = Array.Find(machine.Ui.denominations, option => option.amount == amount);
            if (d == null || !d.coin.TryGetAsset(out var coin) ||
                !coin.TryGetProperty<ItemMoneyDef>(out var money) || money.Denomination != amount) return;
            // Simulate a previous build's outlet position in the disposable
            // receipt only. Keep real proximity and denomination checks intact.
            uint receiptOutlet = id;
            if (trial && hub != null && who != session.LocalId &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "write" &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MOVED_ATM") == "1")
                receiptOutlet ^= 1;
            try
            {
                if (hub != null)
                {
                    if (!hub.PayCash(who,receiptOutlet,amount,coin,machine.Outlet)) return;
                }
                else if (!wallets.PayCash(who,amount,() => shared.StageCash(coin,machine.Outlet,out _))) return;
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("[ATM] Could not save withdrawal. Cash cancelled. " + error.Message);
                return;
            }
            sendAt = 0;
            if (trial)
            {
                Debug.Log($"[ATM] Payout host={who == session.LocalId} amount={amount} balance={wallets.Balance(who)}");
                if (who != session.LocalId && credited && wallets.Balance(who) == 0)
                {
                    paid = true;
                    if (hub != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BUNDLE") == "1")
                    {
                        if (!wallets.Deposit(session.LocalId,2,50)) throw new InvalidOperationException("Trial funding failed.");
                        test.Ui.Withdraw(50);
                    }
                    hub?.ConfirmCashTrial(receiptOutlet,amount,trialCoin);
                }
            }
        }

        internal static bool HandoffTrial => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CASH_HANDOFF") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "read";
        private Interactable bundleRoot, remainder;
        private InteractionHand trialHand;
        private bool moved, passed;
        private readonly bool handoff;
        private int contacts;

        internal static void BeginHandoff(InteractionHand hand,Interactable root)
        {
            var bank = active;
            var bundle = root.GetComponent<MultiGrabInstance>();
            if (!bundle || bundle.children.Count != 2) throw new InvalidOperationException("Expected two held coins.");
            bank.bundleRoot = root;
            bank.remainder = bundle.children[1].interactable;
            bank.trialHand = hand;
            hand.doNotDrop.Set(30);
            bank.started = bank.now;
            Debug.Log("[ATM] Bundle ready for physical slot contact.");
        }

        internal static bool CheckHandoff(uint content)
        {
            var bank = active;
            if (!bank.trialHand) return false;
            var host = bank.session.LocalId;
            var guest = bank.session.Tracks.Keys.Single();
            int a = bank.wallets.Balance(host), b = bank.wallets.Balance(guest);
            if (bank.now-bank.started > 18000)
                throw new TimeoutException($"Handoff stalled contacts={bank.contacts} host={a} guest={b} moved={bank.moved} passed={bank.passed}");
            if (!bank.moved)
            {
                if (a != 0 || b != 0 || bank.trialHand.HoldingInteractable != bank.bundleRoot)
                    throw new InvalidOperationException("Bundle grip changed before deposit.");
                var driver = bank.bundleRoot.gameObject.AddComponent<BundleSlotTrial>();
                driver.Body = bank.bundleRoot.Rigidbody;
                driver.Target = bank.slotPoint;
                bank.moved = true;
                return false;
            }
            if (!bank.passed)
            {
                if (a == 0)
                {
                    if (bank.now-bank.started > 5000)
                    {
                        DownedFireGate.Release(bank.trialHand);
                        throw new TimeoutException($"Bundle position={bank.bundleRoot.Rigidbody.position}");
                    }
                    return false;
                }
                if (a != 50 || b != 0 || bank.trialHand.HoldingInteractable != bank.remainder || bank.contacts != 1)
                    throw new InvalidOperationException("Wrong holder or missing remainder after first contact.");
                bank.wallets.Account(host).VerifyCheckout(50,false);
                DownedFireGate.Release(bank.trialHand);
                var rb = bank.remainder.Rigidbody;
                rb.position = bank.test.Outlet.position;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                bank.passed = true;
                Debug.Log("[ATM] PASS first contact paid host, released second coin.");
                return false;
            }
            if (bank.blockedHandoff) return bank.VerifyRefusedHandoff(content,guest);
            if (b == 0) return false;
            if (a != 50 || b != 50 || bank.contacts != 2 || bank.remainder ||
                bank.shared.States().Any(s => s.Content == content)) return false;
            bank.wallets.Account(host).VerifyCheckout(50,false);
            bank.wallets.Account(guest).VerifyCheckout(50,false);
            Debug.Log("[ATM] PASS second contact paid guest only.");
            return true;
        }

        private bool blockedTrial;
        private bool DepositTrial => trial && hub != null &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DEPOSIT") == "1";

        private static bool Contact(CoinSlot __instance, Collider __0)
        {
            var bank = active;
            if (bank == null || !bank.slots.TryGetValue(__instance, out var machine)) return true;
            if (bank.guest) return machine.Working && Handovers.TakesCoin(__0.attachedRigidbody);
            return Deposit(bank,machine,__0.attachedRigidbody);
        }

        internal CoinSlot TrialSlot()
        {
            foreach (var pair in slots) if (pair.Value.Working && pair.Key && pair.Key.isActiveAndEnabled) return pair.Key;
            return null;
        }

        internal bool Find(CoinSlot slot, out uint id)
        {
            id = slots.TryGetValue(slot, out var machine) ? machine.Id : 0;
            return machine != null;
        }

        // A guest put their own coin in.
        internal bool PayFor(uint id, ItemMoneyDef money, ulong payer, uint receipt, out Transform outlet)
        {
            outlet = null;
            if (!ids.TryGetValue(id, out var machine) || !machine.Outlet) return false;
            outlet = machine.Outlet;
            if (!machine.Working || !standing(payer)) return false;
            try { if (!wallets.Deposit(payer, receipt, money.Denomination)) return false; }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("[ATM] Could not save a guest's deposit. " + error.Message);
                return false;
            }
            sendAt = 0;
            return true;
        }

        private static bool Deposit(SharedAtms bank,Machine machine,Rigidbody rb)
        {
            if (bank.guest || !machine.Working || bank.now < machine.NextDeposit || !rb) return false;
            var handItem = rb.GetComponent<Interactable>();
            var holder = bank.shared.CurrentHolder(handItem, bank.now);
            if (holder == 0 || !bank.standing(holder)) return false;
            var bundle = rb.GetComponent<MultiGrabInstance>();
            var item = bundle && bundle.children.Count > 0 ? bundle.children[0].GetComponent<Interactable>() : handItem;
            if (!item || !item.isActiveAndEnabled) return false;
            var money = SerializableObjectRoot.GetItemDefProperty<ItemMoneyDef>(item.gameObject);
            if (money == null || bank.hub?.AwaitingPickup(item) == true) return false;
            bool probe = bank.blockedHandoff && holder != bank.session.LocalId;
            if (probe) bank.BeforeRefusal(machine,holder,item,money.Denomination);
            bool lockTrial = bank.DepositTrial && !bank.blockedTrial;
            try
            {
                using var locked = lockTrial ? bank.wallets.Account(holder).LockDepositTrial() : null;
                Action staged = null;
                if (bank.DepositTrial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PRE_CREDIT") == "1")
                    staged = () => bank.hub.InterruptDeposit(holder,bank.trialCoin,true);
                if (!bank.wallets.Deposit(holder, unchecked((uint)item.GetInstanceID()), money.Denomination,staged))
                {
                    if (probe) bank.AfterRefusal(machine,holder,item);
                    return false;
                }
                if (probe) throw new InvalidOperationException("Blocked handoff credited the guest.");
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                if (lockTrial && bank.wallets.Balance(holder) == 0) bank.blockedTrial = true;
                machine.NextDeposit = bank.now + 500;
                Debug.LogWarning("[ATM] Deposit delayed until account is writable. " + error.Message);
                return false;
            }
            if (bank.DepositTrial)
            {
                if (!bank.blockedTrial || !item.isActiveAndEnabled || holder == bank.session.LocalId)
                    throw new InvalidOperationException("Deposit trial missed the failed guest attempt.");
                bank.hub.InterruptDeposit(holder,bank.trialCoin);
            }
            machine.NextDeposit = bank.now + 200;
            bank.sendAt = 0;
            if (bundle)
                DownedFireGate.WithHandCollider(handItem.MainHoldingHand, () => bundle.RemoveChild(bundle.children[0]));
            if (bank.blockedHandoff) bank.firstSlot = machine;
            if (bank.handoff) bank.contacts++;
            bank.shared.Consume(item);
            if (bank.trial)
            {
                bank.credited = holder != bank.session.LocalId && bank.wallets.Balance(holder) == 50 &&
                    bank.wallets.Balance(bank.session.LocalId) == 0;
                Debug.Log($"[ATM] Deposit credited to guest={bank.credited} amount={money.Denomination}");
            }
            return false;
        }

        // Desktop fixture. Drive the real slot handler and compound hand with
        // a scripted clock so both retry boundaries can be checked exactly.
        internal static void TrialBundle(InteractionHand hand, Interactable parcel)
        {
            var bank = active;
            var machine = bank.machines.Values.First(m => m.Working);
            var host = bank.session.LocalId;
            var account = bank.wallets.Account(host);
            var bundle = parcel.GetComponent<MultiGrabInstance>();
            var first = bundle.children[0].GetComponent<Interactable>();
            var last = bundle.children[1].GetComponent<Interactable>();
            void Check(int expected, Interactable remaining)
            {
                if (bank.wallets.Balance(host) != expected || account.Balance != expected ||
                    bank.wallets.Balance(bank.session.Tracks.Keys.Single()) != 0 ||
                    hand.HoldingInteractable != remaining || first.isActiveAndEnabled ||
                    last.isActiveAndEnabled != (expected == 50))
                    throw new InvalidOperationException($"Unexpected partial deposit at {expected}, wallet={account.Balance} hand={hand.HoldingInteractable}");
                account.VerifyCheckout(expected,false);
            }
            long start = bank.now;
            try
            {
                Deposit(bank,machine,parcel.Rigidbody);
                Check(50,last);
                var coin = last.Rigidbody;
                bank.now = start+199;
                Deposit(bank,machine,coin);
                Check(50,last);
                bank.now++;
                using (account.LockDepositTrial()) Deposit(bank,machine,coin);
                if (machine.NextDeposit != start+700) throw new InvalidOperationException("Second coin missed locked save.");
                Check(50,last);
                bank.now = start+699;
                Deposit(bank,machine,coin);
                Check(50,last);
                bank.now++;
                Deposit(bank,machine,coin);
                Check(100,null);
                bank.now += 200;
                Deposit(bank,machine,coin);
                Check(100,null);
                Debug.Log("[ATM] PASS bundle deposit retained second coin through lock and paid holder twice.");
            }
            finally { bank.now = start; }
        }

        // Only the moved-outlet reader runs this in the isolated purchase Hub.
        // Exercise the real census and normal retry clock without enabling a
        // second machine, changing catalog assets or synthesizing receipts.
        private readonly bool movedReader;
        private int movedScans;
        private long lastScan;
        private void CheckMovedOutlet()
        {
            var machine = ids.Values.Single();
            if (!machine.Working) return;
            if (Object.FindObjectsByType<ATM>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length != 1)
                throw new InvalidOperationException("Expected one original Hub ATM.");
            if (movedScans >= 3 || (movedScans != 0 && now - lastScan < 1000))
                throw new InvalidOperationException("Unexpected moved ATM recovery cadence.");
            lastScan = now;
            var options = machine.Ui.denominations;
            var fifty = options.Single(d => d.amount == 50);
            if (!fifty.coin.TryGetAsset(out var coin) || !coin.TryGetProperty<ItemMoneyDef>(out var money) ||
                money.Denomination != 50 || !shared.Catalog.TryGetId(coin,out var product))
                throw new InvalidOperationException("Missing original 50-unit coin.");
            hub.CheckMovedReceipt(machine.Id,product,false);
            GameObject dormant = null;
            try
            {
                if (movedScans == 0)
                {
                    // A disabled neighbor must prevent redirection even if it
                    // is absent from the active-machine registration table.
                    dormant = new GameObject("Inactive ATM trial");
                    dormant.SetActive(false);
                    dormant.AddComponent<ATM>();
                }
                else if (movedScans == 1)
                {
                    // Restore the original array before yielding to Unity.
                    machine.Ui.denominations = options.Where(d => d.amount != 50).ToArray();
                }
                RecoverCash();
            }
            finally
            {
                if (dormant) Object.Destroy(dormant);
                if (movedScans == 1) machine.Ui.denominations = options;
            }
            hub.CheckMovedReceipt(machine.Id,product,movedScans == 2);
            string step = movedScans == 0 ? "neighbor" : movedScans == 1 ? "missing" : "available";
            Debug.Log($"[ATM] Moved scan={step} receipts=1 placed={(movedScans == 2 ? 1 : 0)} product={product}");
            movedScans++;
        }

        private void RecoverCash()
        {
            // Never redirect a receipt when another outlet may own it,
            // even if that machine is temporarily inactive or broken.
            bool soleOutlet = ids.Count == 1 &&
                Object.FindObjectsByType<ATM>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length == 1;
            foreach (var machine in ids.Values)
            {
                if (!machine.Working) continue;
                foreach (var d in machine.Ui.denominations)
                    if (d.amount > 0 && d.coin.TryGetAsset(out var coin) &&
                        coin.TryGetProperty<ItemMoneyDef>(out var money) && money.Denomination == d.amount)
                        hub.RestoreCash(machine.Id,d.amount,coin,machine.Outlet,soleOutlet);
            }
        }

        public void Update(long time)
        {
            now = time;
            if (hub != null && now >= nextRecovery)
            {
                nextRecovery = now + 1000;
                if (hub.HasPending)
                {
                    if (movedReader) CheckMovedOutlet();
                    else RecoverCash();
                }
            }
            if (!guest && now >= sendAt)
            {
                session.PublishBalances(wallets);
                sendAt = now + 250;
            }
            if (!trial || finished || session.Tracks.Count == 0 || !session.ProfilesReady ||
                (session.CampaignEnabled && !session.HasPage)) return;
            if (started == 0)
            {
                started = now;
                if (!guest)
                {
                    wallets.Deposit(session.LocalId, 1, 50);
                    test.Ui.Withdraw(50);
                }
                slotPoint = test.Slot.transform.position;
                foreach (var col in test.Slot.GetComponentsInChildren<Collider>())
                {
                    if (col.isTrigger) slotPoint = col.bounds.center;
                }
                Debug.Log($"[ATM] Trial slot={test.Slot.transform.position} outlet={test.Outlet.position}");
            }
            if (now - started > 12000)
                throw new TimeoutException($"ATM trial timed out. Coin={firstCoin} grip={grabbed} balance={session.LocalBalance} credited={credited} paid={paid}");
            if (guest && session.LocalBalance == 50 && !requested)
            {
                test.Ui.OpenWithdrawMenu();
                test.Ui.Withdraw(50);
                requested = true;
                Debug.Log("[ATM] Guest requested local withdrawal.");
            }
            if (guest && requested && session.LocalBalance == 0 &&
                shared.States().Any(s => s.Content == trialCoin && s.Id != firstCoin && s.Owner == 0)) paid = true;
            if (!paid) return;
            if (paidAt == 0) paidAt = now;
            if (now - paidAt < 750) return;
            if (shared.States().Count(s => s.Content == trialCoin) != 1 || session.LocalBalance != 0) throw new InvalidOperationException("Duplicate ATM payout.");
            Debug.Log("[ATM] PASS transferred coin, private balance and single shared payout");
            finished = true;
        }

        public PoseFrame Reach(PoseFrame frame, long time)
        {
            if ((!trial && !handoff) || !guest || requested || finished) return frame;
            if (handoff && firstCoin == 0)
            {
                var coins = shared.States().Where(s => s.Content == trialCoin).ToArray();
                if (coins.Length >= 2) { moved = true; return frame; }
                if (!moved || coins.Length != 1 || coins[0].Owner != 0 || session.LocalBalance != 0) return frame;
            }
            foreach (var state in shared.States())
            {
                if (state.Content != trialCoin) continue;
                if (firstCoin == 0) firstCoin = state.Id;
                if (state.Id != firstCoin) continue;
                if (grabbed == 0)
                {
                    initial = state.Pose;
                    if (state.Owner == session.LocalId)
                    {
                        grabbed = time;
                        Debug.Log("[ATM] Guest grabbed host payout.");
                    }
                }
            }
            if (firstCoin == 0) return frame;
            var start = new Vector3(initial.X, initial.Y, initial.Z);
            var end = slotPoint;
            var forward = test.Ui.transform.forward;
            float t = grabbed == 0 ? 0 : (time - grabbed) / 450f;
            var via = start + forward * .24f;
            var near = end + forward * .24f;
            var pos = t < 1 ? Vector3.Lerp(start, via, t) : t < 2 ? Vector3.Lerp(via, near, t - 1) :
                Vector3.Lerp(near, end, t - 2);
            var hand = new TrackedPose(pos.x, pos.y, pos.z, 0, 0, 0, 1);
            var eye = pos + Vector3.up * .3f + test.Ui.transform.forward * .5f;
            var head = new TrackedPose(eye.x, eye.y, eye.z, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand), false, true);
        }

        public void Dispose()
        {
            session.WithdrawalRequested -= Withdraw;
            if (active != this) return;
            active = null;
            patch.UnpatchSelf();
        }
    }
}
