using System;
using System.Runtime.InteropServices;

namespace RetubedCoop
{
    // Fixed-size v7 packet. All integers and IEEE 754 values are little endian.
    public readonly struct PosePacket
    {
        public const int Size = 320;
        public const byte Version = 7;
        public readonly ulong Player;
        public readonly PoseFrame Frame;

        public PosePacket(ulong player, PoseFrame frame)
        {
            Player = player;
            Frame = frame;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct Bits
        {
            [FieldOffset(0)] public float Float;
            [FieldOffset(0)] public uint Word;
        }

        internal static void Write(byte[] buffer, int offset, uint value)
        {
            for (int i = 0; i < 4; i++)
                buffer[offset + i] = (byte)(value >> (8 * i));
        }

        internal static uint Read(byte[] buffer, int offset)
        {
            uint value = 0;
            for (int i = 0; i < 4; i++)
                value |= (uint)buffer[offset + i] << (8 * i);
            return value;
        }

        internal static void WriteFloat(byte[] buffer, int offset, float value)
        {
            Write(buffer, offset, new Bits { Float = value }.Word);
        }

        internal static float ReadFloat(byte[] buffer, int offset)
        {
            return new Bits { Word = Read(buffer, offset) }.Float;
        }

        internal static void WritePose(byte[] buffer, int offset, TrackedPose pose)
        {
            WriteFloat(buffer, offset, pose.X);
            WriteFloat(buffer, offset + 4, pose.Y);
            WriteFloat(buffer, offset + 8, pose.Z);
            WriteFloat(buffer, offset + 12, pose.Qx);
            WriteFloat(buffer, offset + 16, pose.Qy);
            WriteFloat(buffer, offset + 20, pose.Qz);
            WriteFloat(buffer, offset + 24, pose.Qw);
        }

        internal static TrackedPose ReadPose(byte[] buffer, int offset)
        {
            return new TrackedPose(ReadFloat(buffer, offset), ReadFloat(buffer, offset + 4),
                ReadFloat(buffer, offset + 8), ReadFloat(buffer, offset + 12),
                ReadFloat(buffer, offset + 16), ReadFloat(buffer, offset + 20),
                ReadFloat(buffer, offset + 24));
        }

        private static void WriteGun(byte[] buffer, int offset, HeldGun gun)
        {
            Write(buffer, offset, gun.Item);
            WritePose(buffer, offset + 4, gun.Root);
            WritePose(buffer, offset + 32, gun.Muzzle);
        }

        private static HeldGun ReadGun(byte[] buffer, int offset) =>
            new HeldGun(Read(buffer, offset), ReadPose(buffer, offset + 4), ReadPose(buffer, offset + 32));

        public bool Encode(byte[] buffer, byte[] session, uint room)
        {
            if (buffer == null || buffer.Length < Size || session == null ||
                session.Length != 16 || Player == 0 || !Frame.IsValid) return false;

            WriteHeader(buffer, session, room, 1, Player);
            Write(buffer, 32, Frame.Sequence);
            Write(buffer, 36, Frame.TimeMilliseconds);
            WritePose(buffer, 40, Frame.Head);
            WritePose(buffer, 68, Frame.LeftHand);
            WritePose(buffer, 96, Frame.RightHand);
            WriteGun(buffer, 124, Frame.LeftGun);
            WriteGun(buffer, 184, Frame.RightGun);
            Write(buffer, 244, Frame.LeftGrip.Id);
            Write(buffer, 248, Frame.LeftGrip.Epoch);
            Write(buffer, 252, Frame.RightGrip.Id);
            Write(buffer, 256, Frame.RightGrip.Epoch);
            buffer[260] = Frame.LeftGrip.Trigger;
            buffer[261] = Frame.RightGrip.Trigger;
            buffer[262] = Frame.LeftSlot.Capacity;
            buffer[263] = Frame.RightSlot.Capacity;
            WritePose(buffer, 264, Frame.LeftSlot.Anchor);
            WritePose(buffer, 292, Frame.RightSlot.Anchor);
            return true;
        }

        internal static void WriteHeader(byte[] buffer, byte[] session, uint room, byte type, ulong player)
        {
            buffer[0] = (byte)'R';
            buffer[1] = (byte)'C';
            buffer[2] = Version;
            buffer[3] = type;
            Buffer.BlockCopy(session, 0, buffer, 4, 16);
            Write(buffer, 20, room);
            Write(buffer, 24, (uint)player);
            Write(buffer, 28, (uint)(player >> 32));
        }

        internal static bool ReadHeader(byte[] buffer, int length, byte[] session, uint room,
            byte type, int expectedSize, out ulong player)
        {
            player = 0;
            if (length != expectedSize || buffer == null || buffer.Length < expectedSize ||
                session == null || session.Length != 16 ||
                buffer[0] != 'R' || buffer[1] != 'C' || buffer[2] != Version ||
                buffer[3] != type || Read(buffer, 20) != room) return false;
            for (int i = 0; i < 16; i++)
                if (session[i] != buffer[i + 4]) return false;

            player = Read(buffer, 24) | ((ulong)Read(buffer, 28) << 32);
            return player != 0;
        }

        public static bool TryDecode(byte[] buffer, int length, byte[] session, uint room,
                                     out PosePacket packet)
        {
            packet = default;
            if (!ReadHeader(buffer, length, session, room, 1, Size, out var player)) return false;
            var frame = new PoseFrame(Read(buffer, 32), Read(buffer, 36),
                ReadPose(buffer, 40), ReadPose(buffer, 68), ReadPose(buffer, 96),
                ReadGun(buffer, 124), ReadGun(buffer, 184),
                new Grip(Read(buffer, 244), Read(buffer, 248), buffer[260]), new Grip(Read(buffer, 252), Read(buffer, 256), buffer[261]),
                new Holster(buffer[262], ReadPose(buffer, 264)), new Holster(buffer[263], ReadPose(buffer, 292)));
            if (!frame.IsValid) return false;
            packet = new PosePacket(player, frame);
            return true;
        }
    }
}
