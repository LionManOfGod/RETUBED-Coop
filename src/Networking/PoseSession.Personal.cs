using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private struct PersonalItem
        {
            internal uint Sequence, Token, Content;
            internal ExtractedItem Snapshot;
        }

        internal Func<uint,ExtractedItem,TrackedPose,bool> SpawnPersonal;
        private readonly Dictionary<ulong,PersonalItem[]> personalGear = new();
        private readonly byte[] personalPacket = new byte[ExtractedItem.Maximum];

        internal void PublishPersonal(Appearance look,int index,uint token,uint content,ExtractedItem snapshot)
        {
            if (host == null || !Playing || !localFrame.Head.IsValid || snapshot == null) return;
            PosePacket.WriteHeader(personalPacket,session,room,51,LocalId);
            PosePacket.Write(personalPacket,32,look.Sequence[0]);
            PosePacket.Write(personalPacket,36,localFrame.TimeMilliseconds);
            PosePacket.Write(personalPacket,40,(uint)index);
            PosePacket.Write(personalPacket,44,token);
            PosePacket.Write(personalPacket,48,content);
            Send(personalPacket,host,snapshot.Write(personalPacket));
        }

        private bool ReceivePersonal(IPEndPoint source,int length,long now)
        {
            if (host != null || !Playing || length < ExtractedItem.Header ||
                !PosePacket.ReadHeader(incoming,length,session,room,51,length,out var id) ||
                !routes.TryGetValue(id,out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(id,out var track) || now-track.ReceivedAt > 500 ||
                !looks.TryGetValue(id,out var look) || !look.Seen[0] ||
                PosePacket.Read(incoming,32) != look.Sequence[0] || now-look.Received[0] > 500) return false;
            int age = unchecked((int)(track.Latest.TimeMilliseconds-PosePacket.Read(incoming,36)));
            uint index = PosePacket.Read(incoming,40), token = PosePacket.Read(incoming,44), content = PosePacket.Read(incoming,48);
            if (age < -200 || age > 750 || index >= Appearance.Capacity+2 || token == 0 || token > 1024 ||
                content == 0 || !MatchesPersonal(look,track.Latest,(int)index,content)) return false;
            if (!personalGear.TryGetValue(id,out var slots))
                personalGear.Add(id,slots = new PersonalItem[Appearance.Capacity+2]);
            if (slots[index].Snapshot != null && slots[index].Sequence == look.Sequence[0]) return false;
            var snapshot = ExtractedItem.Read(incoming,length);
            if (snapshot == null) return false;
            slots[index] = new PersonalItem { Sequence=look.Sequence[0], Token=token, Content=content, Snapshot=snapshot };
            return true;
        }

        private static bool MatchesPersonal(Appearance look,PoseFrame frame,int index,uint content)
        {
            if (index < Appearance.Capacity) return index < look.Count && look.Items[index] == content;
            int side = index-Appearance.Capacity;
            if ((side == 0 ? frame.LeftGrip : frame.RightGrip).Id != 0 ||
                frame.RescueHand == (side == 0 ? Side.Left : Side.Right)) return false;
            uint gun = side == 0 ? frame.LeftGun.Item : frame.RightGun.Item;
            return gun == content || (gun == 0 && look.HeldItems[side] == content);
        }

        // Recheck the frozen pose for both grace expiry and rejoin. A new grip,
        // rescue or gun can supersede a personal item before the next hand visual.
        private static bool ConfirmedPersonal(Appearance look,RemoteTrack track,int index,PersonalItem item)
        {
            var frame = track.Latest;
            if (item.Snapshot == null || item.Sequence != look.Sequence[0] || item.Content == 0 ||
                !MatchesPersonal(look,frame,index,item.Content)) return false;
            if (index < Appearance.Capacity) return true;
            int part = index == Appearance.Capacity ? 1 : 2;
            bool gun = (part == 1 ? frame.LeftGun : frame.RightGun).Item != 0;
            if (gun != (item.Snapshot.Gun != null)) return false;
            return gun || (look.Seen[part] && track.ReceivedAt-look.Received[part] <= 500);
        }

        private void DropPersonal(ulong id,RemoteTrack track,Appearance look,WearReceipt receipt)
        {
            if (SpawnPersonal == null || !personalGear.TryGetValue(id,out var slots)) return;
            for (int i=0; i<slots.Length; i++)
            {
                var item = slots[i];
                if (!ConfirmedPersonal(look,track,i,item) || transferredWear.Contains((id,item.Token))) continue;
                var point = i < Appearance.Capacity ? track.Latest.Head :
                    i == Appearance.Capacity ? track.Latest.LeftHand : track.Latest.RightHand;
                if (!SpawnPersonal(item.Content,item.Snapshot,point)) continue;
                transferredWear.Add((id,item.Token));
                receipt.Tokens[i+Appearance.PhysicalSlots] = item.Token;
                receipt.Mask |= 1u << (i+Appearance.PhysicalSlots);
            }
        }
    }
}
