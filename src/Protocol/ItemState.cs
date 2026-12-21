namespace RetubedCoop
{
    public enum ChamberState : uint { None, Empty, Live, Spent }

    public readonly struct ItemState
    {
        public const int Size = 156;
        public readonly uint Id, Content, Epoch, Sequence;
        public readonly ulong Owner;
        public readonly Side Hand;
        public readonly TrackedPose Pose, Muzzle;
        public readonly ChamberState Chamber;
        public readonly uint Shots, Magazine, Rounds;
        public readonly TrackedPose MagazinePose;

        public ItemState(uint id, uint content, uint epoch, uint sequence, ulong owner, Side hand, TrackedPose pose,
            ChamberState chamber = ChamberState.None, uint shots = 0, TrackedPose muzzle = default,
            uint magazine = 0, uint rounds = 0, TrackedPose magazinePose = default)
        {
            Id = id; Content = content; Epoch = epoch; Sequence = sequence;
            Owner = owner; Hand = hand; Pose = pose;
            Chamber = chamber; Shots = shots; Muzzle = muzzle;
            Magazine = magazine; Rounds = rounds; MagazinePose = magazinePose;
        }

        public bool Valid => Id != 0 && Content != 0 && Epoch != 0 && Pose.IsValid &&
            Chamber <= ChamberState.Spent &&
            (Chamber == ChamberState.None ? Muzzle.Empty && Shots == 0 :
                Muzzle.IsValid && ItemLease.DistanceSquared(Muzzle, Pose) < 9) &&
            (Magazine == 0 ? Rounds == 0 && MagazinePose.Empty :
                Chamber != ChamberState.None && Rounds <= 10000 && MagazinePose.IsValid &&
                ItemLease.DistanceSquared(MagazinePose, Pose) < 4) &&
            Hand <= Side.RightHip && (Hand == Side.None) == (Owner == 0);

        internal void Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 8, Id);
            PosePacket.Write(buffer, 32, Content);
            PosePacket.Write(buffer, 36, Epoch);
            PosePacket.Write(buffer, 40, Sequence);
            PosePacket.Write(buffer, 44, (uint)Owner);
            PosePacket.Write(buffer, 48, (uint)(Owner >> 32));
            PosePacket.Write(buffer, 52, (uint)Hand);
            PosePacket.WritePose(buffer, 56, Pose);
            PosePacket.Write(buffer, 84, (uint)Chamber);
            PosePacket.Write(buffer, 88, Shots);
            PosePacket.WritePose(buffer, 92, Muzzle);
            PosePacket.Write(buffer, 120, Magazine);
            PosePacket.Write(buffer, 124, Rounds);
            PosePacket.WritePose(buffer, 128, MagazinePose);
        }

        internal static bool Decode(byte[] bytes, int length, byte[] session, uint room, out ItemState state)
        {
            state = default;
            if (!PosePacket.ReadHeader(bytes, length, session, room, 8, Size, out var id) ||
                id > uint.MaxValue) return false;
            state = new ItemState((uint)id, PosePacket.Read(bytes, 32), PosePacket.Read(bytes, 36),
                PosePacket.Read(bytes, 40), PosePacket.Read(bytes, 44) | ((ulong)PosePacket.Read(bytes, 48) << 32),
                (Side)PosePacket.Read(bytes, 52), PosePacket.ReadPose(bytes, 56),
                (ChamberState)PosePacket.Read(bytes, 84), PosePacket.Read(bytes, 88), PosePacket.ReadPose(bytes, 92),
                PosePacket.Read(bytes, 120), PosePacket.Read(bytes, 124), PosePacket.ReadPose(bytes, 128));
            return state.Valid;
        }
    }
}
