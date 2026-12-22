using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int TubeSize = ExtractedItem.Header;
        private enum Step : uint { Idle, Request, Reserved, Stored, Return, Done, Rejected, Draw, DrawLeft, DrawRight, Extract, Recall, Cleared }
        private sealed class Transfer
        {
            public uint Sequence, Item, Epoch, Content;
            public Step State;
            public int SaveFailures;
            public long RetrySaveAt;
            public ExtractedItem Snapshot;
        }

        private readonly Dictionary<ulong, Transfer> transfers = new Dictionary<ulong, Transfer>();
        private readonly Dictionary<uint, (ulong Player, uint Epoch, uint Content)> privateItems =
            new Dictionary<uint, (ulong, uint, uint)>();
        internal const int PackGraceMs = EquipmentGraceMs;
        private readonly Dictionary<ulong,Queue<Transfer>> recalls = new();
        private readonly List<uint> lostItems = new();
        private long nextRecall;
        internal Action<uint,uint,uint> ClearPrivatePack;
        private readonly Transfer outgoingTransfer = new Transfer();
        private readonly byte[] tubePacket = new byte[ExtractedItem.Maximum];
        private long nextTube;
        public Func<ulong, uint, uint, uint, long, ExtractedItem> ReservePack;
        public Func<uint, uint, ExtractedItem, bool> StorePack;
        public Action<uint, bool> FinishPack;
        // False means no durable change. Never retry an already committed deposit.
        public Func<ulong, uint, Side, bool, long, bool> ReleaseItem;
        internal Action<uint> ExtractionRejected;
        public bool Transferring => outgoingTransfer.State != Step.Idle;
        internal bool AwaitingExtraction(uint id) =>
            outgoingTransfer.State == Step.Extract && outgoingTransfer.Item == id;

        public bool RequestPack(uint item, uint epoch, uint content, long now) =>
            CanInteract(LocalId) && StartTransfer(item, epoch, content, now, Step.Request);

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

        // The original stays in the host scene. Never award stash credit on timeout.
        private void ExpirePacks(long now)
        {
            if (host != null || !Playing || Sandbox || FinishPack == null) return;
            foreach (var pair in transfers)
            {
                ulong player = pair.Key;
                if (!inactive.TryGetValue(player,out var peer) || now-peer.ReceivedAt < PackGraceMs) continue;
                RecallPlayer(player);
            }
        }

        internal void RecallPlayer(ulong player)
        {
            if (host != null || !transfers.TryGetValue(player,out var pending) || FinishPack == null) return;
            if (pending.State == Step.Reserved)
            {
                Recall(player,pending.Item,pending.Epoch,pending.Content);
                pending.State = Step.Rejected;
                pending.Snapshot = null;
            }
            lostItems.Clear();
            foreach (var receipt in privateItems)
                if (receipt.Value.Player == player) lostItems.Add(receipt.Key);
            foreach (uint id in lostItems)
            {
                var receipt = privateItems[id];
                Recall(player,id,receipt.Epoch,receipt.Content);
                privateItems.Remove(id);
                if (pending.Item == id && pending.State == Step.Extract) pending.State = Step.Rejected;
            }
        }

        private void Recall(ulong player,uint item,uint epoch,uint content)
        {
            FinishPack(item,false);
            ClearPreview(player,item,epoch,content);
        }

        private void ClearPreview(ulong player,uint item,uint epoch,uint content)
        {
            if (!recalls.TryGetValue(player,out var queue)) recalls.Add(player,queue = new Queue<Transfer>());
            queue.Enqueue(new Transfer { Item=item, Epoch=epoch, Content=content, State=Step.Recall });
        }

        private bool ActiveTransfer(Step step)
        {
            foreach (var pair in transfers)
                if (pair.Value.State == step && !inactive.ContainsKey(pair.Key)) return true;
            return false;
        }

        // Native pneumatic stations send their contents on either successful
        // exit. Only a confirmed Stored receipt owns a host-side original.
        // Settle before clearing the scene. A save failure leaves the remaining
        // originals available to draw or retry on a new handle pull.
        private bool SettleExitGrids(long now)
        {
            if (host != null || Sandbox || privateItems.Count == 0) return true;
            ExpirePacks(now);
            // Manual sends already have bounded receipt retries. Never let a
            // handle pull bypass that delay or the three-attempt cutoff.
            if (ActiveTransfer(Step.Extract)) return false;
            foreach (uint id in new List<uint>(privateItems.Keys))
            {
                if (!privateItems.TryGetValue(id,out var receipt)) continue;
                ulong player = receipt.Player;
                if (inactive.ContainsKey(player)) continue;
                if (ReleaseItem == null || !ReleaseItem(player,id,Side.None,true,now)) return false;
                privateItems.Remove(id);
                ClearPreview(player,id,receipt.Epoch,receipt.Content);
            }
            return true;
        }

        private void RetryPack(long now)
        {
            if (host == null)
            {
                if (recalls.Count == 0 || now < nextRecall) return;
                foreach (var pair in recalls)
                    if (routes.TryGetValue(pair.Key,out var endpoint))
                    {
                        SendPack(endpoint,pair.Key,pair.Value.Peek());
                        nextRecall = now+150;
                    }
                return;
            }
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
            if (step == Step.Recall || step == Step.Cleared)
            {
                if (seq != 0) return false;
                if (host == null)
                {
                    if (step != Step.Cleared || !routes.TryGetValue(player,out var route) || !route.Equals(source) ||
                        !recalls.TryGetValue(player,out var queue)) return false;
                    var first = queue.Peek();
                    if (first.Item != item || first.Epoch != epoch || first.Content != content) return false;
                    queue.Dequeue();
                    if (queue.Count == 0) recalls.Remove(player);
                    nextRecall = now;
                }
                else
                {
                    if (step != Step.Recall || player != LocalId || ClearPrivatePack == null) return false;
                    ClearPrivatePack(item,epoch,content);
                    if (t.Item == item && t.Epoch == epoch && t.Content == content) t.State = Step.Idle;
                    SendPack(host,player,new Transfer {Item=item,Epoch=epoch,Content=content,State=Step.Cleared});
                }
                return true;
            }
            if (host == null)
            {
                bool leaving = step >= Step.Draw && step <= Step.Extract;
                if (!routes.TryGetValue(player, out var endpoint) || !endpoint.Equals(source) ||
                    (!leaving && step != Step.Request && step != Step.Stored && step != Step.Return)) return false;
                if (!transfers.TryGetValue(player, out t)) transfers[player] = t = new Transfer();
                if (seq != t.Sequence)
                {
                    if ((!leaving && step != Step.Request) || unchecked((int)(seq - t.Sequence)) <= 0 ||
                        t.State == Step.Reserved || t.State == Step.Extract) return false;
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
                            // The preview has already disappeared. A denied draw
                            // or send must release the original, never strand it.
                            if (!CanInteract(player))
                            {
                                if (FinishPack == null) return false;
                                FinishPack(item,false);
                                privateItems.Remove(item);
                            }
                            else if (step == Step.Extract)
                            {
                                t.State = Step.Extract;
                                t.SaveFailures = 0;
                                t.RetrySaveAt = now;
                            }
                            else if (ReleaseItem(player,item,step == Step.DrawLeft ? Side.Left :
                                step == Step.DrawRight ? Side.Right : Side.None,false,now))
                            {
                                privateItems.Remove(item);
                                t.State = Step.Done;
                            }
                        }
                    }
                    else if (pendingGridExit == null && CanInteract(player) && !privateItems.ContainsKey(item) && FinishPack != null &&
                        ReservePack?.Invoke(player, item, epoch, content, now) is ExtractedItem snapshot)
                    {
                        t.Snapshot = snapshot;
                        t.State = Step.Reserved;
                    }
                }
                if (item != t.Item || epoch != t.Epoch || content != t.Content) return false;
                if (t.State == Step.Extract)
                {
                    if (step != Step.Extract || ReleaseItem == null || FinishPack == null) return false;
                    if (now < t.RetrySaveAt) return true;
                    // A failed write made no durable change. The guest can
                    // lose interaction rights before the next attempt.
                    if (t.SaveFailures != 0 && !CanInteract(player))
                    {
                        FinishPack(item,false);
                        t.State = Step.Rejected;
                    }
                    else if (ReleaseItem(player,item,Side.None,true,now)) t.State = Step.Done;
                    else if (++t.SaveFailures < 3)
                    {
                        pendingGridExit = null;
                        t.RetrySaveAt = now+500;
                        return true;
                    }
                    else
                    {
                        FinishPack(item,false);
                        t.State = Step.Rejected;
                    }
                    privateItems.Remove(item);
                }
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
                     (step == Step.Done && t.State != Step.Request))
            {
                bool rejected = step == Step.Rejected && t.State == Step.Extract;
                t.State = Step.Idle;
                if (rejected) ExtractionRejected?.Invoke(item);
            }
            else return false;
            return true;
        }
    }
}
