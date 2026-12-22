namespace RetubedCoop
{
    public struct RangeTarget
    {
        public const uint Hidden = 136, Plate = 137, BrokenPlate = 138, Spinner = 139;
        // Optional final entry on an active practical course. Id is a grant serial,
        // never a network-selected item or a serialized inventory.
        public const uint FixedKit = 140;
        public uint Id, Kind;
        public TrackedPose Pose;
        public float X, Y, Z;
        // 0..2 standard, 3..5 course phase, 6..7 steel. Paper carries two
        // bits per scoring zone plus a miss flag. Only the two best hits count.
        internal static bool ValidKind(uint kind)
        {
            if (kind < 8 || (kind >= Hidden && kind <= FixedKit)) return true;
            uint flags = kind - 8;
            return flags < 128 && (flags & 3) + ((flags >> 2) & 3) + ((flags >> 4) & 3) <= 2;
        }
        internal bool Valid => Id != 0 && ValidKind(Kind) && Pose.IsValid &&
            (Kind != FixedKit || (X == 0 && Y == 0 && Z == 0)) &&
            (Kind < 3 || Kind > 5 || (X >= 0 && X <= 4 && X == (int)X &&
                Y >= 0 && Y <= 15 && Y == (int)Y && Z >= 0 && Z <= 1)) &&
            System.Math.Abs(X) <= 100 && System.Math.Abs(Y) <= 100 && System.Math.Abs(Z) <= 100;
    }

    public sealed partial class PoseSession
    {
        private const int TargetsPerPage = 24, TargetSize = 48, HeaderSize = 48;
        public const int TargetLimit = TargetsPerPage * 10;
        // The course header counts toward TargetLimit. Only a grant can use
        // the extra entry, sent as a one-record page on a full course.
        private const int TargetCapacity = TargetLimit + 1;
        private readonly byte[] targetPacket = new byte[HeaderSize + TargetsPerPage * TargetSize];
        public RangeTarget[] Targets { get; private set; } = new RangeTarget[TargetCapacity];
        public int TargetCount { get; private set; }
        private RangeTarget[] staging = new RangeTarget[TargetCapacity];
        private uint targetSequence;
        private int pages, expected;
        // Match the 21 bits above a shot's 11-bit gun token. The count field
        // carries the same split so all eleven pages still fit in one snapshot.
        private const int GenerationShift = 11;
        private uint stagedGeneration;
        public uint SandboxGeneration { get; private set; }

        internal void InvalidateSandboxShots()
        {
            if (!Sandbox || host != null) return;
            SandboxGeneration = SandboxGeneration == (uint.MaxValue >> GenerationShift)
                ? 1u : SandboxGeneration + 1;
        }

        private static bool ActiveCourse(uint kind) => kind == 3 || kind == 4;

        private static bool ValidEntry(RangeTarget entry, int index, int count)
        {
            if (!entry.Valid) return false;
            if (entry.Kind == RangeTarget.FixedKit) return index > 0 && index == count - 1;
            return index < TargetLimit && (index != 0 || count <= TargetLimit || ActiveCourse(entry.Kind));
        }

        private static bool ValidKitPlacement(RangeTarget[] values, int count) =>
            count == 0 || values[count-1].Kind != RangeTarget.FixedKit || ActiveCourse(values[0].Kind);

        public bool PublishTargets(RangeTarget[] values, int count)
        {
            if (!Sandbox || !Playing || host != null || values == null || count < 0 ||
                count > TargetCapacity || count > values.Length) return false;
            if (!ValidKitPlacement(values, count)) return false;
            for (int i=0; i<count; i++) if (!ValidEntry(values[i], i, count)) return false;
            var b = targetPacket;
            PosePacket.WriteHeader(b, session, room, 34, LocalId);
            if (++targetSequence == 0) targetSequence++;
            PosePacket.Write(b, 32, targetSequence);
            PosePacket.Write(b, 36, BayRevision);
            PosePacket.Write(b, 40, (uint)count | (SandboxGeneration << GenerationShift));
            int start = 0;
            do
            {
                PosePacket.Write(b, 44, (uint)start);
                int at = HeaderSize;
                int end = System.Math.Min(start + TargetsPerPage, count);
                while (start < end)
                {
                    var t = values[start++];
                    PosePacket.Write(b, at, t.Id);
                    PosePacket.Write(b, at+4, t.Kind);
                    PosePacket.WritePose(b, at+8, t.Pose);
                    PosePacket.WriteFloat(b, at+36, t.X);
                    PosePacket.WriteFloat(b, at+40, t.Y);
                    PosePacket.WriteFloat(b, at+44, t.Z);
                    at += TargetSize;
                }
                Broadcast(b, 0, at);
            } while (start < count);
            return true;
        }

        private bool ReceiveTargets(int length)
        {
            var b = incoming;
            if (!Sandbox || !Playing || host == null || length < HeaderSize ||
                !PosePacket.ReadHeader(b, length, session, room, 34, length, out var sender) ||
                sender != leader || PosePacket.Read(b, 36) != BayRevision) return false;
            uint seq = PosePacket.Read(b, 32);
            uint packed = PosePacket.Read(b, 40);
            uint generation = packed >> GenerationShift;
            int total = (int)(packed & ((1u << GenerationShift) - 1)), start = (int)PosePacket.Read(b, 44);
            if (seq == 0 || (targetSequence != 0 && unchecked((int)(seq - targetSequence)) < 0) ||
                total < 0 || total > TargetCapacity || start < 0 || start % TargetsPerPage != 0 ||
                start >= System.Math.Max(1,total)) return false;
            int n = System.Math.Min(TargetsPerPage, total-start);
            int bit = 1 << (start/TargetsPerPage);
            if (length != HeaderSize + n*TargetSize ||
                (seq == targetSequence && (expected != total || stagedGeneration != generation ||
                    (pages & bit) != 0))) return false;
            // Validate before touching another sequence's pending pages.
            for (int i=0; i<n; i++) if (!ValidEntry(ReadTarget(b, i), start+i, total)) return false;
            if (seq != targetSequence)
            {
                targetSequence = seq;
                expected = total;
                stagedGeneration = generation;
                pages = 0;
            }
            for (int i=0; i<n; i++) staging[start+i] = ReadTarget(b, i);
            pages |= bit;
            if (pages == (1 << System.Math.Max(1,(total+TargetsPerPage-1)/TargetsPerPage))-1)
            {
                if (!ValidKitPlacement(staging, total)) return false;
                var previous = Targets;
                Targets = staging;
                staging = previous;
                TargetCount = total;
                // Keep using the previous generation until the whole new
                // snapshot is visible, including any fixed-kit trailer.
                SandboxGeneration = generation;
            }
            return true;
        }

        private static RangeTarget ReadTarget(byte[] b, int i)
        {
            int at = HeaderSize + i*TargetSize;
            return new RangeTarget {
                Id = PosePacket.Read(b, at), Kind = PosePacket.Read(b, at+4),
                Pose = PosePacket.ReadPose(b, at+8), X = PosePacket.ReadFloat(b, at+36),
                Y = PosePacket.ReadFloat(b, at+40), Z = PosePacket.ReadFloat(b, at+44)
            };
        }
    }
}
