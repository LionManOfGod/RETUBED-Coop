namespace RetubedCoop
{
    // A guest submits a muzzle pose, never a victim, damage value or velocity.
    public readonly struct ShotRequest
    {
        public const int Size = 76;
        public const int AckSize = 36;
        public readonly ulong Player;
        public readonly uint Sequence;
        public readonly uint TimeMilliseconds;
        public readonly uint Weapon;
        public readonly uint Round;
        public readonly TrackedPose Muzzle;

        public ShotRequest(ulong player, uint sequence, uint time, uint weapon, uint round, TrackedPose muzzle)
        {
            Player = player;
            Sequence = sequence;
            TimeMilliseconds = time;
            Weapon = weapon;
            Round = round;
            Muzzle = muzzle;
        }

        public bool Valid => Player != 0 && Weapon != 0 && Round != 0 && Muzzle.IsValid;

        internal void Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 4, Player);
            PosePacket.Write(buffer, 32, Sequence);
            PosePacket.Write(buffer, 36, TimeMilliseconds);
            PosePacket.Write(buffer, 40, Weapon);
            PosePacket.Write(buffer, 44, Round);
            PosePacket.WritePose(buffer, 48, Muzzle);
        }

        internal static bool TryDecode(byte[] buffer, int length, byte[] session, uint room, out ShotRequest shot)
        {
            shot = default;
            if (!PosePacket.ReadHeader(buffer, length, session, room, 4, Size, out ulong id)) return false;
            shot = new ShotRequest(id, PosePacket.Read(buffer, 32), PosePacket.Read(buffer, 36),
                PosePacket.Read(buffer, 40), PosePacket.Read(buffer, 44), PosePacket.ReadPose(buffer, 48));
            return shot.Valid;
        }
    }
}
