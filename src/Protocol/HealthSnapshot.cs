namespace RetubedCoop
{
    // An absolute host value can be resent without applying a hit twice.
    public readonly struct HealthSnapshot
    {
        public const int Size = 52;
        public readonly uint Revision;
        public readonly float Health;

        public readonly Life Phase;
        public readonly uint Remaining, Progress;

        public HealthSnapshot(uint revision, float health, Life phase = Life.Standing,
            uint remaining = 0, uint progress = 0)
        {
            Revision = revision;
            Health = health;
            Phase = phase;
            Remaining = remaining;
            Progress = progress;
        }

        public bool IsValid => Phase <= Life.Wiped &&
            (Phase == Life.Standing ? Health > 0 && Health <= 100000 : Health == 0) &&
            (Phase == Life.Down ? Remaining > 0 && Remaining <= Squad.DownMarker && Progress < Squad.WakeFull
                                : Remaining == 0 && Progress == 0);

        public bool Encode(byte[] buffer, byte[] session, uint room, ulong recipient)
        {
            if (!IsValid || recipient == 0 || buffer == null || buffer.Length < Size ||
                session == null || session.Length != 16) return false;
            PosePacket.WriteHeader(buffer, session, room, 2, recipient);
            PosePacket.Write(buffer, 32, Revision);
            PosePacket.WriteFloat(buffer, 36, Health);
            PosePacket.Write(buffer, 40, (uint)Phase);
            PosePacket.Write(buffer, 44, Remaining);
            PosePacket.Write(buffer, 48, Progress);
            return true;
        }

        public static bool TryDecode(byte[] buffer, int length, byte[] session, uint room,
                                     out ulong id, out HealthSnapshot state)
        {
            state = default;
            if (!PosePacket.ReadHeader(buffer, length, session, room, 2, Size, out id)) return false;
            state = new HealthSnapshot(PosePacket.Read(buffer, 32), PosePacket.ReadFloat(buffer, 36),
                (Life)PosePacket.Read(buffer, 40), PosePacket.Read(buffer, 44), PosePacket.Read(buffer, 48));
            return state.IsValid;
        }
    }
}
