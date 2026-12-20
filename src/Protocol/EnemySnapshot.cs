using System;

namespace RetubedCoop
{
    // A complete state at 20 Hz. The last muzzle pose survives a dropped firing frame.
    public sealed class EnemySnapshot
    {
        public const int Size = 256;
        public const int LinkCount = 4;
        public const int OutfitSlots = 8;
        public ulong Id;
        public uint Sequence;
        public uint Body;
        public uint Weapon;
        public uint Shots;
        public uint Severed;
        public uint Hidden;
        public readonly uint[] Outfit = new uint[OutfitSlots];
        public readonly TrackedPose[] Links = new TrackedPose[LinkCount];
        public TrackedPose WeaponPose = Identity;
        public TrackedPose Muzzle = Identity;
        public static readonly TrackedPose Identity = new TrackedPose(0, 0, 0, 0, 0, 0, 1);

        private bool IsValid()
        {
            if (Id == 0 || Body == 0 || Severed > 7 || Hidden > 15 ||
                !WeaponPose.IsValid || !Muzzle.IsValid) return false;
            foreach (var link in Links) if (!link.IsValid) return false;
            return true;
        }

        public bool Encode(byte[] buffer, byte[] session, uint room)
        {
            if (buffer == null || buffer.Length < Size || session == null ||
                session.Length != 16 || !IsValid()) return false;
            PosePacket.WriteHeader(buffer, session, room, 3, Id);
            PosePacket.Write(buffer, 32, Sequence);
            PosePacket.Write(buffer, 36, Body);
            PosePacket.Write(buffer, 40, Weapon);
            PosePacket.Write(buffer, 44, Shots);
            PosePacket.Write(buffer, 48, Severed);
            PosePacket.Write(buffer, 52, Hidden);
            for (int i = 0; i < Outfit.Length; i++)
                PosePacket.Write(buffer, 56 + i * 4, Outfit[i]);
            for (int i = 0; i < Links.Length; i++)
                PosePacket.WritePose(buffer, 88 + i * 28, Links[i]);
            PosePacket.WritePose(buffer, 200, WeaponPose);
            PosePacket.WritePose(buffer, 228, Muzzle);
            return true;
        }

        // Decode into scratch storage. Only commit to a track after validation.
        internal bool Decode(byte[] buffer, int length, byte[] session, uint room)
        {
            if (!PosePacket.ReadHeader(buffer, length, session, room, 3, Size, out Id)) return false;
            Sequence = PosePacket.Read(buffer, 32);
            Body = PosePacket.Read(buffer, 36);
            Weapon = PosePacket.Read(buffer, 40);
            Shots = PosePacket.Read(buffer, 44);
            Severed = PosePacket.Read(buffer, 48);
            Hidden = PosePacket.Read(buffer, 52);
            for (int i = 0; i < Outfit.Length; i++) Outfit[i] = PosePacket.Read(buffer, 56 + i * 4);
            for (int i = 0; i < Links.Length; i++) Links[i] = PosePacket.ReadPose(buffer, 88 + i * 28);
            WeaponPose = PosePacket.ReadPose(buffer, 200);
            Muzzle = PosePacket.ReadPose(buffer, 228);
            return IsValid();
        }
    }

    public sealed class EnemyTrack
    {
        public EnemySnapshot Latest { get; private set; } = new EnemySnapshot();
        public long ReceivedAt { get; private set; }

        internal bool Accept(ref EnemySnapshot next, long now)
        {
            if (Latest.Id != 0 && (next.Body != Latest.Body ||
                unchecked((int)(next.Sequence - Latest.Sequence)) <= 0 ||
                unchecked((int)(next.Shots - Latest.Shots)) < 0)) return false;
            var previous = Latest;
            Latest = next;
            next = previous;
            ReceivedAt = now;
            return true;
        }
    }
}
