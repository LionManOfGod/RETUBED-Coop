using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    // Runs in the guest's game and decides what a host's reports may do to the
    // guest's own save. The host runs the campaign, so its totals are requests:
    // - money leaves only for a payment this player started
    // - unusually large rewards wait until this player accepts them
    // Items, materials and XP are never taken away.
    internal sealed class SaveGuard
    {
        // Counts what arrived since joining or since the last approval.
        internal sealed class Meter
        {
            private readonly int limit;
            private long used, allowed;
            internal int Held { get; private set; }
            internal Meter(int limit) => this.limit = limit;

            internal bool Take(long amount, bool refused)
            {
                Held = 0;
                if (amount <= 0) return true;
                bool approved = amount <= allowed;
                allowed = 0;
                if (!refused && (approved || used + amount <= limit))
                {
                    used = approved ? 0 : used + amount;
                    return true;
                }
                Held = (int)Math.Min(int.MaxValue, amount);
                return false;
            }

            // Approval covers what was on screen, not whatever is sent next.
            internal void Approve() => allowed = Held;
        }

        internal const int MoneyLimit = 5000, MaterialLimit = 1000, ExperienceLimit = 5000, ItemLimit = 60;
        // Long enough for a slow checkout. A payment can arrive netted against a
        // reward, and its unused approval should not linger.
        internal const long PaymentMs = 15000;
        private readonly Meter money = new(MoneyLimit), material = new(MaterialLimit), experience = new(ExperienceLimit);
        private int items, wanted;
        private bool heldItem;

        internal bool Refused { get; private set; }
        internal bool Holding => (money.Held | material.Held | experience.Held) != 0 || heldItem;
        internal bool Asking => Holding && !Refused;
        internal bool Earn(long amount) => money.Take(amount, Refused);
        internal bool Materials(long amount) => material.Take(amount, Refused);
        internal bool Experience(long amount) => experience.Take(amount, Refused);
        internal bool RoomForItem => !(heldItem = wanted == 0 && items >= ItemLimit);
        internal void StoredItem() { if (wanted > 0) wanted--; else items++; }
        // An item this player put in their inventory needs no other approval.
        internal void AskItem() => wanted++;
        internal void CancelItem() { if (wanted > 0) wanted--; }

        internal void Accept()
        {
            if (!Asking) return;
            money.Approve();
            material.Approve();
            experience.Approve();
            if (heldItem) items = 0;
            heldItem = false;
        }

        // Refused rewards stay with the host. A later visit offers them again.
        internal void Refuse() { if (Holding) Refused = true; }

        internal string Question
        {
            get
            {
                var parts = new List<string>();
                if (money.Held != 0) parts.Add($"${money.Held:N0}");
                if (material.Held != 0) parts.Add($"{material.Held:N0} materials");
                if (experience.Held != 0) parts.Add($"{experience.Held:N0} XP");
                if (heldItem) parts.Add($"over {ItemLimit} items");
                return "Large reward from the host: " + string.Join(", ", parts);
            }
        }

        private sealed class Payment { internal ulong Key; internal int Amount; internal long Until; }
        private readonly List<Payment> asked = new();
        private readonly HashSet<ulong> settled = new();
        private ulong next = 1UL << 63;

        // A withdrawal or trade started by this player.
        internal void Ask(int amount, long now, long lasts = PaymentMs) => Ask(next++, amount, now, lasts);

        // A box held at a counter is reported every frame. It pays once, at the
        // lowest price this player saw.
        internal void Ask(ulong key, int amount, long now, long lasts = PaymentMs)
        {
            if (amount <= 0 || settled.Contains(key)) return;
            var payment = asked.Find(p => p.Key == key);
            if (payment == null) asked.Add(payment = new Payment { Key = key, Amount = amount });
            payment.Amount = Math.Min(amount, payment.Amount);
            payment.Until = now + lasts;
        }

        // Returns how much of a charge the save should pay.
        internal int Pay(long charge, long now)
        {
            long paid = 0;
            asked.RemoveAll(p => p.Until < now);
            foreach (var payment in asked)
            {
                if (paid == charge) break;
                int part = (int)Math.Min(charge - paid, payment.Amount);
                paid += part;
                payment.Amount -= part;
                if (payment.Amount == 0) settled.Add(payment.Key);
            }
            asked.RemoveAll(p => p.Amount == 0);
            return (int)paid;
        }
    }
}