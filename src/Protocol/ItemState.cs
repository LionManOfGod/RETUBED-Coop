namespace RetubedCoop
{
    public readonly struct ItemState
    {
        public const int Size = 84;
        public readonly uint Id, Content, Epoch, Sequence;
        public readonly ulong Owner;
        public readonly Side Hand;
        public readonly TrackedPose Pose;

        public ItemState(uint id, uint content, uint epoch, uint sequence, ulong owner, Side hand, TrackedPose pose)
        {
            Id = id; Content = content; Epoch = epoch; Sequence = sequence;
            Owner = owner; Hand = hand; Pose = pose;
        }

        public bool Valid => Id != 0 && Content != 0 && Epoch != 0 && Pose.IsValid &&
            Hand <= Side.Right && (Hand == Side.None) == (Owner == 0);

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
        }

        internal static bool Decode(byte[] bytes, int length, byte[] session, uint room, out ItemState state)
        {
            state = default;
            if (!PosePacket.ReadHeader(bytes, length, session, room, 8, Size, out var id) ||
                id > uint.MaxValue) return false;
            state = new ItemState((uint)id, PosePacket.Read(bytes, 32), PosePacket.Read(bytes, 36),
                PosePacket.Read(bytes, 40), PosePacket.Read(bytes, 44) | ((ulong)PosePacket.Read(bytes, 48) << 32),
                (Side)PosePacket.Read(bytes, 52), PosePacket.ReadPose(bytes, 56));
            return state.Valid;
        }
    }
}
