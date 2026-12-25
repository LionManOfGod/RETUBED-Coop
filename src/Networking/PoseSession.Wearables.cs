using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    internal sealed class NativeGearPendingException : InvalidOperationException
    {
        internal NativeGearPendingException(string message) : base(message) { }
    }

    public sealed partial class PoseSession
    {
        internal Func<ulong,int,uint,int,TrackedPose,bool> DropWearable;
        internal Action<uint,uint> RemoveWearable;
        internal Func<uint,uint,bool> CanRemoveWearable;
        internal Action<string> GearBlocked;
        private uint? blockedAnchor;
        internal bool WaitingForGear => blockedAnchor.HasValue;

        // A local token records prior publication. Only the authenticated
        // offer being applied identifies the items that actually transferred.
        private WearReceipt applyingWear;
        private uint applyingToken;
        internal bool? TransferredTogether(uint token,uint sequence,uint other)
        {
            if (applyingWear == null || restoringAnchor || applyingToken != token ||
                applyingWear.Sequence != sequence || other == 0 || other > 1024 || other == token) return null;
            bool together = Array.IndexOf(applyingWear.Tokens,other) >= 0;
            if (!together && transferredWear.Contains((LocalId,other))) return null;
            return together;
        }

        private bool ApplyWearItem(WearReceipt batch,uint token,bool preflight)
        {
            if (applyingWear != null) throw new NativeGearPendingException("Nested gear receipt.");
            applyingWear = batch;
            applyingToken = token;
            try
            {
                if (preflight) return CanRemoveWearable(token,batch.Sequence);
                RemoveWearable?.Invoke(token,batch.Sequence);
                return true;
            }
            finally { applyingWear = null; applyingToken = 0; }
        }

        private bool CanClearWear(WearReceipt batch)
        {
            if (restoringAnchor || CanRemoveWearable == null) return true;
            for (int i=0; i<Appearance.DropSlots; i++)
            {
                uint token = batch.Tokens[i];
                if (token != 0 && !transferredWear.Contains((LocalId,token)) &&
                    !ApplyWearItem(batch,token,true)) return false;
            }
            return true;
        }
        private sealed class WearReceipt
        {
            internal readonly uint[] Tokens = new uint[Appearance.DropSlots];
            internal uint Sequence, Mask;
            internal long Next, NextOutfit;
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
                if (KeepsWear(id) || now-track.ReceivedAt < WearGrace(id) || !looks.TryGetValue(id,out var look) ||
                    !track.HasCurrentOutfit(look)) continue;
                if (!droppedWear.TryGetValue(id,out var receipt))
                {
                    receipt = new WearReceipt { Sequence=look.Sequence[0], NextOutfit=now+500 };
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
                // A lost final outfit can leave a different pocket order on an observer.
                // Replay the original sequence without advancing the owner's counters.
                if (now >= receipt.NextOutfit && track.OutfitLength != 0 &&
                    PosePacket.Read(track.LastOutfit,32) == receipt.Sequence)
                {
                    receipt.NextOutfit = now+5000;
                    SendLook(track.LastOutfit,track.OutfitLength,id);
                }
            }
        }

        private bool ReceiveWear(int length)
        {
            if (host == null || !Playing || !PosePacket.ReadHeader(incoming,length,session,room,50,40,out var id) ||
                !Parked(id)) return false;
            uint mask = PosePacket.Read(incoming,36);
            if (mask == 0) return false;
            uint sequence = PosePacket.Read(incoming,32);
            var parked = inactive[id];
            if (parked.LastWearNotice.HasValue && unchecked((int)(sequence-parked.LastWearNotice.Value)) < 0)
                return false;
            // The observer may have missed every outfit, including the first.
            // A host notice authorizes only this sequence, never a route renewal.
            if (!looks.TryGetValue(id,out var look)) looks.Add(id,look = new Appearance());
            if (look.Seen[0] && unchecked((int)(sequence-look.Sequence[0])) < 0) return false;
            bool current = look.Seen[0] && sequence == look.Sequence[0];
            parked.MissingMask = parked.LastWearNotice == sequence ? parked.MissingMask | mask : mask;
            parked.LastWearNotice = sequence;
            if (!current) parked.MissingOutfit = sequence;
            // The last outfit may have been lost even though the hand pose
            // arrived. Hands and worn slots keep their indexes across outfits,
            // but packed pocket and stack indexes can describe different items.
            const uint fixedSlots = ((1u << Appearance.PhysicalSlots) - 1) |
                (3u << (Appearance.PhysicalSlots + Appearance.Capacity));
            ApplyDropMask(look,current ? parked.MissingMask : parked.MissingMask & fixedSlots);
            return true;
        }

        private static void ApplyDropMask(Appearance look,uint mask)
        {
            look.RemovedGear |= mask;
            for (int i=0; i<Appearance.PhysicalSlots; i++)
                if ((mask & (1u << i)) != 0) look.Worn[i] = 0;
        }

        // Only the host's matching receipt permits a parked visual update.
        // Neither a replay nor a partial page can renew the player's route.
        private bool RecoverOutfit(ulong id,RemoteTrack parked,int length,long now)
        {
            if (parked.MissingOutfit != PosePacket.Read(incoming,32) ||
                !looks.TryGetValue(id,out var look)) return false;
            if (incoming[3] == Appearance.First || incoming[3] == Appearance.Last)
            {
                if (!look.ReceivePage(incoming,length,now,out int complete,true)) return false;
                if (complete == 0) return true;
            }
            else if (incoming[3] != 27 || !look.Accept(incoming,length,0,now,true)) return false;
            ApplyDropMask(look,parked.MissingMask);
            parked.MissingOutfit = null;
            return true;
        }

        private void WriteWear(ulong id)
        {
            droppedWear.TryGetValue(id,out var receipt);
            for (int i=0; i<Appearance.DropSlots; i++)
                PosePacket.Write(resumePacket,68+i*4,receipt?.Tokens[i] ?? 0);
            PosePacket.Write(resumePacket,68+Appearance.DropSlots*4,receipt?.Sequence ?? 0);
        }

        private uint ClearWear(WearReceipt batch)
        {
            uint mask = 0;
            // Empty the native pockets before removing their owner.
            for (int i=Appearance.DropSlots-1; i>=0; i--)
            {
                uint token = batch.Tokens[i];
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
                    ApplyWearItem(batch,token,false);
                    transferredWear.Add((LocalId,token));
                }
                mask |= 1u << i;
            }
            return mask;
        }
    }
}
