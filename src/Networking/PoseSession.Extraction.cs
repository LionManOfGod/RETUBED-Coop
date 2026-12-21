using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int TubeSize = 60;
        private enum Step : uint { Idle, Request, Reserved, Stored, Return, Done, Rejected }
        private sealed class Transfer
        {
            public uint Sequence, Item, Epoch, Content;
            public Step State;
        }

        private readonly Dictionary<ulong, Transfer> transfers = new Dictionary<ulong, Transfer>();
        private readonly Transfer outgoingTransfer = new Transfer();
        private readonly byte[] tubePacket = new byte[TubeSize];
        private long nextTube;
        public Func<ulong, uint, uint, uint, long, bool> ReservePack;
        public Func<uint, uint, bool> StorePack;
        public Action<uint, bool> FinishPack;
        public bool Transferring => outgoingTransfer.State != Step.Idle;

        public bool RequestPack(uint item, uint epoch, uint content, long now)
        {
            if (!Playing || host == null || Transferring || item == 0 || epoch == 0 || content == 0) return false;
            var t = outgoingTransfer;
            t.Sequence++;
            t.Item = item;
            t.Epoch = epoch;
            t.Content = content;
            t.State = Step.Request;
            nextTube = now;
            RetryPack(now);
            return true;
        }

        private void RetryPack(long now)
        {
            if (!Transferring || now < nextTube) return;
            SendPack(host, LocalId, outgoingTransfer);
            nextTube = now + 150;
        }

        private void SendPack(IPEndPoint endpoint, ulong player, Transfer t)
        {
            PosePacket.WriteHeader(tubePacket, session, room, host == null ? (byte)17 : (byte)16, player);
            PosePacket.Write(tubePacket, 32, t.Sequence);
            PosePacket.Write(tubePacket, 36, t.Item);
            PosePacket.Write(tubePacket, 40, t.Epoch);
            PosePacket.Write(tubePacket, 44, t.Content);
            PosePacket.Write(tubePacket, 48, (uint)t.State);
            Send(tubePacket, endpoint, TubeSize);
        }

        private bool ReceivePack(IPEndPoint source, int length, long now)
        {
            if (!Playing || !PosePacket.ReadHeader(incoming, length, session, room,
                host == null ? (byte)16 : (byte)17, TubeSize, out ulong player)) return false;
            uint seq = PosePacket.Read(incoming, 32), item = PosePacket.Read(incoming, 36),
                epoch = PosePacket.Read(incoming, 40), content = PosePacket.Read(incoming, 44);
            var step = (Step)PosePacket.Read(incoming, 48);
            if (item == 0 || epoch == 0 || content == 0) return false;
            var t = outgoingTransfer;
            if (host == null)
            {
                if (!routes.TryGetValue(player, out var endpoint) || !endpoint.Equals(source) ||
                    (step != Step.Request && step != Step.Stored && step != Step.Return)) return false;
                if (!transfers.TryGetValue(player, out t)) transfers[player] = t = new Transfer();
                if (seq != t.Sequence)
                {
                    if (step != Step.Request || unchecked((int)(seq - t.Sequence)) <= 0 ||
                        t.State == Step.Reserved) return false;
                    t.Sequence = seq;
                    t.Item = item;
                    t.Epoch = epoch;
                    t.Content = content;
                    t.State = Step.Rejected;
                    if (FinishPack != null && ReservePack?.Invoke(player, item, epoch, content, now) == true)
                        t.State = Step.Reserved;
                }
                if (item != t.Item || epoch != t.Epoch || content != t.Content) return false;
                if (t.State == Step.Reserved && step != Step.Request)
                {
                    t.State = Step.Done;
                    FinishPack(item, step == Step.Stored);
                }
                SendPack(source, player, t);
                return true;
            }
            if (!Transferring || player != LocalId || seq != t.Sequence || item != t.Item ||
                epoch != t.Epoch || content != t.Content) return false;
            if (step == Step.Reserved && t.State == Step.Request)
            {
                t.State = Step.Return;
                if (StorePack?.Invoke(item, content) == true) t.State = Step.Stored;
                nextTube = now;
            }
            else if ((step == Step.Rejected && t.State == Step.Request) ||
                     (step == Step.Done && t.State != Step.Request)) t.State = Step.Idle;
            else return false;
            return true;
        }
    }
}
