using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    internal enum LoanState : uint
    {
        Sending,
        // The host's copy is in the room and the guest's own item is hidden.
        Placed,
        // The host could not use it. The guest's item never left.
        Refused,
        // The copy is gone and the guest's item is theirs again.
        Returned,
        // Somebody kept the copy. The guest's item has to go.
        Settled
    }

    public sealed partial class PoseSession
    {
        // A guest lends the host an item it put down, so everybody can use it.
        // Nothing leaves the guest until the host says Settled. In a facility
        // that is at once, because an item there belongs to whoever holds it.
        internal const int MaxLoan = 256 * 1024, MaxLoans = 24;
        private const int LoanStatusSize = 56;
        private const uint LoanWithdraw = uint.MaxValue;
        private const long LoanSilence = 3000;

        private sealed class LoanOut
        {
            internal byte[] Data;
            internal bool[] Received;
            internal LoanState State;
            internal uint Item;
            internal long Next, Heard;
            internal int Sent;
            internal bool Back;
        }
        private sealed class LoanIn
        {
            internal ulong Owner;
            internal byte[] Data;
            internal bool[] Received;
            internal bool Ready, Taken, Back;
            internal LoanState State;
            internal uint Item;
            internal long Next;
        }
        private readonly Dictionary<Guid, LoanOut> lent = new Dictionary<Guid, LoanOut>();
        private readonly Dictionary<Guid, LoanIn> borrowed = new Dictionary<Guid, LoanIn>();
        // Answers outlive their loans, because the other side may ask again.
        private readonly Dictionary<Guid, LoanState> loanAnswers = new Dictionary<Guid, LoanState>();
        private readonly byte[] loanPacket = new byte[DeliveryHeader + DeliveryChunk], loanStatus = new byte[LoanStatusSize];
        private long loanNow;

        private static bool Final(LoanState state) => state >= LoanState.Refused;

        internal bool CanLend => lent.Count < MaxLoans;

        internal bool Lend(Guid id, byte[] data)
        {
            if (host == null || !CampaignEnabled || Sandbox || CampaignSeed.HasValue && !Playing || id == Guid.Empty || lent.ContainsKey(id) ||
                lent.Count >= MaxLoans || data == null || data.Length == 0 || data.Length > MaxLoan) return false;
            lent.Add(id, new LoanOut { Data = data, Received = new bool[(data.Length + DeliveryChunk - 1) / DeliveryChunk], Heard = loanNow });
            return true;
        }

        internal LoanState? Lent(Guid id, out uint item)
        {
            item = 0;
            if (!lent.TryGetValue(id, out var loan)) return null;
            item = loan.Item;
            return loan.State;
        }

        internal void AskBack(Guid id) { if (lent.TryGetValue(id, out var loan)) loan.Back = true; }
        internal void CloseLoan(Guid id) => lent.Remove(id);

        // Host: complete offers that are not in the room yet.
        internal bool NextLoan(out Guid id, out ulong owner, out byte[] data)
        {
            foreach (var entry in borrowed)
            {
                if (!entry.Value.Ready || entry.Value.Taken) continue;
                id = entry.Key;
                owner = entry.Value.Owner;
                data = entry.Value.Data;
                entry.Value.Taken = true;
                entry.Value.Data = null;
                return true;
            }
            id = Guid.Empty;
            owner = 0;
            data = null;
            return false;
        }

        internal bool WantsBack(Guid id) => !borrowed.TryGetValue(id, out var loan) || loan.Back || !routes.ContainsKey(loan.Owner);

        internal void AnswerLoan(Guid id, LoanState state, uint item = 0)
        {
            if (!borrowed.TryGetValue(id, out var loan)) return;
            loan.State = state;
            loan.Item = item;
            loan.Next = loanNow + 250;
            if (routes.TryGetValue(loan.Owner, out var route)) SendLoanStatus(loan.Owner, route, id, state, item);
            if (!Final(state)) return;
            RememberLoan(id, state);
            borrowed.Remove(id);
        }

        private void RememberLoan(Guid id, LoanState state)
        {
            if (loanAnswers.Count > 4000) loanAnswers.Clear();
            loanAnswers[id] = state;
        }

        private void TickLoans(long now)
        {
            loanNow = now;
            if (host == null)
            {
                List<Guid> gone = null;
                foreach (var entry in borrowed)
                {
                    var loan = entry.Value;
                    if (!routes.TryGetValue(loan.Owner, out var route))
                    {
                        // Items in the room are cleared by the scene code first.
                        if (loan.State == LoanState.Sending && !loan.Taken) (gone ??= new List<Guid>()).Add(entry.Key);
                        continue;
                    }
                    if (loan.State != LoanState.Placed || now < loan.Next) continue;
                    loan.Next = now + 250;
                    SendLoanStatus(loan.Owner, route, entry.Key, loan.State, loan.Item);
                }
                if (gone != null) foreach (var id in gone) borrowed.Remove(id);
                return;
            }
            foreach (var entry in lent)
            {
                var loan = entry.Value;
                if (Final(loan.State) || now < loan.Next) continue;
                loan.Next = now + 120;
                if (loan.Back || now - loan.Heard > LoanSilence)
                {
                    // The host answers with what really happened to it.
                    loan.Next = now + 200;
                    SendLoan(entry.Key, LoanWithdraw, null, 0);
                    continue;
                }
                if (loan.State != LoanState.Sending) continue;
                // The first time through there is nothing to wait for. Only what got lost goes again, and later.
                if (loan.Sent < loan.Received.Length)
                {
                    for (int n = 0; n < 12 && loan.Sent < loan.Received.Length; n++, loan.Sent++) SendLoan(entry.Key, (uint)loan.Sent, loan.Data, loan.Sent);
                    loan.Next = now + (loan.Sent < loan.Received.Length ? 15 : 120);
                    continue;
                }
                int sent = 0;
                for (int i = 0; i < loan.Received.Length && sent < 8; i++)
                    if (!loan.Received[i]) { SendLoan(entry.Key, (uint)i, loan.Data, i); sent++; }
                if (sent == 0) { SendLoan(entry.Key, 0, loan.Data, 0); loan.Next = now + 300; }
            }
        }

        private void SendLoan(Guid id, uint index, byte[] data, int chunk)
        {
            int start = chunk * DeliveryChunk, length = data == null ? 0 : Math.Min(DeliveryChunk, data.Length - start);
            PosePacket.WriteHeader(loanPacket, session, room, 69, LocalId);
            id.ToByteArray().CopyTo(loanPacket, 32);
            PosePacket.Write(loanPacket, 48, index);
            PosePacket.Write(loanPacket, 52, (uint)(data?.Length ?? 0));
            PosePacket.Write(loanPacket, 56, (uint)length);
            if (length != 0) Array.Copy(data, start, loanPacket, DeliveryHeader, length);
            Send(loanPacket, host, DeliveryHeader + length);
        }

        private void SendLoanStatus(ulong owner, IPEndPoint route, Guid id, LoanState state, uint value)
        {
            PosePacket.WriteHeader(loanStatus, session, room, 70, owner);
            id.ToByteArray().CopyTo(loanStatus, 32);
            PosePacket.Write(loanStatus, 48, (uint)state);
            PosePacket.Write(loanStatus, 52, value);
            Send(loanStatus, route, LoanStatusSize);
        }

        private bool ReceiveLoan(IPEndPoint source, int length)
        {
            if (!CampaignEnabled || Sandbox && host == null) return false;
            if (host != null)
            {
                if (!PosePacket.ReadHeader(incoming, length, session, room, 70, LoanStatusSize, out var player) || player != LocalId) return false;
                uint word = PosePacket.Read(incoming, 48), value = PosePacket.Read(incoming, 52);
                if (word > (uint)LoanState.Settled || !lent.TryGetValue(IncomingId(), out var loan)) return false;
                var state = (LoanState)word;
                if (Final(loan.State)) return true;
                loan.Heard = loanNow;
                if (state == LoanState.Sending)
                {
                    if (value >= loan.Received.Length) return false;
                    loan.Received[value] = true;
                    return true;
                }
                loan.State = state;
                loan.Item = value;
                loan.Data = null;
                return true;
            }
            if (length < DeliveryHeader || !PosePacket.ReadHeader(incoming, length, session, room, 69, length, out var sender) ||
                !routes.TryGetValue(sender, out var route) || !route.Equals(source)) return false;
            var id = IncomingId();
            uint at = PosePacket.Read(incoming, 48), total = PosePacket.Read(incoming, 52), size = PosePacket.Read(incoming, 56);
            if (id == Guid.Empty || length != DeliveryHeader + size) return false;
            if (loanAnswers.TryGetValue(id, out var answer)) { SendLoanStatus(sender, route, id, answer, 0); return true; }
            borrowed.TryGetValue(id, out var item);
            if (item != null && item.Owner != sender) return false;
            if (at == LoanWithdraw)
            {
                if (item != null && item.Taken) { item.Back = true; return true; }
                borrowed.Remove(id);
                RememberLoan(id, LoanState.Returned);
                SendLoanStatus(sender, route, id, LoanState.Returned, 0);
                return true;
            }
            if (total == 0 || total > MaxLoan || at * (ulong)DeliveryChunk >= total || size != Math.Min(DeliveryChunk, total - at * DeliveryChunk)) return false;
            if (item == null)
            {
                int open = 0;
                foreach (var other in borrowed.Values) if (other.Owner == sender) open++;
                if (open >= MaxLoans || CampaignSeed.HasValue && !Playing) return false;
                borrowed.Add(id, item = new LoanIn { Owner = sender, Data = new byte[total],
                    Received = new bool[(total + DeliveryChunk - 1) / DeliveryChunk] });
            }
            if (!item.Ready)
            {
                if (item.Data.Length != total) return false;
                Array.Copy(incoming, DeliveryHeader, item.Data, at * DeliveryChunk, size);
                item.Received[at] = true;
                item.Ready = Array.TrueForAll(item.Received, got => got);
            }
            SendLoanStatus(sender, route, id, LoanState.Sending, at);
            return true;
        }
    }
}
