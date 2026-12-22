using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int EquipmentGraceMs = 30000;
        internal bool Parked(ulong id) => Playing && inactive.ContainsKey(id);
        internal bool HoldRestartLease(ItemLease lease,long now) =>
            Playing && lease.Owner != 0 && tracks.TryGetValue(lease.Owner,out var track) &&
            (track.HoldRestartPocket(lease.Hand,now) ||
             track.HoldRestartHand(lease.Hand,lease.Id,lease.Epoch,now));

        internal bool HoldEquipment(ulong id, long now, ItemLease lease = null)
        {
            if (!Playing || !tracks.TryGetValue(id, out var track) && !inactive.TryGetValue(id, out track)) return false;
            long age = now - track.ReceivedAt;
            return age > 350 && age < EquipmentGraceMs &&
                (lease == null || !track.RejectRestartHand(lease,now));
        }

        internal Action<TrackedPose,float> RestorePosition;
        private readonly byte[] resumePacket = new byte[72+Appearance.DropSlots*4];
        private uint? restoredSequence, offeredAnchor;
        private uint offeredMask;
        private uint restoredThrough;

        // A new pose from the original party endpoint requests a return. Keep
        // the old anchor authoritative until a post-teleport sample arrives.
        private bool ResumeReady(IPEndPoint source, ulong id, RemoteTrack track, uint sequence, long now)
        {
            if (unchecked((int)(sequence - track.Latest.Sequence)) <= 0) return false;
            if (track.ResumedThrough.HasValue)
                return unchecked((int)(sequence - track.ResumedThrough.Value)) > 0;
            if (now < track.NextResume) return false;
            track.NextResume = now + 150;
            PosePacket.WriteHeader(resumePacket,session,room,46,id);
            PosePacket.Write(resumePacket,32,track.Latest.Sequence);
            PosePacket.WritePose(resumePacket,36,track.Latest.Head);
            PosePacket.WriteFloat(resumePacket,64,looks.TryGetValue(id,out var look) && look.Seen[0] ? look.Height : 1.65f);
            WriteWear(id);
            Send(resumePacket,source,resumePacket.Length);
            return false;
        }

        private bool ReceiveResume(IPEndPoint source, int length)
        {
            if (!Playing && !restoringAnchor) return false;
            if (host == null)
            {
                bool restart = incoming[3] == 55;
                if (!PosePacket.ReadHeader(incoming,length,session,room,restart ? (byte)55 : (byte)47,
                    restart ? 96 : 44,out var id) ||
                    !party.TryGetValue(id,out var peer) || !peer.Equals(source) ||
                    !inactive.TryGetValue(id,out var track) || track.NextResume == 0 ||
                    PosePacket.Read(incoming,32) != track.Latest.Sequence) return false;
                droppedWear.TryGetValue(id,out var receipt);
                if (PosePacket.Read(incoming,40) != (receipt?.Mask ?? 0)) return false;
                uint through = PosePacket.Read(incoming,36);
                if (unchecked((int)(through - track.Latest.Sequence)) <= 0) return false;
                if (restart)
                {
                    if (!routeKeys.TryGetValue(id,out var key)) return false;
                    using var mac = new System.Security.Cryptography.HMACSHA256(key);
                    var proof = mac.ComputeHash(incoming,0,64);
                    int diff = 0;
                    for (int i=0;i<proof.Length;i++) diff |= proof[i] ^ incoming[64+i];
                    if (diff != 0) return false;
                    bool hasTransfer = transfers.TryGetValue(id,out var operation);
                    if ((hasTransfer && FinishPack == null) ||
                        PosePacket.Read(incoming,44) != (operation?.Sequence ?? 0)) return false;
                    track.RestartReceipt = proof;
                    track.RestartingGuest = true;
                }
                else if (track.RestartingGuest) return false;
                track.ResumedThrough = through;
                return true;
            }
            if (!PosePacket.ReadHeader(incoming,length,session,room,46,resumePacket.Length,out var owner) ||
                owner != LocalId || !localFrame.Head.IsValid) return false;
            uint anchor = PosePacket.Read(incoming,32);
            if (unchecked((int)(localFrame.Sequence-anchor)) <= 0) return false;
            if (offeredAnchor.HasValue && unchecked((int)(anchor-offeredAnchor.Value)) < 0) return false;
            var head = PosePacket.ReadPose(incoming,36);
            float height = PosePacket.ReadFloat(incoming,64);
            if (!head.IsValid || !(height >= .3f && height <= 3f)) return false;
            // An anchor can gain transfers at grace expiry. A delayed copy
            // from before that point must never bypass a blocked removal.
            var batch = new WearReceipt { Sequence=PosePacket.Read(incoming,68+Appearance.DropSlots*4) };
            uint offered = 0;
            for (int i=0; i<Appearance.DropSlots; i++)
            {
                uint token = PosePacket.Read(incoming,68+i*4);
                if (token > 1024) return false;
                batch.Tokens[i] = token;
                if (token != 0) offered |= 1u << i;
            }
            if (offeredAnchor == anchor && (offered & offeredMask) != offeredMask) return false;
            bool expanded = offeredAnchor == anchor && offered != offeredMask;
            offeredAnchor = anchor;
            offeredMask = offered;
            bool Block(string reason)
            {
                if (blockedAnchor != anchor) GearBlocked?.Invoke(reason);
                blockedAnchor = anchor;
                return false;
            }
            if (!CanClearWear(batch)) return Block("Restore the original weapon assembly to reconnect.");
            if (restoredSequence != anchor)
            {
                ClearConversation();
                RestorePosition?.Invoke(head,height);
                restoredThrough = localFrame.Sequence;
                restoredSequence = anchor;
            }
            uint mask;
            try { mask = ClearWear(batch); }
            catch (NativeGearPendingException error) { return Block(error.Message); }
            // A native detach can fail after teleport. Ignore all poses from
            // the unresolved interval and acknowledge only a complete batch.
            if (expanded || blockedAnchor == anchor) restoredThrough = localFrame.Sequence;
            blockedAnchor = null;
            PosePacket.WriteHeader(resumePacket,session,room,restoringAnchor ? (byte)55 : (byte)47,LocalId);
            PosePacket.Write(resumePacket,32,anchor);
            PosePacket.Write(resumePacket,36,restoredThrough);
            PosePacket.Write(resumePacket,40,mask);
            if (restoringAnchor)
            {
                PosePacket.Write(resumePacket,44,outgoingTransfer.Sequence);
                Buffer.BlockCopy(probe,32,resumePacket,48,16);
                using var mac = new System.Security.Cryptography.HMACSHA256(routeKeys[LocalId]);
                restartReceipt = mac.ComputeHash(resumePacket,0,64);
                restartReceipt.CopyTo(resumePacket,64);
            }
            Send(resumePacket,host,restoringAnchor ? 96 : 44);
            return true;
        }
    }
}
