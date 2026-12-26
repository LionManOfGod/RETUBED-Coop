using System;

namespace RetubedCoop
{
    // Full visual snapshots. Storage authority and item leases are separate.
    public sealed class Appearance
    {
        public const int Slots = 9, Capacity = 24, Fingers = 26;
        internal const int PhysicalSlots = 6;
        internal const int DropSlots = PhysicalSlots + Capacity + 2;
        internal uint RemovedGear, EquipmentStamp;
        internal readonly uint[] WearTokens = new uint[PhysicalSlots];
        internal readonly int[] WearSeeds = new int[PhysicalSlots];
        internal readonly uint[] PocketMasks = new uint[PhysicalSlots];
        private const int MaskOffset = 168 + PhysicalSlots*8;
        public const int Header = MaskOffset + PhysicalSlots*4, MaxSize = 1200, FittingSize = 40, MaxFittings = 24;
        internal const int MaxSnapshot = Header + Capacity * 36 + MaxFittings * FittingSize;
        internal const byte First = 35, Last = 36;
        internal const int Prefix = 40;
        internal readonly byte[] Pending = new byte[MaxSnapshot];
        private int pendingParts, pendingLength;
        private uint pendingSequence, pendingStamp;

        public struct Fitting
        {
            // Pocket index, or Capacity + hand index. ParentId guards against a newer hand pose.
            public uint Parent, ParentId, Item;
            public TrackedPose Pose;
        }
        public readonly Fitting[] Fittings = new Fitting[MaxFittings];
        public int FittingCount;
        public const int HandSize = 40 + PosePacket.SmallPose * (Fingers + 1);
        public readonly uint[] HeldItems = new uint[2];
        public readonly TrackedPose[] HeldOffsets = new TrackedPose[2];
        public readonly uint[] Worn = new uint[Slots];
        public readonly TrackedPose[] Gear = new TrackedPose[3];
        public readonly uint[] Items = new uint[Capacity];
        public readonly TrackedPose[] Mounts = new TrackedPose[Capacity];
        public readonly float[] Scale = new float[Capacity];
        public int Count;
        internal int GridCount, LooseCount, LeftStack, RightStack;
        internal int StackSide(int index)
        {
            int fromEnd = VisibleCount-index;
            return fromEnd <= 0 || fromEnd > LeftStack+RightStack ? -1 : fromEnd <= RightStack ? 1 : 0;
        }
        internal int VisibleCount => Count - GridCount - LooseCount;
        internal bool Loose(int index) => index >= Count-LooseCount && index < Count;
        public float Height;
        // A headset on the floor.
        internal const float Lowest = .05f;
        public readonly TrackedPose[][] Hands = { new TrackedPose[Fingers+1], new TrackedPose[Fingers+1] };
        public readonly uint[] Sequence = new uint[3];
        public readonly bool[] Seen = new bool[3];
        internal readonly long[] Received = new long[3];
        // One every 20 ms on average. What the way here held up arrives together, and the newest one matters most.
        private const int Spacing = 20, Bunch = 8;
        private readonly long[] paid = { long.MinValue/2, long.MinValue/2, long.MinValue/2 };
        private bool TooMany(int part, long now) => paid[part] > now;
        private void Pay(int part, long now) => paid[part] = Math.Max(paid[part], now - Spacing*Bunch) + Spacing;

        internal int Encode(byte[] b, byte[] key, uint room, ulong id, int part, uint stamp)
        {
            PosePacket.WriteHeader(b, key, room, (byte)(27 + part), id);
            PosePacket.Write(b, 32, ++Sequence[part]);
            PosePacket.Write(b, 36, stamp);
            if (part != 0)
            {
                for (int i = 0; i <= Fingers; i++) PosePacket.WriteSmallPose(b, 40 + PosePacket.SmallPose*i, Hands[part-1][i]);
                if (HeldItems[part-1] == 0) return HandSize;
                PosePacket.Write(b, HandSize, HeldItems[part-1]);
                PosePacket.WritePose(b, HandSize+4, HeldOffsets[part-1]);
                return HandSize + 32;
            }
            PosePacket.WriteFloat(b, 40, Height);
            int end = Header + Count * 36;
            int fitted = FittingCount;
            PosePacket.Write(b, 44, (uint)(Count | ((LooseCount & 7) << 5) | (fitted << 8) | ((LooseCount >> 3) << 13) | (GridCount << 16) | (LeftStack << 21) | (RightStack << 26)));
            for (int i = 0; i < Slots; i++) PosePacket.Write(b, 48 + 4*i, Worn[i]);
            for (int i=0; i<3; i++) PosePacket.WritePose(b,84+i*28,Gear[i]);
            for (int i=0; i<PhysicalSlots; i++)
            {
                PosePacket.Write(b,MaskOffset+i*4,PocketMasks[i]);
                PosePacket.Write(b,168+i*8,WearTokens[i]);
                PosePacket.Write(b,172+i*8,unchecked((uint)WearSeeds[i]));
            }
            for (int i = 0; i < Count; i++)
            {
                int at = Header + i*36;
                PosePacket.Write(b, at, Items[i]);
                PosePacket.WritePose(b, at+4, Mounts[i]);
                PosePacket.WriteFloat(b, at+32, Scale[i]);
            }
            for (int i = 0; i < fitted; i++)
            {
                var f = Fittings[i];
                PosePacket.Write(b, end, f.Parent);
                PosePacket.Write(b, end+4, f.ParentId);
                PosePacket.Write(b, end+8, f.Item);
                PosePacket.WritePose(b, end+12, f.Pose);
                end += FittingSize;
            }
            return end;
        }

        private static bool Local(TrackedPose p, float limit) =>
            p.IsValid && p.X*p.X + p.Y*p.Y + p.Z*p.Z <= limit*limit;

        // Called on an already validated guest outfit before caching and
        // forwarding it. Preserve the indices of independent pocket records.
        internal void HideTransferredWearable(byte[] snapshot,int slot)
        {
            Worn[slot] = 0;
            PosePacket.Write(snapshot,48+4*slot,0);
            if (PocketMasks[slot] != 0) return;
            WearTokens[slot] = 0;
            WearSeeds[slot] = 0;
            PosePacket.Write(snapshot,168+8*slot,0);
            PosePacket.Write(snapshot,172+8*slot,0);
        }

        // Keep the last complete outfit on screen until both pages pass validation.
        // A new sequence replaces an incomplete one without mixing pocket indexes.
        internal bool ReceivePage(byte[] b, int length, long now, out int complete, bool relayed = false)
        {
            complete = 0;
            bool first = b[3] == First;
            if (first ? length != MaxSize : b[3] != Last || length <= Prefix ||
                length > Prefix + MaxSnapshot - MaxSize) return false;
            uint seq = PosePacket.Read(b, 32), stamp = PosePacket.Read(b, 36);
            if (Seen[0] && (unchecked((int)(seq - Sequence[0])) <= 0 || (!relayed && TooMany(0, now)))) return false;
            if (pendingParts == 0 || unchecked((int)(seq - pendingSequence)) > 0)
            {
                pendingParts = 0;
                pendingSequence = seq;
                pendingStamp = stamp;
            }
            int bit = first ? 1 : 2;
            if (pendingSequence != seq || pendingStamp != stamp || (pendingParts & bit) != 0) return false;
            if (first)
            {
                Buffer.BlockCopy(b, 0, Pending, 0, length);
                Pending[3] = 27;
            }
            else
            {
                pendingLength = MaxSize + length - Prefix;
                Buffer.BlockCopy(b, Prefix, Pending, MaxSize, length - Prefix);
            }
            pendingParts |= bit;
            if (pendingParts != 3) return true;
            pendingParts = 0;
            if (!Accept(Pending, pendingLength, 0, now, relayed)) return false;
            complete = pendingLength;
            return true;
        }

        internal bool Accept(byte[] b, int length, int part, long now, bool relayed = false)
        {
            uint seq = PosePacket.Read(b, 32);
            if (Seen[part] && (unchecked((int)(seq - Sequence[part])) <= 0 || (!relayed && TooMany(part, now)))) return false;
            if (part != 0)
            {
                if (length != HandSize && length != HandSize + 32) return false;
                uint held = length == HandSize ? 0 : PosePacket.Read(b, HandSize);
                var offset = length == HandSize ? default : PosePacket.ReadPose(b, HandSize+4);
                if (length != HandSize && (held == 0 || !Local(offset, 2f))) return false;
                for (int i = 0; i <= Fingers; i++)
                    if (!Local(PosePacket.ReadSmallPose(b, 40 + PosePacket.SmallPose*i), i == 0 ? 1f : .6f)) return false;
                HeldItems[part-1] = held;
                HeldOffsets[part-1] = offset;
                for (int i = 0; i <= Fingers; i++) Hands[part-1][i] = PosePacket.ReadSmallPose(b, 40 + PosePacket.SmallPose*i);
            }
            else
            {
                float height = PosePacket.ReadFloat(b, 40);
                uint counts = PosePacket.Read(b, 44);
                if ((counts & 0x8000) != 0) return false;
                int n = (int)(counts & 31), fitted = (int)((counts >> 8) & 31);
                int loose = (int)(((counts >> 5) & 7) | ((counts >> 10) & 24));
                int hidden = (int)((counts >> 16) & 31);
                int left = (int)((counts >> 21) & 31), right = (int)(counts >> 26);
                if (left == 1 || right == 1 || hidden+loose+left+right > n) return false;
                int end = Header + n * 36;
                if (!(height >= Lowest && height <= 3f) || n > Capacity || fitted > MaxFittings ||
                    length != end + fitted * FittingSize) return false;
                // Two fixed bits above the pocket range refer to a drawn tether
                // in the left or right hand. Unused pocket indices remain invalid.
                uint allowed = ((1u << (n-loose)) - 1) | (3u << Capacity);
                uint assigned = 0;
                for (int i=0; i<PhysicalSlots; i++)
                {
                    uint mask = PosePacket.Read(b,MaskOffset+i*4);
                    uint token = PosePacket.Read(b,168+i*8);
                    bool worn = PosePacket.Read(b,48+i*4) != 0;
                    // Unsupported wearables can be visual-only. Only a host
                    // relay can hide a retired carrier while preserving its
                    // nonempty mask and the original, bounded carrier token.
                    if (token > 1024 || (token != 0 && !worn && (!relayed || mask == 0))) return false;
                    if (mask == 0) continue;
                    if (i < 2 || i > 4 || (mask & ~allowed) != 0 || (assigned & mask) != 0 ||
                        token == 0) return false;
                    assigned |= mask;
                }
                uint stacks = ((1u << (left+right))-1) << (n-hidden-loose-left-right);
                if ((assigned & stacks) != 0 || (left > 0 && (assigned & (1u << Capacity)) != 0) ||
                    (right > 0 && (assigned & (2u << Capacity)) != 0)) return false;
                uint grid = ((1u << hidden) - 1) << (n-hidden-loose);
                if ((PosePacket.Read(b,MaskOffset+4*4) & grid) != grid) return false;
                for (int i=0; i<fitted; i++)
                {
                    int at = end + i*FittingSize;
                    uint parent = PosePacket.Read(b, at);
                    uint baseId = PosePacket.Read(b, at+4);
                    if (parent > Capacity+1 || baseId == 0 || PosePacket.Read(b, at+8) == 0 ||
                        (parent < Capacity && (parent >= n-hidden-loose-left-right || baseId != PosePacket.Read(b, Header+(int)parent*36))) ||
                        !Local(PosePacket.ReadPose(b, at+12), 2f)) return false;
                }
                for (int i = 0; i < n; i++)
                {
                    int at = Header + i*36;
                    float scale = PosePacket.ReadFloat(b, at+32);
                    if (PosePacket.Read(b, at) == 0 || !Local(PosePacket.ReadPose(b, at+4), 3f) ||
                        !(scale > 0 && scale <= 3f)) return false;
                }
                for (int i=0; i<3; i++)
                {
                    var mount = PosePacket.ReadPose(b,84+i*28);
                    if (!mount.Empty && !Local(mount,3f)) return false;
                }
                for (int i=0; i<3; i++) Gear[i] = PosePacket.ReadPose(b,84+i*28);
                for (int i=0; i<PhysicalSlots; i++)
                {
                    PocketMasks[i] = PosePacket.Read(b,MaskOffset+i*4);
                    WearTokens[i] = PosePacket.Read(b,168+i*8);
                    WearSeeds[i] = unchecked((int)PosePacket.Read(b,172+i*8));
                }
                EquipmentStamp = PosePacket.Read(b,36);
                RemovedGear = 0;
                Height = height;
                Count = (int)n;
                GridCount = hidden;
                LooseCount = loose;
                LeftStack = left;
                RightStack = right;
                for (int i = 0; i < Slots; i++) Worn[i] = PosePacket.Read(b, 48 + 4*i);
                FittingCount = fitted;
                for (int i=0; i<fitted; i++)
                {
                    int at = end + i*FittingSize;
                    Fittings[i] = new Fitting { Parent = PosePacket.Read(b,at), ParentId = PosePacket.Read(b,at+4),
                        Item = PosePacket.Read(b,at+8), Pose = PosePacket.ReadPose(b,at+12) };
                }
                for (int i = 0; i < Count; i++)
                {
                    int at = Header + i*36;
                    Items[i] = PosePacket.Read(b, at);
                    Mounts[i] = PosePacket.ReadPose(b, at+4);
                    Scale[i] = PosePacket.ReadFloat(b, at+32);
                }
            }
            Sequence[part] = seq;
            Seen[part] = true;
            Received[part] = now;
            Pay(part, now);
            return true;
        }
    }
}
