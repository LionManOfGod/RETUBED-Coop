using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int BalanceSize = 96;
        // Everything co-op has paid this player minus everything it charged.
        internal int? CashTotal { get; private set; }
        internal Guid UploadScope { get; set; }
        internal Guid RewardId { get; private set; }
        internal Resources3 Earned { get; private set; }
        internal int EarnedXP { get; private set; }
        // Guest only. What the host may do to this player's own save.
        internal readonly SaveGuard Guard = new SaveGuard();
        private readonly byte[] walletPacket = new byte[BalanceSize];
        private uint walletSequence;
        public int LocalBalance { get; private set; }
        private bool hasBalance;
        private readonly byte[] withdrawal = new byte[52];
        private long requestUntil, retryAt;
        private uint withdrawalSequence;
        public event Action<ulong, uint, int, PoseFrame> WithdrawalRequested;

        public bool Withdraw(uint machine, int amount, long now)
        {
            if (Sandbox || host == null || !CanInteract(LocalId) || !localFrame.Head.IsValid || now < requestUntil ||
                machine == 0 || amount <= 0 || amount > LocalBalance) return false;
            PosePacket.WriteHeader(withdrawal, session, room, 13, LocalId);
            PosePacket.Write(withdrawal, 32, ++withdrawalSequence);
            PosePacket.Write(withdrawal, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(withdrawal, 40, machine);
            PosePacket.Write(withdrawal, 44, (uint)amount);
            PosePacket.Write(withdrawal, 48, LocalHealth?.Revision ?? 0);
            requestUntil = now + 450;
            retryAt = now;
            Guard.Ask(amount, now);
            RetryWithdrawal(now);
            return true;
        }

        private void RetryWithdrawal(long now)
        {
            if (Sandbox || now >= requestUntil) return;
            if (!CanInteract(LocalId)) { requestUntil = 0; return; }
            if (now < retryAt) return;
            Send(withdrawal, host, withdrawal.Length);
            retryAt = now + 100;
        }

        partial void InterruptPayment(ulong id,uint machine,uint sequence,ref bool drop);

        private bool ReceiveWithdrawal(IPEndPoint source, int length, long now)
        {
            if (Sandbox || host != null || !PosePacket.ReadHeader(incoming, length, session, room, 13, withdrawal.Length,
                out ulong id) || !routes.TryGetValue(id, out var route) || !route.Equals(source)) return false;
            var track = tracks[id];
            uint sequence = PosePacket.Read(incoming, 32);
            uint stamp = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            uint machine = PosePacket.Read(incoming, 40);
            uint amount = PosePacket.Read(incoming, 44);
            // A delayed withdrawal must not consume the returning player's
            // first sequence, even if it still fits the normal age window.
            if (track.PredatesResume(stamp) || machine == 0 || amount == 0 || amount > int.MaxValue ||
                age < -100 || age > 500 ||
                now - track.ReceivedAt > 250 || (track.LastWithdrawal.HasValue &&
                (unchecked((int)(sequence - track.LastWithdrawal.Value)) <= 0 ||
                now - track.WithdrewAt < 400))) return false;
            bool drop = false;
            InterruptPayment(id,machine,sequence,ref drop);
            if (drop) return false;
            // Consume the sequence even on denial so retries cannot pay after revival.
            track.LastWithdrawal = sequence;
            if (!track.AllowsInput(stamp, PosePacket.Read(incoming, 48)) || !CanInteract(id)) return false;
            track.WithdrewAt = now;
            WithdrawalRequested?.Invoke(id, machine, (int)amount, track.Latest);
            return true;
        }

        public void PublishBalances(Wallets wallets)
        {
            if (Sandbox || host != null) return;
            LocalBalance = wallets.Balance(LocalId);
            var local = wallets.Account(LocalId);
            if (local != null)
            {
                RewardId = local.RewardId;
                Earned = new Resources3(local.Meat, local.Metal, local.Mustard);
                EarnedXP = local.Experience;
                CashTotal = wallets.CashTotal(LocalId);
            }
            ++walletSequence;
            foreach (var route in routes)
            {
                PosePacket.WriteHeader(walletPacket, session, room, 12, route.Key);
                PosePacket.Write(walletPacket, 32, walletSequence);
                PosePacket.Write(walletPacket, 36, (uint)wallets.Balance(route.Key));
                var account = wallets.Account(route.Key);
                PosePacket.Write(walletPacket, 40, (uint)(account?.Meat ?? 0));
                PosePacket.Write(walletPacket, 44, (uint)(account?.Metal ?? 0));
                PosePacket.Write(walletPacket, 48, (uint)(account?.Mustard ?? 0));
                PosePacket.Write(walletPacket, 52, (uint)(account?.Experience ?? 0));
                (account?.RewardId ?? Guid.Empty).ToByteArray().CopyTo(walletPacket, 56);
                UploadScope.ToByteArray().CopyTo(walletPacket,72);
                var total = wallets.CashTotal(route.Key);
                PosePacket.Write(walletPacket,88,total.HasValue ? 1u : 0u);
                PosePacket.Write(walletPacket,92,unchecked((uint)(total ?? 0)));
                Send(walletPacket, route.Value, BalanceSize);
            }
        }

        private bool ReceiveBalance(int length)
        {
            if (Sandbox || host == null || !PosePacket.ReadHeader(incoming, length, session, room,
                12, BalanceSize, out ulong recipient) || recipient != LocalId) return false;
            uint sequence = PosePacket.Read(incoming, 32);
            uint value = PosePacket.Read(incoming, 36);
            if (value > int.MaxValue || (hasBalance && unchecked((int)(sequence - walletSequence)) <= 0)) return false;
            int meat = (int)PosePacket.Read(incoming,40), metal = (int)PosePacket.Read(incoming,44);
            int mustard = (int)PosePacket.Read(incoming,48), xp = (int)PosePacket.Read(incoming,52);
            var bytes = new byte[16];
            Array.Copy(incoming, 56, bytes, 0, 16);
            var ledger = new Guid(bytes);
            if ((meat | metal | mustard | xp) < 0 || (ledger == Guid.Empty && (meat | metal | mustard | xp) != 0)) return false;
            Array.Copy(incoming,72,bytes,0,16);
            var scope = new Guid(bytes);
            if (UploadScope != Guid.Empty && scope != UploadScope) return false;
            if (PosePacket.Read(incoming,88) > 1) return false;
            CashTotal = PosePacket.Read(incoming,88) == 1 ? unchecked((int)PosePacket.Read(incoming,92)) : (int?)null;
            UploadScope = scope;
            RewardId = ledger;
            Earned = new Resources3(meat, metal, mustard);
            EarnedXP = xp;
            walletSequence = sequence;
            hasBalance = true;
            LocalBalance = (int)value;
            return true;
        }
    }
}
