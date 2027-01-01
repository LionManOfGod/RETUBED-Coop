using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    internal enum GiftState : uint { Sending, Taken, Refused }

    public sealed partial class PoseSession
    {
        // The host sends a guest the real item it just picked up.
        // The host keeps its own copy put away until the guest says Taken.
        private const int GiftStatusSize = 56;
        private const uint GiftWithdraw = uint.MaxValue;

        private sealed class GiftOut
        {
            internal ulong Owner;
            internal byte[] Data;
            internal bool[] Received;
            internal GiftState State;
            internal bool Withdraw, Recalled;
            internal long Next;
            internal int Sent;
        }
        private sealed class GiftIn
        {
            internal byte[] Data;
            internal bool[] Received;
            internal bool Ready, Read;
        }
        private readonly Dictionary<Guid, GiftOut> gifts = new Dictionary<Guid, GiftOut>();
        private readonly Dictionary<Guid, GiftIn> arrivingGifts = new Dictionary<Guid, GiftIn>();
        // Guest: what became of each gift. Host: gifts it took back for good.
        private readonly Dictionary<Guid, GiftState> giftAnswers = new Dictionary<Guid, GiftState>();
        private readonly HashSet<Guid> revokedGifts = new HashSet<Guid>();
        private readonly Queue<Guid> revocations = new Queue<Guid>();
        private readonly byte[] giftPacket = new byte[DeliveryHeader + DeliveryChunk], giftStatus = new byte[GiftStatusSize];

        internal bool Give(ulong owner, Guid id, byte[] data)
        {
            if (host != null || !CampaignEnabled || CampaignSeed.HasValue && !Playing || Sandbox || id == Guid.Empty || gifts.ContainsKey(id) || !routes.ContainsKey(owner) ||
                data == null || data.Length == 0 || data.Length > MaxLoan) return false;
            gifts.Add(id, new GiftOut { Owner = owner, Data = data, Received = new bool[(data.Length + DeliveryChunk - 1) / DeliveryChunk] });
            return true;
        }

        internal GiftState Given(Guid id) => gifts.TryGetValue(id, out var gift) ? gift.State : GiftState.Refused;
        internal void WithdrawGift(Guid id) { if (gifts.TryGetValue(id, out var gift)) gift.Withdraw = true; }

        // The host is done with it. A revoked gift must not live on with the guest.
        internal void CloseGift(Guid id, bool revoke = false)
        {
            gifts.Remove(id);
            if (revoke) revokedGifts.Add(id);
        }

        // The host needs an item back that a guest already has. A guest that is
        // away hears about it when it returns.
        internal void Recall(ulong owner, Guid id)
        {
            gifts[id] = new GiftOut { Owner = owner, Withdraw = true, Recalled = true, Received = Array.Empty<bool>() };
        }

        internal bool NextGift(out Guid id, out byte[] data)
        {
            foreach (var entry in arrivingGifts)
            {
                if (!entry.Value.Ready || entry.Value.Read) continue;
                id = entry.Key;
                data = entry.Value.Data;
                entry.Value.Read = true;
                return true;
            }
            id = Guid.Empty;
            data = null;
            return false;
        }

        internal void AnswerGift(Guid id, bool taken)
        {
            arrivingGifts.Remove(id);
            giftAnswers[id] = taken ? GiftState.Taken : GiftState.Refused;
            SendGiftStatus(id, giftAnswers[id], 0);
        }

        internal bool NextRevocation(out Guid id) => revocations.TryDequeue(out id);

        // A half-sent item belongs to the level that is ending.
        private void ForgetTransfers()
        {
            gifts.Clear();
            arrivingGifts.Clear();
            giftAnswers.Clear();
            revokedGifts.Clear();
            revocations.Clear();
            lent.Clear();
            borrowed.Clear();
        }

        private void TickGifts(long now)
        {
            foreach (var entry in gifts)
            {
                var gift = entry.Value;
                if (gift.State != GiftState.Sending || now < gift.Next || !routes.TryGetValue(gift.Owner, out var route)) continue;
                gift.Next = now + 60;
                if (gift.Withdraw) { SendGift(gift.Owner, route, entry.Key, GiftWithdraw, null, 0); continue; }
                if (gift.Sent < gift.Received.Length)
                {
                    for (int n = 0; n < 12 && gift.Sent < gift.Received.Length; n++, gift.Sent++) SendGift(gift.Owner, route, entry.Key, (uint)gift.Sent, gift.Data, gift.Sent);
                    gift.Next = now + (gift.Sent < gift.Received.Length ? 15 : 90);
                    continue;
                }
                int sent = 0;
                for (int i = 0; i < gift.Received.Length && sent < 12; i++)
                    if (!gift.Received[i]) { SendGift(gift.Owner, route, entry.Key, (uint)i, gift.Data, i); sent++; }
                // Everything arrived but not the answer. Asking again repeats it.
                if (sent == 0) { SendGift(gift.Owner, route, entry.Key, 0, gift.Data, 0); gift.Next = now + 200; }
            }
        }

        private void SendGift(ulong owner, IPEndPoint route, Guid id, uint index, byte[] data, int chunk)
        {
            int start = chunk * DeliveryChunk, length = data == null ? 0 : Math.Min(DeliveryChunk, data.Length - start);
            PosePacket.WriteHeader(giftPacket, session, room, 71, owner);
            id.ToByteArray().CopyTo(giftPacket, 32);
            PosePacket.Write(giftPacket, 48, index);
            PosePacket.Write(giftPacket, 52, (uint)(data?.Length ?? 0));
            PosePacket.Write(giftPacket, 56, (uint)length);
            if (length != 0) Array.Copy(data, start, giftPacket, DeliveryHeader, length);
            Send(giftPacket, route, DeliveryHeader + length);
        }

        private void SendGiftStatus(Guid id, GiftState state, uint value)
        {
            PosePacket.WriteHeader(giftStatus, session, room, 72, LocalId);
            id.ToByteArray().CopyTo(giftStatus, 32);
            PosePacket.Write(giftStatus, 48, (uint)state);
            PosePacket.Write(giftStatus, 52, value);
            Send(giftStatus, host, GiftStatusSize);
        }

        private bool ReceiveGift(IPEndPoint source, int length)
        {
            if (!CampaignEnabled || Sandbox) return false;
            if (host == null)
            {
                if (!PosePacket.ReadHeader(incoming, length, session, room, 72, GiftStatusSize, out var sender) ||
                    !routes.TryGetValue(sender, out var route) || !route.Equals(source)) return false;
                var from = IncomingId();
                uint word = PosePacket.Read(incoming, 48), value = PosePacket.Read(incoming, 52);
                if (word > (uint)GiftState.Refused) return false;
                if (!gifts.TryGetValue(from, out var gift))
                {
                    if (word != (uint)GiftState.Taken || !revokedGifts.Contains(from)) return false;
                    SendGift(sender, route, from, GiftWithdraw, null, 0);
                    return true;
                }
                if (gift.Owner != sender) return false;
                if (gift.State != GiftState.Sending) return true;
                if (word == (uint)GiftState.Sending)
                {
                    if (value >= gift.Received.Length) return false;
                    gift.Received[value] = true;
                    return true;
                }
                if (gift.Recalled) { gifts.Remove(from); return true; }
                gift.State = (GiftState)word;
                gift.Data = null;
                return true;
            }
            if (length < DeliveryHeader || !PosePacket.ReadHeader(incoming, length, session, room, 71, length, out var player) || player != LocalId) return false;
            var id = IncomingId();
            uint at = PosePacket.Read(incoming, 48), total = PosePacket.Read(incoming, 52), size = PosePacket.Read(incoming, 56);
            if (id == Guid.Empty || length != DeliveryHeader + size) return false;
            if (at == GiftWithdraw)
            {
                // Not used yet: refuse it. Already used: the answer below stands,
                // unless the host has put its own copy back into the level.
                if (!giftAnswers.TryGetValue(id, out var past)) { AnswerGift(id, false); return true; }
                if (past == GiftState.Taken) revocations.Enqueue(id);
                SendGiftStatus(id, past, 0);
                return true;
            }
            if (giftAnswers.TryGetValue(id, out var answer)) { SendGiftStatus(id, answer, 0); return true; }
            if (total == 0 || total > MaxLoan || at * (ulong)DeliveryChunk >= total || size != Math.Min(DeliveryChunk, total - at * DeliveryChunk)) return false;
            if (!arrivingGifts.TryGetValue(id, out var item))
            {
                if (arrivingGifts.Count >= 8) return false;
                arrivingGifts.Add(id, item = new GiftIn { Data = new byte[total], Received = new bool[(total + DeliveryChunk - 1) / DeliveryChunk] });
            }
            if (!item.Ready)
            {
                if (item.Data.Length != total) return false;
                Array.Copy(incoming, DeliveryHeader, item.Data, at * DeliveryChunk, size);
                item.Received[at] = true;
                item.Ready = Array.TrueForAll(item.Received, got => got);
            }
            SendGiftStatus(id, GiftState.Sending, at);
            return true;
        }
    }
}
