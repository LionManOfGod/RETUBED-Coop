using System;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly bool outfitLossTrial =
            Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DISCONNECT") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OUTFIT_LOSS") == "1";

        internal uint[] ReturnTokens(ulong owner) =>
            transferredWear.Where(p => p.Item1 == owner).Select(p => p.Item2).OrderBy(token => token).ToArray();

        internal bool BurstPayment { get; set; }
        private uint? interrupted;
        private ulong payer;

        internal void FundBurst(ulong id, Wallets wallets)
        {
            if (!BurstPayment) return;
            if (!Playing || id != ThirdActor || wallets.Account(id) == null || wallets.Balance(id) != 0 ||
                !wallets.Deposit(id,uint.MaxValue-6,100))
                throw new InvalidOperationException("Missing isolated campaign wallet.");
            payer = id;
            PublishBalances(wallets);
            WithdrawalRequested += (owner,machine,amount,pose) =>
            {
                if (machine != uint.MaxValue) return;
                if (owner != payer || amount != 50 || !interrupted.HasValue || wallets.Balance(owner) != 100 ||
                    !wallets.Withdraw(owner,amount,() => true) || wallets.Account(owner).Balance != 50)
                    throw new InvalidOperationException("Invalid burst debit.");
                wallets.Account(owner).VerifyCheckout(50,false);
                PublishBalances(wallets);
                Debug.Log($"[Burst] paid owner={owner} request={interrupted} balance={wallets.Balance(owner)}");
            };
        }

        internal void VerifyBurst(Wallets wallets)
        {
            if (!BurstPayment) return;
            if (payer != ThirdActor || wallets.Balance(payer) != 50)
                throw new InvalidOperationException("Changed payment after disconnect.");
            wallets.Account(payer).VerifyCheckout(50,false);
            Debug.Log($"[Burst] reconciled owner={payer} request={interrupted} balance=50");
        }

        // Drop one valid request before deduplication. The normal retry must
        // carry the same sequence. The fixture has no physical ATM outlet.
        partial void InterruptPayment(ulong id,uint machine,uint sequence,ref bool drop)
        {
            if (!BurstPayment || machine != uint.MaxValue || id != payer) return;
            if (interrupted.HasValue)
            {
                if (interrupted != sequence) throw new InvalidOperationException("Unexpected new withdrawal.");
                return;
            }
            var look = Looks[id];
            if (!personalGear.TryGetValue(id,out var slots) || look.RightStack != 2)
                throw new InvalidOperationException("Expected pending stack.");
            var current = new System.Collections.Generic.List<uint>();
            foreach (var item in slots)
                if (item.Snapshot != null && item.Sequence == look.Sequence[0]) current.Add(item.Token);
            interrupted = sequence;
            drop = true;
            Debug.Log($"[Burst] interrupted owner={id} request={sequence} seq={look.Sequence[0]} current={string.Join(",",current)}");
        }

        // Observe complete outfits at acceptance, before another packet in
        // the same frame can supersede the one displayed by the avatar.
        partial void TrialOutfitReceived(ulong id, Appearance look)
        {
            if (outfitLossTrial && Playing && (ThirdActor == 0 || ThirdActor == id))
                Debug.Log($"[OutfitLoss] received seq={look.Sequence[0]} stamp={look.EquipmentStamp} rightStack={look.RightStack} player={id}");
        }
    }
}
