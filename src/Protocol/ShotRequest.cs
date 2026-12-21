namespace RetubedCoop
{
    public readonly struct ShotModifiers
    {
        public const int MaxDevices = 4;
        public readonly float Roll;
        private readonly uint first, second, third, fourth;

        public ShotModifiers(float roll, uint a = 0, uint b = 0, uint c = 0, uint d = 0)
        {
            Roll = roll;
            first = a;
            second = b;
            third = c;
            fourth = d;
        }

        public uint this[int i] => i == 0 ? first : i == 1 ? second : i == 2 ? third :
            i == 3 ? fourth : throw new System.ArgumentOutOfRangeException(nameof(i));

        internal bool Valid => Roll >= 0 && Roll <= 1 && (second == 0 || first != 0) &&
            (third == 0 || second != 0) && (fourth == 0 || third != 0);
    }

    // A guest submits a muzzle pose, never a victim, damage value or velocity.
    public readonly struct ShotRequest
    {
        public const int Size = 96;
        public const int AckSize = 36;
        public readonly ulong Player;
        public readonly uint Sequence;
        public readonly uint TimeMilliseconds;
        public readonly uint Weapon;
        public readonly uint Round;
        public readonly TrackedPose Muzzle;
        public readonly ShotModifiers Modifiers;

        public ShotRequest(ulong player, uint sequence, uint time, uint weapon, uint round, TrackedPose muzzle, ShotModifiers modifiers = default)
        {
            Player = player;
            Sequence = sequence;
            TimeMilliseconds = time;
            Weapon = weapon;
            Round = round;
            Muzzle = muzzle;
            Modifiers = modifiers;
        }

        public bool Valid => Player != 0 && Weapon != 0 && Round != 0 && Muzzle.IsValid && Modifiers.Valid;

        internal void Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 4, Player);
            PosePacket.Write(buffer, 32, Sequence);
            PosePacket.Write(buffer, 36, TimeMilliseconds);
            PosePacket.Write(buffer, 40, Weapon);
            PosePacket.Write(buffer, 44, Round);
            PosePacket.WritePose(buffer, 48, Muzzle);
            PosePacket.WriteFloat(buffer, 76, Modifiers.Roll);
            for (int i = 0; i < ShotModifiers.MaxDevices; i++) PosePacket.Write(buffer, 80 + 4*i, Modifiers[i]);
        }

        internal static bool TryDecode(byte[] buffer, int length, byte[] session, uint room, out ShotRequest shot)
        {
            shot = default;
            if (!PosePacket.ReadHeader(buffer, length, session, room, 4, Size, out ulong id)) return false;
            shot = new ShotRequest(id, PosePacket.Read(buffer, 32), PosePacket.Read(buffer, 36),
                PosePacket.Read(buffer, 40), PosePacket.Read(buffer, 44), PosePacket.ReadPose(buffer, 48),
                new ShotModifiers(PosePacket.ReadFloat(buffer, 76), PosePacket.Read(buffer, 80),
                    PosePacket.Read(buffer, 84), PosePacket.Read(buffer, 88), PosePacket.Read(buffer, 92)));
            return shot.Valid;
        }
    }
}
