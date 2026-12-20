namespace RetubedCoop
{
    // An absolute host value can be resent without applying a hit twice.
    public readonly struct HealthSnapshot
    {
        public const int Size = 40;
        public readonly uint Revision;
        public readonly float Health;

        public HealthSnapshot(uint revision, float health)
        {
            Revision = revision;
            Health = health;
        }

        public bool IsValid => Health >= 0 && Health <= 100000;

        public bool Encode(byte[] buffer, byte[] session, uint room, ulong recipient)
        {
            if (!IsValid || recipient == 0 || buffer == null || buffer.Length < Size ||
                session == null || session.Length != 16) return false;
            PosePacket.WriteHeader(buffer, session, room, 2, recipient);
            PosePacket.Write(buffer, 32, Revision);
            PosePacket.WriteFloat(buffer, 36, Health);
            return true;
        }

        public static bool TryDecode(byte[] buffer, int length, byte[] session, uint room,
                                     ulong recipient, out HealthSnapshot state)
        {
            state = default;
            if (!PosePacket.ReadHeader(buffer, length, session, room, 2, Size, out var id) ||
                id != recipient) return false;
            state = new HealthSnapshot(PosePacket.Read(buffer, 32), PosePacket.ReadFloat(buffer, 36));
            return state.IsValid;
        }
    }
}
