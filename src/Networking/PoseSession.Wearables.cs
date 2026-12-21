using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal Func<ulong,int,uint,int,TrackedPose,bool> DropWearable;
        internal Action<uint> RemoveWearable;
        private sealed class WearReceipt
        {
            internal readonly uint[] Tokens = new uint[Appearance.DropSlots];
            internal uint Sequence, Mask;
            internal long Next;
        }
        private readonly Dictionary<ulong,WearReceipt> droppedWear = new();
        private readonly HashSet<(ulong,uint)> transferredWear = new();
        private readonly byte[] wearPacket = new byte[40];

        private void ExpireWear(long now)
        {
            if (host != null || !Playing || DropWearable == null) return;
            foreach (var pair in inactive)
            {
                ulong id = pair.Key;
                var track = pair.Value;
                if (now-track.ReceivedAt < EquipmentGraceMs || !looks.TryGetValue(id,out var look) ||
                    !look.Seen[0] || track.EquipmentTime-look.Received[0] > 1000) continue;
                if (!droppedWear.TryGetValue(id,out var receipt))
                {
                    receipt = new WearReceipt { Sequence=look.Sequence[0] };
                    droppedWear.Add(id,receipt);
                    DropPersonal(id,track,look,receipt);
                    for (int i=0; i<Appearance.PhysicalSlots; i++)
                    {
                        // Do not remove a carrier while any of its contents remain private.
                        uint required = look.PocketMasks[i] << Appearance.PhysicalSlots;
                        if (((receipt.Mask | look.RemovedGear) & required) != required) continue;
                        uint token = look.WearTokens[i];
                        if (token == 0 || token > 1024 || transferredWear.Contains((id,token)) ||
                            !DropWearable(id,i,look.Worn[i],look.WearSeeds[i],track.Latest.Head)) continue;
                        transferredWear.Add((id,token));
                        receipt.Tokens[i] = token;
                        receipt.Mask |= 1u << i;
                        look.Worn[i] = 0;
                    }
                    // A repeated restart may still be using the same outfit.
                    // Keep previous removals visible without asking the owner
                    // to acknowledge a second transfer of those tokens.
                    look.RemovedGear |= receipt.Mask;
                    // A handshake crossing the deadline needs the new receipts.
                    if (receipt.Mask != 0) { track.ResumedThrough = null; track.NextResume = 0; }
                }
                if (look.RemovedGear == 0 || now < receipt.Next) continue;
                receipt.Next = now+500;
                PosePacket.WriteHeader(wearPacket,session,room,50,id);
                PosePacket.Write(wearPacket,32,receipt.Sequence);
                PosePacket.Write(wearPacket,36,look.RemovedGear);
                Broadcast(wearPacket,id,40);
            }
        }

        private bool ReceiveWear(int length)
        {
            if (host == null || !Playing || !PosePacket.ReadHeader(incoming,length,session,room,50,40,out var id) ||
                !Parked(id) || !looks.TryGetValue(id,out var look) || !look.Seen[0] ||
                unchecked((int)(PosePacket.Read(incoming,32)-look.Sequence[0])) < 0) return false;
            uint mask = PosePacket.Read(incoming,36);
            if (mask == 0) return false;
            // The last outfit may have been lost even though the hand pose
            // arrived. Hands and worn slots keep their indexes across outfits,
            // but packed pocket and stack indexes can describe different items.
            const uint fixedSlots = ((1u << Appearance.PhysicalSlots) - 1) |
                (3u << (Appearance.PhysicalSlots + Appearance.Capacity));
            look.RemovedGear |= PosePacket.Read(incoming,32) == look.Sequence[0] ? mask : mask & fixedSlots;
            for (int i=0; i<Appearance.PhysicalSlots; i++)
                if ((mask & (1u << i)) != 0) look.Worn[i] = 0;
            return true;
        }

        private void WriteWear(ulong id)
        {
            droppedWear.TryGetValue(id,out var receipt);
            for (int i=0; i<Appearance.DropSlots; i++)
                PosePacket.Write(resumePacket,68+i*4,receipt?.Tokens[i] ?? 0);
        }

        private uint ClearWear()
        {
            uint mask = 0;
            // Empty the native pockets before removing their owner.
            for (int i=Appearance.DropSlots-1; i>=0; i--)
            {
                uint token = PosePacket.Read(incoming,68+i*4);
                if (token == 0 || token > 1024) continue;
                // A restarted process begins with no previous physical items.
                // Remove confirmed drops from the pending loadout instead.
                if (!restoringAnchor && RemoveWearable == null) continue;
                ExcludeTransferred(token);
                // The host may resend the same anchor or add transfers when
                // the grace period expires. Re-acknowledge every received slot
                // but retire each unique local object once per level.
                if (!transferredWear.Contains((LocalId,token)))
                {
                    RemoveWearable?.Invoke(token);
                    transferredWear.Add((LocalId,token));
                }
                mask |= 1u << i;
            }
            return mask;
        }
    }
}
