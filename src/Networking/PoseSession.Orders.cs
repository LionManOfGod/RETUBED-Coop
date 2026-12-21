using System;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int OrderHeader = 44, OrderPage = 1156;
        internal const int MaxOrderBytes = OrderPage * 64;
        private readonly byte[] orderPacket = new byte[OrderHeader + OrderPage];
        private uint orderRevision;
        private byte[] orderPending;
        private ulong orderPages;
        internal byte[] OrderBoard { get; private set; }

        internal void PublishOrders(byte[] board)
        {
            if (host != null || !CampaignEnabled || Sandbox || Returning || board == null ||
                board.Length == 0 || board.Length > MaxOrderBytes) return;
            if (OrderBoard == null || !board.SequenceEqual(OrderBoard))
            {
                OrderBoard = board;
                orderRevision++;
            }
            PosePacket.WriteHeader(orderPacket, session, room, 42, LocalId);
            PosePacket.Write(orderPacket, 32, orderRevision);
            PosePacket.Write(orderPacket, 36, (uint)board.Length);
            for (int offset = 0; offset < board.Length; offset += OrderPage)
            {
                int size = Math.Min(OrderPage, board.Length - offset);
                PosePacket.Write(orderPacket, 40, (uint)offset);
                Buffer.BlockCopy(board, offset, orderPacket, OrderHeader, size);
                Broadcast(orderPacket, LocalId, OrderHeader + size);
            }
        }

        private bool ReceiveOrders(int length)
        {
            if (host == null || !CampaignEnabled || Sandbox || length <= OrderHeader ||
                !PosePacket.ReadHeader(incoming, length, session, room, 42, length, out var owner) ||
                (Playing && owner != leader)) return false;
            uint revision = PosePacket.Read(incoming, 32);
            int size = (int)PosePacket.Read(incoming, 36), offset = (int)PosePacket.Read(incoming, 40);
            if (size < 1 || size > MaxOrderBytes || offset < 0 || offset >= size || offset % OrderPage != 0 ||
                length != OrderHeader + Math.Min(OrderPage, size - offset)) return false;
            if (orderPending == null || unchecked((int)(revision - orderRevision)) > 0)
            {
                orderPending = new byte[size];
                orderRevision = revision;
                orderPages = 0;
            }
            if (revision != orderRevision || size != orderPending.Length) return false;
            ulong bit = 1UL << (offset / OrderPage);
            if ((orderPages & bit) != 0) return true;
            Buffer.BlockCopy(incoming, OrderHeader, orderPending, offset, length - OrderHeader);
            orderPages |= bit;
            if (orderPages == (ulong.MaxValue >> (63 - (size - 1) / OrderPage))) OrderBoard = orderPending;
            return true;
        }
    }
}
