using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int TubeSize = ExtractedItem.Header;
        private enum Step : uint { Idle, Request, Reserved, Stored, Return, Done, Rejected, Draw, DrawLeft, DrawRight, Extract }
        private sealed class Transfer
        {
            public uint Sequence, Item, Epoch, Content;
            public Step State;
            public ExtractedItem Snapshot;
        }

        private readonly Dictionary<ulong, Transfer> transfers = new Dictionary<ulong, Transfer>();
        private readonly Dictionary<uint, (ulong Player, uint Epoch, uint Content)> privateItems =
            new Dictionary<uint, (ulong, uint, uint)>();
        private readonly Transfer outgoingTransfer = new Transfer();
        private readonly byte[] tubePacket = new byte[ExtractedItem.Maximum];
        private long nextTube;
        public Func<ulong, uint, uint, uint, long, ExtractedItem> ReservePack;
        public Func<uint, uint, ExtractedItem, bool> StorePack;
        public Action<uint, bool> FinishPack;
        public Action<ulong, uint, Side, bool, long> ReleaseItem;
        public bool Transferring => outgoingTransfer.State != Step.Idle;

        public bool RequestPack(uint item, uint epoch, uint content, long now) =>
            StartTransfer(item, epoch, content, now, Step.Request);

        public bool LeaveGrid(uint item, uint epoch, uint content, long now, Side hand, bool extracted) =>
            StartTransfer(item, epoch, content, now, extracted ? Step.Extract :
                hand == Side.Left ? Step.DrawLeft : hand == Side.Right ? Step.DrawRight : Step.Draw);

        private bool StartTransfer(uint item, uint epoch, uint content, long now, Step step)
        {
            if (Sandbox || !Playing || host == null || Transferring || item == 0 || epoch == 0 || content == 0) return false;
            var t = outgoingTransfer;
            t.Sequence++;
            t.Item = item;
            t.Epoch = epoch;
            t.Content = content;
            t.State = step;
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
            Array.Clear(tubePacket, 52, 8);
            Send(tubePacket, endpoint, t.State == Step.Reserved ? t.Snapshot.Write(tubePacket) : TubeSize);
        }

        private bool ReceivePack(IPEndPoint source, int length, long now)
        {
            if (Sandbox || !Playing || length > ExtractedItem.Maximum || !PosePacket.ReadHeader(incoming, length, session, room,
                host == null ? (byte)16 : (byte)17, length, out ulong player)) return false;
            uint seq = PosePacket.Read(incoming, 32), item = PosePacket.Read(incoming, 36),
                epoch = PosePacket.Read(incoming, 40), content = PosePacket.Read(incoming, 44);
            var step = (Step)PosePacket.Read(incoming, 48);
            if ((host == null || step != Step.Reserved) && length != TubeSize) return false;
            if (item == 0 || epoch == 0 || content == 0) return false;
            var t = outgoingTransfer;
            if (host == null)
            {
                bool leaving = step >= Step.Draw && step <= Step.Extract;
                if (!routes.TryGetValue(player, out var endpoint) || !endpoint.Equals(source) ||
                    (!leaving && step != Step.Request && step != Step.Stored && step != Step.Return)) return false;
                if (!transfers.TryGetValue(player, out t)) transfers[player] = t = new Transfer();
                if (seq != t.Sequence)
                {
                    if ((!leaving && step != Step.Request) || unchecked((int)(seq - t.Sequence)) <= 0 ||
                        t.State == Step.Reserved) return false;
                    t.Sequence = seq;
                    t.Item = item;
                    t.Epoch = epoch;
                    t.Content = content;
                    t.State = Step.Rejected;
                    if (leaving)
                    {
                        if (ReleaseItem != null && privateItems.TryGetValue(item, out var stored) &&
                            stored.Player == player && stored.Epoch == epoch && stored.Content == content)
                        {
                            privateItems.Remove(item);
                            t.State = Step.Done;
                            ReleaseItem(player, item, step == Step.DrawLeft ? Side.Left :
                                step == Step.DrawRight ? Side.Right : Side.None, step == Step.Extract, now);
                        }
                    }
                    else if (!privateItems.ContainsKey(item) && FinishPack != null &&
                        ReservePack?.Invoke(player, item, epoch, content, now) is ExtractedItem snapshot)
                    {
                        t.Snapshot = snapshot;
                        t.State = Step.Reserved;
                    }
                }
                if (item != t.Item || epoch != t.Epoch || content != t.Content) return false;
                if (t.State == Step.Reserved && (step == Step.Stored || step == Step.Return))
                {
                    t.State = Step.Done;
                    if (step == Step.Stored) privateItems.Add(item, (player, epoch, content));
                    FinishPack(item, step == Step.Stored);
                }
                SendPack(source, player, t);
                return true;
            }
            if (!Transferring || player != LocalId || seq != t.Sequence || item != t.Item ||
                epoch != t.Epoch || content != t.Content) return false;
            if (step == Step.Reserved && t.State == Step.Request)
            {
                var snapshot = ExtractedItem.Read(incoming, length);
                if (snapshot == null) return false;
                t.State = Step.Return;
                if (StorePack?.Invoke(item, content, snapshot) == true) t.State = Step.Stored;
                nextTube = now;
            }
            else if ((step == Step.Rejected && (t.State == Step.Request || t.State >= Step.Draw)) ||
                     (step == Step.Done && t.State != Step.Request)) t.State = Step.Idle;
            else return false;
            return true;
        }
    }
}
