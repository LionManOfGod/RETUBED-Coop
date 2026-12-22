using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Hub only. The host sends one saved item at a time to its owner's save.
        // Chunks repeat until acknowledged. The owner confirms once it is stored.
        internal const int MaxDelivery = 256 * 1024;
        private const int DeliveryHeader = 60, DeliveryChunk = 1000, DeliveryAck = 52;
        private const uint DeliveryDone = uint.MaxValue;
        internal Func<ulong, (Guid Id, byte[] Data)?> NextDelivery;
        internal Action<ulong, Guid> DeliveryStored;
        internal Func<Guid, bool> HasDelivery;
        internal Func<Guid, byte[], bool> StoreDelivery;

        private sealed class Outgoing
        {
            internal Guid Id;
            internal byte[] Data;
            internal bool[] Received;
            internal long Next;
        }
        private readonly Dictionary<ulong, Outgoing> deliveries = new Dictionary<ulong, Outgoing>();
        private readonly byte[] deliveryPacket = new byte[DeliveryHeader + DeliveryChunk], deliveryAck = new byte[DeliveryAck];
        private long nextDelivery;
        private Guid arrivingId;
        private byte[] arriving;
        private bool[] arrivedChunks;

        private void TickDelivery(long now)
        {
            if (host != null || NextDelivery == null || CampaignSeed.HasValue || Sandbox)
            {
                deliveries.Clear();
                return;
            }
            if (now < nextDelivery) return;
            nextDelivery = now + 60;
            foreach (var route in routes)
            {
                if (!profiles.ContainsKey(route.Key)) continue;
                if (!deliveries.TryGetValue(route.Key, out var item))
                {
                    var ready = NextDelivery(route.Key);
                    if (!ready.HasValue || ready.Value.Id == Guid.Empty || ready.Value.Data.Length == 0 ||
                        ready.Value.Data.Length > MaxDelivery) continue;
                    item = new Outgoing { Id = ready.Value.Id, Data = ready.Value.Data,
                        Received = new bool[(ready.Value.Data.Length + DeliveryChunk - 1) / DeliveryChunk] };
                    deliveries.Add(route.Key, item);
                }
                if (now < item.Next) continue;
                int sent = 0;
                for (int i = 0; i < item.Received.Length && sent < 8; i++)
                    if (!item.Received[i]) { SendChunk(route.Key, route.Value, item, i); sent++; }
                // Everything arrived but the save has not confirmed it yet.
                if (sent == 0) SendChunk(route.Key, route.Value, item, 0);
                item.Next = now + (sent == 0 ? 300 : 120);
            }
        }

        private void SendChunk(ulong id, IPEndPoint route, Outgoing item, int index)
        {
            int start = index * DeliveryChunk, length = Math.Min(DeliveryChunk, item.Data.Length - start);
            PosePacket.WriteHeader(deliveryPacket, session, room, 65, id);
            item.Id.ToByteArray().CopyTo(deliveryPacket, 32);
            PosePacket.Write(deliveryPacket, 48, (uint)index);
            PosePacket.Write(deliveryPacket, 52, (uint)item.Data.Length);
            PosePacket.Write(deliveryPacket, 56, (uint)length);
            Array.Copy(item.Data, start, deliveryPacket, DeliveryHeader, length);
            Send(deliveryPacket, route, DeliveryHeader + length);
        }

        private void AcknowledgeDelivery(Guid id, uint index)
        {
            PosePacket.WriteHeader(deliveryAck, session, room, 66, LocalId);
            id.ToByteArray().CopyTo(deliveryAck, 32);
            PosePacket.Write(deliveryAck, 48, index);
            Send(deliveryAck, host, DeliveryAck);
        }

        private Guid IncomingId()
        {
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            return new Guid(bytes);
        }

        private bool ReceiveDelivery(IPEndPoint source, int length)
        {
            if (!CampaignEnabled || CampaignSeed.HasValue || Sandbox) return false;
            if (host == null)
            {
                if (!PosePacket.ReadHeader(incoming, length, session, room, 66, DeliveryAck, out var sender) ||
                    !routes.TryGetValue(sender, out var route) || !route.Equals(source) ||
                    !deliveries.TryGetValue(sender, out var item) || IncomingId() != item.Id) return false;
                uint index = PosePacket.Read(incoming, 48);
                if (index == DeliveryDone)
                {
                    deliveries.Remove(sender);
                    DeliveryStored?.Invoke(sender, item.Id);
                    return true;
                }
                if (index >= item.Received.Length) return false;
                item.Received[index] = true;
                return true;
            }
            if (StoreDelivery == null || HasDelivery == null || length <= DeliveryHeader ||
                !PosePacket.ReadHeader(incoming, length, session, room, 65, length, out var player) || player != LocalId) return false;
            var id = IncomingId();
            uint at = PosePacket.Read(incoming, 48), total = PosePacket.Read(incoming, 52), size = PosePacket.Read(incoming, 56);
            if (id == Guid.Empty || total == 0 || total > MaxDelivery || at * (ulong)DeliveryChunk >= total ||
                size != Math.Min(DeliveryChunk, total - at * DeliveryChunk) || length != DeliveryHeader + size) return false;
            if (HasDelivery(id)) { AcknowledgeDelivery(id, DeliveryDone); return true; }
            if (id != arrivingId || arriving.Length != total)
            {
                arrivingId = id;
                arriving = new byte[total];
                arrivedChunks = new bool[(total + DeliveryChunk - 1) / DeliveryChunk];
            }
            Array.Copy(incoming, DeliveryHeader, arriving, at * DeliveryChunk, size);
            arrivedChunks[at] = true;
            AcknowledgeDelivery(id, at);
            if (Array.TrueForAll(arrivedChunks, got => got) && StoreDelivery(id, arriving))
            {
                arrivingId = Guid.Empty;
                arriving = null;
                AcknowledgeDelivery(id, DeliveryDone);
            }
            return true;
        }
    }
}
