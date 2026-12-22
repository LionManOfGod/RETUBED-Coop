using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private struct PersonalItem
        {
            internal uint Sequence, Token, Content, Stamp;
            internal long Received;
            internal ExtractedItem Snapshot;
        }

        internal Func<uint,ExtractedItem,TrackedPose,bool> SpawnPersonal;
        private readonly Dictionary<ulong,PersonalItem[]> personalGear = new();
        // UDP can deliver pocket records before either half of the outfit.
        // Keep at most one candidate per slot, separate from confirmed gear.
        private readonly Dictionary<ulong,PersonalItem[]> pendingPersonal = new();
        private readonly byte[] personalPacket = new byte[ExtractedItem.Maximum];

        internal void PublishPersonal(Appearance look,int index,uint token,uint content,ExtractedItem snapshot,bool omitDirect = false)
        {
            if (host == null || !Playing || !localFrame.Head.IsValid || snapshot == null) return;
            PosePacket.WriteHeader(personalPacket,session,room,51,LocalId);
            PosePacket.Write(personalPacket,32,look.Sequence[0]);
            PosePacket.Write(personalPacket,36,localFrame.TimeMilliseconds);
            PosePacket.Write(personalPacket,40,(uint)index);
            PosePacket.Write(personalPacket,44,token);
            PosePacket.Write(personalPacket,48,content);
            int length = snapshot.Write(personalPacket);
            RecordPersonal(look.Sequence[0],localFrame.TimeMilliseconds,index,length);
            if (!omitDirect) Send(personalPacket,host,length);
        }

        private bool ReceivePersonal(IPEndPoint source,int length,long now)
        {
            byte kind = incoming[3];
            if (host != null || !Playing || length < ExtractedItem.Header || length > ExtractedItem.Maximum ||
                !PosePacket.ReadHeader(incoming,length,session,room,kind,length,out var id) ||
                !routes.TryGetValue(id,out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(id,out var track) || now-track.ReceivedAt > 500) return false;
            int age = unchecked((int)(track.Latest.TimeMilliseconds-PosePacket.Read(incoming,36)));
            if (age < -200 || age > 750) return false;
            if (kind == 57 || kind == 58) return TrackRepair(id,track,length,now,true);
            if (!AcceptPersonal(incoming,id,track,length,now)) return false;
            TrackRepair(id,track,length,now,false);
            return true;
        }

        private bool AcceptPersonal(byte[] packet,ulong id,RemoteTrack track,int length,long now)
        {
            uint sequence = PosePacket.Read(packet,32), stamp = PosePacket.Read(packet,36);
            uint index = PosePacket.Read(packet,40), token = PosePacket.Read(packet,44), content = PosePacket.Read(packet,48);
            if (index >= Appearance.Capacity+2 || token == 0 || token > 1024 ||
                content == 0 || transferredWear.Contains((id,token))) return false;
            bool seen = looks.TryGetValue(id,out var look) && look.Seen[0];
            int delta = seen ? unchecked((int)(sequence-look.Sequence[0])) : 1;
            if (delta < 0) return false;
            bool pending = delta > 0;
            if (!pending)
            {
                if (stamp != look.EquipmentStamp || now-look.Received[0] > 500) return false;
                if (!MatchesPersonal(look,track.Latest,(int)index,content,out pending) && !pending) return false;
            }
            var table = pending ? pendingPersonal : personalGear;
            if (!table.TryGetValue(id,out var slots))
                table.Add(id,slots = new PersonalItem[Appearance.Capacity+2]);
            var prior = slots[index];
            if (prior.Snapshot != null && (!pending || now-prior.Received <= 500) &&
                unchecked((int)(sequence-prior.Sequence)) <= 0) return false;
            var snapshot = ExtractedItem.Read(packet,length);
            if (snapshot == null) return false;
            var item = new PersonalItem { Sequence=sequence, Stamp=stamp, Received=now,
                Token=token, Content=content, Snapshot=snapshot };
            if (!pending && !AcceptPlacement(id,look,(int)index,item)) return false;
            track.ObserveOutfit(sequence);
            slots[index] = item;
            if (!pending) TrimLoose(id,look,slots);
            return true;
        }

        private void ConfirmPendingPersonal(ulong id,Appearance look,RemoteTrack track,long now)
        {
            if (!pendingPersonal.TryGetValue(id,out var pending)) return;
            for (int i=0;i<pending.Length;i++)
            {
                var item = pending[i];
                if (item.Snapshot == null) continue;
                int delta = unchecked((int)(item.Sequence-look.Sequence[0]));
                if (delta > 0 && now-item.Received <= 500) continue;
                bool current = delta == 0 && now-item.Received <= 500 && now-look.Received[0] <= 500 &&
                    item.Stamp == look.EquipmentStamp && !transferredWear.Contains((id,item.Token));
                if (current && !MatchesPersonal(look,track.Latest,i,item.Content,out bool awaitingHand))
                {
                    if (awaitingHand) continue;
                    current = false;
                }
                pending[i] = default;
                if (!current) continue;
                if (!personalGear.TryGetValue(id,out var slots))
                    personalGear.Add(id,slots = new PersonalItem[Appearance.Capacity+2]);
                // Never retire a pickup for a page superseded by a direct record.
                if (slots[i].Snapshot != null && unchecked((int)(item.Sequence-slots[i].Sequence)) <= 0) continue;
                if (!AcceptPlacement(id,look,i,item)) continue;
                slots[i] = item;
                TrimLoose(id,look,slots);
            }
        }

        private static bool MatchesPersonal(Appearance look,PoseFrame frame,int index,uint content,out bool awaitingHand)
        {
            awaitingHand = false;
            bool stack = index < Appearance.Capacity;
            int side = stack ? look.StackSide(index) : index-Appearance.Capacity;
            if (stack)
            {
                if (index >= look.Count || look.Items[index] != content) return false;
                if (side < 0) return true;
            }
            else if ((side == 0 ? look.LeftStack : look.RightStack) > 0) return false;
            if ((side == 0 ? frame.LeftGrip : frame.RightGrip).Id != 0 ||
                frame.RescueHand == (side == 0 ? Side.Left : Side.Right)) return false;
            uint gun = side == 0 ? frame.LeftGun.Item : frame.RightGun.Item;
            if (stack) return gun == 0;
            if (gun != 0) return gun == content;
            // The sender publishes the outfit and private records before the
            // independently paced hand visuals. Only a free hand can wait.
            awaitingHand = look.HeldItems[side] != content;
            return !awaitingHand;
        }

        // Recheck the frozen pose for both grace expiry and rejoin. A new grip,
        // rescue or gun can supersede a personal item before the next hand visual.
        private bool ConfirmedPersonal(ulong id,Appearance look,RemoteTrack track,int index,PersonalItem item)
        {
            var frame = track.EquipmentFrame;
            if (item.Snapshot == null || item.Sequence != look.Sequence[0] || item.Stamp != look.EquipmentStamp || item.Content == 0 ||
                !MatchesPersonal(look,frame,index,item.Content,out _)) return false;
            if (index < Appearance.Capacity) return !look.Loose(index) || StillLoose(id,item.Token);
            int part = index == Appearance.Capacity ? 1 : 2;
            var held = part == 1 ? frame.LeftGun : frame.RightGun;
            bool gun = held.Item != 0;
            if (gun && held.Token != item.Token) return false;
            if (gun != (item.Snapshot.Gun != null)) return false;
            return gun || (look.Seen[part] && track.EquipmentTime-look.Received[part] <= 500);
        }

        internal bool AwaitingDraw(ShotRequest shot, RemoteTrack track)
        {
            var frame = track.Latest;
            int ahead = unchecked((int)(shot.TimeMilliseconds-frame.TimeMilliseconds));
            if (ahead < -250 || Returning || shot.Token == 0 || transferredWear.Contains((shot.Player,shot.Token)) ||
                track.PredatesResume(shot.TimeMilliseconds) || !track.AllowsInput(shot.TimeMilliseconds,shot.HealthRevision))
                return false;
            // A re-grab pose can precede the first inventory that retires a loose pickup.
            // Keep the shot queued within the existing draw window, never fire it here.
            if (StillLoose(shot.Player,shot.Token) && MatchesShotHand(shot,frame,awaitingMuzzle:false)) return true;
            if (ahead < 0) return false;
            if (frame.LeftGun.Token != shot.Token && frame.RightGun.Token != shot.Token) return true;
            // A fast swing can move the muzzle beyond the tolerance between
            // poses. Wait only for a newer sample of an otherwise matching gun.
            return ahead > 0 && MatchesShotHand(shot,frame,awaitingMuzzle:true);
        }

        internal bool OwnsShot(ShotRequest shot)
        {
            if (Returning || shot.Token == 0 || StillLoose(shot.Player,shot.Token) || transferredWear.Contains((shot.Player,shot.Token)) ||
                !tracks.TryGetValue(shot.Player,out var track) || track.PredatesResume(shot.TimeMilliseconds) ||
                !track.AllowsInput(shot.TimeMilliseconds,shot.HealthRevision)) return false;
            return MatchesShotHand(shot,track.Latest,awaitingMuzzle:false);
        }

        private bool MatchesShotHand(ShotRequest shot,PoseFrame frame,bool awaitingMuzzle)
        {
            bool Matches(HeldGun gun, Grip grip, Side side)
            {
                if (grip.Id != 0 || frame.RescueHand == side || gun.Token != shot.Token ||
                    gun.Item != shot.Weapon) return false;
                // A current private record can contradict the hand. Older records
                // may still describe a holster or the opposite hand before a draw.
                if (personalGear.TryGetValue(shot.Player,out var slots) &&
                    looks.TryGetValue(shot.Player,out var look))
                {
                    int hand = Appearance.Capacity + (side == Side.Left ? 0 : 1);
                    for (int i=0; i<slots.Length; i++)
                    {
                        var item = slots[i];
                        if (item.Snapshot == null || item.Sequence != look.Sequence[0] ||
                            unchecked((int)(item.Stamp-frame.TimeMilliseconds)) < 0) continue;
                        if (i == hand && (item.Token != shot.Token || item.Content != shot.Weapon ||
                            item.Snapshot.Gun == null)) return false;
                        if (i != hand && item.Token == shot.Token) return false;
                    }
                }
                float distanceSquared = ItemLease.DistanceSquared(gun.Muzzle,shot.Muzzle);
                return awaitingMuzzle ? distanceSquared > .25f : distanceSquared <= .25f;
            }
            return Matches(frame.LeftGun,frame.LeftGrip,Side.Left) ||
                Matches(frame.RightGun,frame.RightGrip,Side.Right);
        }

        private void DropPersonal(ulong id,RemoteTrack track,Appearance look,WearReceipt receipt)
        {
            if (SpawnPersonal == null || !personalGear.TryGetValue(id,out var slots)) return;
            for (int i=0; i<slots.Length; i++)
            {
                var item = slots[i];
                if (!ConfirmedPersonal(id,look,track,i,item) || transferredWear.Contains((id,item.Token))) continue;
                int side = i < Appearance.Capacity ? look.StackSide(i) : i-Appearance.Capacity;
                var point = side < 0 ? track.Latest.Head :
                    side == 0 ? track.Latest.LeftHand : track.Latest.RightHand;
                if (!SpawnPersonal(item.Content,item.Snapshot,point)) continue;
                transferredWear.Add((id,item.Token));
                receipt.Tokens[i+Appearance.PhysicalSlots] = item.Token;
                receipt.Mask |= 1u << (i+Appearance.PhysicalSlots);
            }
        }
    }
}
