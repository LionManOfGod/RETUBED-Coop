using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] scanPacket = new byte[84];
        private uint scanSequence;
        private long scanUntil, scanRetry;
        internal const int OpenBox = -1; // Sent in place of a price.
        private bool opening;
        public event Action<ulong,uint,uint,int,TrackedPose> Scanned;

        private static bool InReach(PoseFrame frame,uint box,uint epoch,TrackedPose scanner)
        {
            if (box == 0 || epoch == 0 || !scanner.IsValid || ItemLease.DistanceSquared(frame.Head,scanner) > 3.24f) return false;
            // The box can stand on its shelf. Then one empty hand is enough.
            if (frame.LeftGrip.Id != box && frame.RightGrip.Id != box)
                return frame.LeftGrip.Id == 0 && ItemLease.DistanceSquared(frame.LeftHand,scanner) <= .16f ||
                    frame.RightGrip.Id == 0 && ItemLease.DistanceSquared(frame.RightHand,scanner) <= .16f;
            bool left = frame.LeftGrip.Id == box && frame.LeftGrip.Epoch == epoch;
            var other = left ? frame.RightGrip : frame.LeftGrip;
            return other.Id == 0 &&
                (left || (frame.RightGrip.Id == box && frame.RightGrip.Epoch == epoch)) &&
                ItemLease.DistanceSquared(left ? frame.RightHand : frame.LeftHand,scanner) <= .16f;
        }

        // This player is buying a box, by hand scanner or at a counter.
        internal void AskToBuy(uint box,int price,long now) =>
            Guard.Ask((ulong)(uint)StageNumber << 32 | box,price,now);

        public bool ScanOffer(uint box,uint epoch,int price,TrackedPose scanner,long now)
        {
            if (host == null || !CampaignEnabled || Sandbox || !CanInteract(LocalId) || price < 0 || now < scanUntil ||
                !CanSubmitScan(now) || !InReach(localFrame,box,epoch,scanner)) return false;
            AskToBuy(box,price,now);
            SubmitScan(box,epoch,price,scanner,now);
            return true;
        }

        // The other hand tore the strip off a box this player holds or that stands free.
        internal bool OpenSold(uint box,uint epoch,TrackedPose hand,long now)
        {
            if (host == null || !CampaignEnabled || Sandbox || !CanInteract(LocalId) || now < scanUntil ||
                !InReach(localFrame,box,epoch,hand)) return false;
            SubmitScan(box,epoch,OpenBox,hand,now);
            return true;
        }

        private void SubmitScan(uint box,uint epoch,int price,TrackedPose scanner,long now)
        {
            opening = price == OpenBox;
            PosePacket.WriteHeader(scanPacket,session,room,40,LocalId);
            PosePacket.Write(scanPacket,32,++scanSequence);
            PosePacket.Write(scanPacket,36,localFrame.TimeMilliseconds);
            PosePacket.Write(scanPacket,40,box);
            PosePacket.Write(scanPacket,44,epoch);
            PosePacket.Write(scanPacket,48,(uint)price);
            PosePacket.WritePose(scanPacket,52,scanner);
            PosePacket.Write(scanPacket, 80, LocalHealth?.Revision ?? 0);
            scanUntil = now+300;
            scanRetry = now;
            RetryScan(now);
        }

        private void RetryScan(long now)
        {
            if (now >= scanUntil) return;
            if (!CanInteract(LocalId) || !opening && !CanSubmitScan(now)) { scanUntil = 0; return; }
            if (now < scanRetry) return;
            Send(scanPacket,host,scanPacket.Length);
            scanRetry = now+90;
        }

        private bool ReceiveScan(IPEndPoint source,int length,long now)
        {
            if (host != null || !CampaignEnabled || Sandbox ||
                !PosePacket.ReadHeader(incoming,length,session,room,40,scanPacket.Length,out var sender) ||
                !routes.TryGetValue(sender,out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(sender,out var track) || now-track.ReceivedAt > 200) return false;
            uint sequence = PosePacket.Read(incoming,32);
            uint stamp = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            uint box = PosePacket.Read(incoming,40), epoch = PosePacket.Read(incoming,44);
            uint price = PosePacket.Read(incoming,48);
            var scanner = PosePacket.ReadPose(incoming,52);
            if (track.PredatesResume(stamp) || age < -100 || age > 350 ||
                price > int.MaxValue && (int)price != OpenBox ||
                (track.LastScan.HasValue && (unchecked((int)(sequence-track.LastScan.Value)) <= 0 ||
                now-track.ScanAt < 250)) || !InReach(track.Latest,box,epoch,scanner)) return false;
            track.LastScan = sequence;
            if (!track.AllowsInput(stamp, PosePacket.Read(incoming, 80)) || !CanInteract(sender) ||
                (int)price != OpenBox && !AcceptsMenuScan(now)) return false;
            track.ScanAt = now;
            Scanned?.Invoke(sender,box,epoch,(int)price,scanner);
            return true;
        }
    }
}
