using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private bool testPayment;
        private ItemDef unit;
        private Vector3 slotPoint, coinPoint;
        private uint coinContent, handled;
        private long coinStarted, paidAt, picked;
        private int previous = -1, spawned, denomination, unlockEvents;

        private bool checkedCoin, checkingCoin;

        private void CheckDownedCoin(ulong payer, int index, Rigidbody body, Interactable held)
        {
            if (checkingCoin) throw new InvalidOperationException("Downed player reached coin consumption.");
            var member = targets[payer].Member;
            var before = member.Phase;
            var gate = locks[index];
            int paid = (int)balance.GetValue(gate);
            long ready = cooldown[index];
            checkingCoin = true;
            try
            {
                member.Phase = Life.Down;
                Deposit(index,body);
                if (!held || shared.CurrentHolder(held,now) != payer || gate.Unlocked || unlockEvents != 0 ||
                    (int)balance.GetValue(gate) != paid || cooldown[index] != ready)
                    throw new InvalidOperationException("Downed contact spent the coin or changed the lock.");
            }
            finally { member.Phase = before; checkingCoin = false; }
            checkedCoin = true;
            Debug.Log("[CoinTrial] PASS downed guest blocked with coin intact");
        }

        private void PreparePayment()
        {
            var gate = locks.First(l => l.isActiveAndEnabled && !l.Unlocked);
            if (gate != locks[0]) throw new InvalidOperationException("First coin lock unavailable.");
            unit = ContentLoadManager.GetAssetsOfType<ItemDef>().First(i =>
                i.TryGetProperty<ItemMoneyDef>(out var money) && money.Denomination == 50);
            denomination = 50;
            gate.Cost = 2 * denomination;
            gate.onUnlock.AddListener(CountUnlock);
            if (!new CombatItems().TryGetId(unit, out coinContent)) throw new InvalidOperationException();
            var trigger = gate.depositSlot.GetComponentsInChildren<Collider>().First(c => c.isTrigger);
            slotPoint = trigger.bounds.center;
            coinPoint = slotPoint + gate.depositSlot.transform.forward * .22f;
            Debug.Log($"[CoinTrial] Slot {slotPoint} coin {coinPoint} value {denomination}");
        }

        internal CoinSlot TrialSlot() => locks[0].depositSlot;
        internal int TrialPaid() => locks == null || locks.Length == 0 ? -1 : (int)balance.GetValue(locks[0]);
        internal void TrialUnpaid() { if (locks[0].Unlocked) throw new InvalidOperationException("The coin lock is open already."); locks[0].Cost = 2000; }

        private void CountUnlock() => unlockEvents++;

        private void CheckPayment()
        {
            if (!testPayment) return;
            if (coinStarted == 0) coinStarted = now;
            var gate = locks[0];
            int paid = (int)balance.GetValue(gate);
            if (now - coinStarted > 18000) throw new TimeoutException($"Coin lock balance={paid} held={handled} spawn={spawned}");
            if (paid != previous)
            {
                if (paid != (previous < 0 ? 0 : previous + denomination) || gate.Unlocked != (paid == gate.Cost))
                    throw new InvalidOperationException("Unexpected coin lock transition.");
                previous = paid;
                paidAt = now;
                picked = 0;
                Debug.Log($"[CoinTrial] Balance={paid} unlocked={gate.Unlocked}");
            }
            if (now - paidAt < 900) return;
            if (gate.Unlocked)
            {
                if (!guest && unlockEvents == 0) return;
                if (unlockEvents != (guest ? 0 : 1)) throw new InvalidOperationException("Duplicate unlock event.");
                if (gate.depositSlot.enabled || (!guest && (spawned != 2 || !checkedCoin))) throw new InvalidOperationException("Invalid slot state.");
                if (shared.States().Any(s => s.Id == handled && handled != 0)) return;
                gate.onUnlock.RemoveListener(CountUnlock);
                testPayment = false;
                Debug.Log("[CoinTrial] PASS two guest payments and one unlock");
                return;
            }
            if (guest || spawned > paid / denomination) return;
            var item = Items.SpawnItem(unit, coinPoint, Quaternion.identity).GetComponent<Interactable>();
            item.Rigidbody.useGravity = false;
            shared.Register(item);
            spawned++;
        }

        private PoseFrame PayPose(PoseFrame frame)
        {
            var p = coinPoint;
            foreach (var item in shared.States())
            {
                if (item.Content != coinContent || Vector3.Distance(Point(item.Pose), coinPoint) > .45f) continue;
                if (item.Id != handled && item.Owner == session.LocalId)
                {
                    picked = now;
                    handled = item.Id;
                    Debug.Log("[CoinTrial] Guest holding " + handled);
                }
            }
            if (picked != 0) p = Vector3.Lerp(p, slotPoint, (now - picked)/500f);
            var hand = new TrackedPose(p.x,p.y,p.z,0,0,0,1);
            var head = new TrackedPose(p.x,p.y+.05f,p.z,0,0,0,1);
            // Release after each deposit before reaching for another coin.
            bool grip = previous == 0 || (previous < 2*denomination && now-paidAt > 600);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,hand,hand),false,grip);
        }
    }
}
