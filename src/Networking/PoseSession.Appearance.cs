using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] lookBuffer = new byte[Appearance.MaxSnapshot];
        private readonly byte[] tail = new byte[Appearance.Prefix + Appearance.MaxSnapshot - Appearance.MaxSize];
        private readonly Dictionary<ulong, Appearance> looks = new Dictionary<ulong, Appearance>();
        public IReadOnlyDictionary<ulong, Appearance> Looks => looks;

        private int backupLength;
        private readonly byte[] backupOutfit = new byte[Appearance.MaxSnapshot];

        // Keep the actual tracked hands for ownership checks. Only the host
        // knows the full history of transfers for a player in this level.
        internal HeldGun VisibleGun(ulong id,HeldGun gun) =>
            gun.Token != 0 && (StillLoose(id,gun.Token) || transferredWear.Contains((id,gun.Token))) ? default : gun;

        private void RelayVisiblePose(PosePacket packet,int length)
        {
            var f = packet.Frame;
            var left = VisibleGun(packet.Player,f.LeftGun);
            var right = VisibleGun(packet.Player,f.RightGun);
            if (left.Token != f.LeftGun.Token || right.Token != f.RightGun.Token)
            {
                var visible = new PoseFrame(f.Sequence,f.TimeMilliseconds,f.Head,f.LeftHand,f.RightHand,
                    left,right,f.LeftGrip,f.RightGrip,f.LeftSlot,f.RightSlot,f.Pockets,
                    f.LeftSqueeze,f.RightSqueeze,f.LeftReference,f.RightReference,
                    f.Foregrip,f.Patient,f.RescueHand,f.CapButton,f.Movement,f.Strong);
                if (!new PosePacket(packet.Player,visible).Encode(incoming,session,room)) return;
            }
            Broadcast(incoming,packet.Player,length);
        }

        public void PublishLook(Appearance look, int part, bool omitDirect = false)
        {
            if (Returning && !Resting || (CampaignSeed.HasValue && !Playing && !Resting) || !localFrame.Head.IsValid) return;
            int n = look.Encode(lookBuffer, session, room, LocalId, part, localFrame.TimeMilliseconds);
            if (part == 0 && Playing && host != null)
            {
                // Keep the original bytes before paging changes the type.
                System.Buffer.BlockCopy(lookBuffer,0,backupOutfit,0,n);
                backupLength = n;
                if (omitDirect) return;
            }
            SendLook(lookBuffer, n, 0);
        }

        internal void PublishOutfitBackup(Appearance look)
        {
            if (backupLength == 0 || host == null || !Playing || Returning ||
                PosePacket.Read(backupOutfit,32) != look.Sequence[0] ||
                PosePacket.Read(backupOutfit,36) != localFrame.TimeMilliseconds) return;
            SendLook(backupOutfit,backupLength,0);
            backupLength = 0;
        }

        private void SendLook(byte[] snapshot, int length, ulong except)
        {
            void Page(byte[] data, int size)
            {
                if (host == null) Broadcast(data, except, size);
                else Send(data, host, size);
            }
            if (length <= Appearance.MaxSize)
            {
                Page(snapshot, length);
                return;
            }
            int extra = length - Appearance.MaxSize;
            System.Buffer.BlockCopy(snapshot, 0, tail, 0, Appearance.Prefix);
            System.Buffer.BlockCopy(snapshot, Appearance.MaxSize, tail, Appearance.Prefix, extra);
            snapshot[3] = Appearance.First;
            tail[3] = Appearance.Last;
            Page(snapshot, Appearance.MaxSize);
            Page(tail, Appearance.Prefix + extra);
        }

        partial void TrialOutfitReceived(ulong id, Appearance look);

        private void AcceptHostOutfit(ulong id,RemoteTrack track,Appearance look,byte[] packet,int length)
        {
            for (int i=0; i<Appearance.PhysicalSlots; i++)
            {
                uint token = look.WearTokens[i];
                if (token != 0 && transferredWear.Contains((id,token)))
                    look.HideTransferredWearable(packet,i);
            }
            // Parked repairs must replay exactly the same filtered appearance.
            if (look.LooseCount == 0 && look.Count < Appearance.Capacity) looseApprovals.Remove(id);
            track.OutfitReceived(packet,length);
            TrialOutfitReceived(id,look);
        }

        private bool ReceiveLook(IPEndPoint source, int length, long now)
        {
            if (length < (incoming[3] == Appearance.Last ? Appearance.Prefix : Appearance.Header) || length > Appearance.MaxSize ||
                !PosePacket.ReadHeader(incoming, length, session, room, incoming[3], length, out var id) ||
                id == LocalId) return false;
            if (host != null && Playing && inactive.TryGetValue(id,out var parked))
                return RecoverOutfit(id,parked,length,now);
            if (!tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 500 ||
                (host == null && !routes[id].Equals(source))) return false;
            uint stamp = PosePacket.Read(incoming,36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            // An unseen pre-return page or hand update can carry a newer
            // sequence than the last complete outfit and clear its drop mask.
            if (age < -200 || age > 750 || track.PredatesResume(stamp)) return false;
            if (!looks.TryGetValue(id, out var look)) looks.Add(id, look = new Appearance());
            // The host has already rate-limited this guest. If forwarded
            // snapshots arrive together, retain the newest valid sequence
            // so later drop masks refer to the correct pocket layout.
            bool relayed = host != null && Playing && id != leader;
            bool page = incoming[3] == Appearance.First || incoming[3] == Appearance.Last;
            // The final pre-drop page can share the restart pose timestamp.
            // A relayed outfit must supersede the host's last removal notice.
            // Hand packets have their own independent sequence counters.
            if (relayed && (page || incoming[3] == 27) && track.LastWearNotice is uint notice &&
                unchecked((int)(PosePacket.Read(incoming,32)-notice)) <= 0) return false;
            if (page)
            {
                if (!look.ReceivePage(incoming, length, now, out int complete, relayed)) return false;
                if (host == null) track.ObserveOutfit(PosePacket.Read(incoming,32));
                if (relayed && complete != 0) track.LastWearNotice = null;
                if (host == null && complete != 0)
                {
                    AcceptHostOutfit(id,track,look,look.Pending,complete);
                    ConfirmPendingPersonal(id,look,track,now);
                    SendLook(look.Pending, complete, id);
                }
                return true;
            }
            if (!look.Accept(incoming, length, incoming[3] - 27, now, relayed)) return false;
            if (relayed && incoming[3] == 27) track.LastWearNotice = null;
            if (host == null)
            {
                if (incoming[3] == 27)
                {
                    AcceptHostOutfit(id,track,look,incoming,length);
                }
                if (look.Seen[0]) ConfirmPendingPersonal(id,look,track,now);
                Broadcast(incoming, id, length);
            }
            return true;
        }
    }
}
