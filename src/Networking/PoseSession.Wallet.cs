using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int BalanceSize = 40;
        private readonly byte[] walletPacket = new byte[BalanceSize];
        private uint walletSequence;
        public int LocalBalance { get; private set; }
        private bool hasBalance;
        private readonly byte[] withdrawal = new byte[48];
        private long requestUntil, retryAt;
        private uint withdrawalSequence;
        public event Action<ulong, uint, int, PoseFrame> WithdrawalRequested;

        public bool Withdraw(uint machine, int amount, long now)
        {
            if (Sandbox || host == null || !localFrame.Head.IsValid || now < requestUntil ||
                machine == 0 || amount <= 0 || amount > LocalBalance) return false;
            PosePacket.WriteHeader(withdrawal, session, room, 13, LocalId);
            PosePacket.Write(withdrawal, 32, ++withdrawalSequence);
            PosePacket.Write(withdrawal, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(withdrawal, 40, machine);
            PosePacket.Write(withdrawal, 44, (uint)amount);
            requestUntil = now + 450;
            retryAt = now;
            RetryWithdrawal(now);
            return true;
        }

        private void RetryWithdrawal(long now)
        {
            if (Sandbox || now >= requestUntil || now < retryAt) return;
            Send(withdrawal, host, withdrawal.Length);
            retryAt = now + 100;
        }

        private bool ReceiveWithdrawal(IPEndPoint source, int length, long now)
        {
            if (Sandbox || host != null || !PosePacket.ReadHeader(incoming, length, session, room, 13, 48,
                out ulong id) || !routes.TryGetValue(id, out var route) || !route.Equals(source)) return false;
            var track = tracks[id];
            uint sequence = PosePacket.Read(incoming, 32);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - PosePacket.Read(incoming, 36)));
            uint machine = PosePacket.Read(incoming, 40);
            uint amount = PosePacket.Read(incoming, 44);
            if (machine == 0 || amount == 0 || amount > int.MaxValue || age < -100 || age > 500 ||
                now - track.ReceivedAt > 250 || (track.LastWithdrawal.HasValue &&
                (unchecked((int)(sequence - track.LastWithdrawal.Value)) <= 0 ||
                now - track.WithdrewAt < 400))) return false;
            track.LastWithdrawal = sequence;
            track.WithdrewAt = now;
            WithdrawalRequested?.Invoke(id, machine, (int)amount, track.Latest);
            return true;
        }

        public void PublishBalances(Wallets wallets)
        {
            if (Sandbox || host != null) return;
            LocalBalance = wallets.Balance(LocalId);
            ++walletSequence;
            foreach (var route in routes)
            {
                PosePacket.WriteHeader(walletPacket, session, room, 12, route.Key);
                PosePacket.Write(walletPacket, 32, walletSequence);
                PosePacket.Write(walletPacket, 36, (uint)wallets.Balance(route.Key));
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
            walletSequence = sequence;
            hasBalance = true;
            LocalBalance = (int)value;
            return true;
        }
    }
}
