using System;

namespace RetubedCoop
{
    // A complete state at up to 20 Hz. The last muzzle pose survives a dropped firing frame.
    public sealed class EnemySnapshot
    {
        public const int Size = 236;
        public const int LinkCount = 4;
        public const int OutfitSlots = 8;
        public ulong Id;
        public uint Sequence;
        // The host's clock when this was so.
        public uint Time;
        public uint Body;
        public uint Weapon;
        // Whatever the other hand has, such as a shield.
        public uint Spare;
        public uint Shots;
        // For a bot in a raid: its number, its squad's kind, then one bit for each squad it hurt lately. The
        // weapon is a player's gun then.
        public uint Bot;
        public int BotNumber => (int)(Bot & 15);
        public int BotKind => (int)(Bot >> 4 & 15);
        // Points his laser at somebody.
        public bool Aims => (Bot >> 21 & 1) != 0;
        public bool HurtSquad(int squad) => squad >= 0 && squad <= 12 && (Bot >> (8 + squad) & 1) != 0;
        public uint Severed;
        public uint Hidden;
        public float Mustard;
        public float HeadIntegrity;
        public bool Dead;
        public readonly uint[] Outfit = new uint[OutfitSlots];
        public readonly TrackedPose[] Links = new TrackedPose[LinkCount];
        public TrackedPose WeaponPose = Identity;
        public TrackedPose SparePose = Identity;
        public TrackedPose Muzzle = Identity;
        public static readonly TrackedPose Identity = new TrackedPose(0, 0, 0, 0, 0, 0, 1);

        private bool IsValid()
        {
            if (Id == 0 || Body == 0 || Severed > 7 || Hidden > 15 || (Bot & 15) > 4 || BotKind > 4 || Bot >> 22 != 0 || Bot != 0 && (Bot & 15) == 0 ||
                !(Mustard >= 0 && Mustard <= float.MaxValue) ||
                !(HeadIntegrity >= 0 && HeadIntegrity <= float.MaxValue) ||
                !WeaponPose.IsValid || !SparePose.IsValid || !Muzzle.IsValid) return false;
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
                PosePacket.WriteWorldPose(buffer, 88 + i * PosePacket.WorldPose, Links[i]);
            PosePacket.WriteWorldPose(buffer, 152, WeaponPose);
            PosePacket.WritePose(buffer, 168, Muzzle);
            PosePacket.WriteFloat(buffer, 196, Mustard);
            PosePacket.WriteFloat(buffer, 200, HeadIntegrity);
            PosePacket.Write(buffer, 204, Dead ? 1u : 0u);
            PosePacket.Write(buffer, 208, Spare);
            PosePacket.WriteWorldPose(buffer, 212, SparePose);
            PosePacket.Write(buffer, 228, Bot);
            PosePacket.Write(buffer, 232, Time);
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
            for (int i = 0; i < Links.Length; i++) Links[i] = PosePacket.ReadWorldPose(buffer, 88 + i * PosePacket.WorldPose);
            WeaponPose = PosePacket.ReadWorldPose(buffer, 152);
            Muzzle = PosePacket.ReadPose(buffer, 168);
            Mustard = PosePacket.ReadFloat(buffer, 196);
            HeadIntegrity = PosePacket.ReadFloat(buffer, 200);
            Spare = PosePacket.Read(buffer, 208);
            SparePose = PosePacket.ReadWorldPose(buffer, 212);
            Bot = PosePacket.Read(buffer, 228);
            Time = PosePacket.Read(buffer, 232);
            uint dead = PosePacket.Read(buffer, 204);
            if (dead > 1) return false;
            Dead = dead != 0;
            return IsValid();
        }
    }

    public sealed class EnemyTrack
    {
        public EnemySnapshot Latest { get; private set; } = new EnemySnapshot();
        public long ReceivedAt { get; private set; }
        public uint InitialShots { get; private set; }

        // Links, weapon and the other hand's thing.
        internal const int Things = EnemySnapshot.LinkCount + 2;
        internal readonly Motion Motion = new Motion(Things);

        internal static void Fill(TrackedPose[] place, EnemySnapshot state)
        {
            Array.Copy(state.Links, place, EnemySnapshot.LinkCount);
            place[EnemySnapshot.LinkCount] = state.WeaponPose;
            place[EnemySnapshot.LinkCount + 1] = state.SparePose;
        }

        internal bool Accept(ref EnemySnapshot next, long now, Playback clock = null)
        {
            if (Latest.Id != 0 && (next.Body != Latest.Body ||
                unchecked((int)(next.Sequence - Latest.Sequence)) <= 0 ||
                unchecked((int)(next.Shots - Latest.Shots)) < 0)) return false;
            if (Latest.Id == 0) InitialShots = next.Shots;
            var previous = Latest;
            Latest = next;
            next = previous;
            ReceivedAt = now;
            if (clock != null && Motion.Add(clock.Observe(Latest.Time, now)) is { } place) Fill(place, Latest);
            return true;
        }
    }
}
