using System;
using System.Runtime.InteropServices;

namespace RetubedCoop
{
    // V13 pose with sparse equipment mounts. All integers and IEEE 754 values are little endian.
    public readonly struct PosePacket
    {
        public const int Size = 331;
        public const int Maximum = Size + Holster.Count * 29 + 56;
        public const byte Version = 106;
        public int Length
        {
            get
            {
                int size = Size + (Frame.Patient == 0 ? 0 : 8) + (Frame.LeftReference.Empty ? 0 : 28) + (Frame.RightReference.Empty ? 0 : 28);
                if (Frame.Pockets != null)
                    foreach (var slot in Frame.Pockets) if (slot.Capacity != 0) size += 29;
                return size;
            }
        }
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

        // Ten bytes for a place within a meter: 0.03 mm, and a turn to about 0.1 degrees.
        internal const int SmallPose = 10;
        private const float SmallRange = 1.01f, SmallTurn = 0.7072f;

        internal static void WriteSmallPose(byte[] buffer, int offset, TrackedPose pose)
        {
            void Place(int at, float value)
            {
                short units = (short)System.Math.Round(System.Math.Max(-1f, System.Math.Min(1f, value / SmallRange)) * 32767);
                buffer[at] = (byte)units;
                buffer[at + 1] = (byte)(units >> 8);
            }
            Place(offset, pose.X);
            Place(offset + 2, pose.Y);
            Place(offset + 4, pose.Z);
            Write(buffer, offset + 6, PackTurn(pose));
        }

        // The largest of the four follows from the others.
        private static uint PackTurn(TrackedPose pose)
        {
            float Part(int i) => i == 0 ? pose.Qx : i == 1 ? pose.Qy : i == 2 ? pose.Qz : pose.Qw;
            int largest = 3;
            for (int i = 0; i < 3; i++) if (System.Math.Abs(Part(i)) > System.Math.Abs(Part(largest))) largest = i;
            float sign = Part(largest) < 0 ? -1 : 1;
            uint packed = (uint)largest;
            for (int i = 0; i < 4; i++)
                if (i != largest) packed = packed << 10 | (uint)(511 + System.Math.Round(System.Math.Max(-1f, System.Math.Min(1f, Part(i) * sign / SmallTurn)) * 511));
            return packed;
        }

        internal static TrackedPose ReadSmallPose(byte[] buffer, int offset)
        {
            float Place(int at) => (short)(buffer[at] | buffer[at + 1] << 8) / 32767f * SmallRange;
            return Turned(Place(offset), Place(offset + 2), Place(offset + 4), Read(buffer, offset + 6));
        }

        // Sixteen bytes for a place anywhere, exactly, and the same turn.
        internal const int WorldPose = 16;

        internal static void WriteWorldPose(byte[] buffer, int offset, TrackedPose pose)
        {
            WriteFloat(buffer, offset, pose.X);
            WriteFloat(buffer, offset + 4, pose.Y);
            WriteFloat(buffer, offset + 8, pose.Z);
            Write(buffer, offset + 12, PackTurn(pose));
        }

        internal static TrackedPose ReadWorldPose(byte[] buffer, int offset) =>
            Turned(ReadFloat(buffer, offset), ReadFloat(buffer, offset + 4), ReadFloat(buffer, offset + 8), Read(buffer, offset + 12));

        private static TrackedPose Turned(float x, float y, float z, uint packed)
        {
            int largest = (int)(packed >> 30);
            float left = 1;
            float Small(int shift)
            {
                float value = ((int)(packed >> shift & 1023) - 511) / 511f * SmallTurn;
                left -= value * value;
                return value;
            }
            float a = Small(20), b = Small(10), c = Small(0), most = (float)System.Math.Sqrt(System.Math.Max(0, left));
            return new TrackedPose(x, y, z,
                largest == 0 ? most : a, largest == 1 ? most : largest == 0 ? a : b,
                largest == 2 ? most : largest == 3 ? c : b, largest == 3 ? most : c);
        }

        private static void WriteGun(byte[] buffer, int offset, HeldGun gun)
        {
            Write(buffer, offset, gun.Item);
            WritePose(buffer, offset + 4, gun.Root);
            WritePose(buffer, offset + 32, gun.Muzzle);
        }

        private static HeldGun ReadGun(byte[] buffer, int offset, uint token, byte bolt) =>
            new HeldGun(Read(buffer, offset), ReadPose(buffer, offset + 4), ReadPose(buffer, offset + 32), token, bolt);

        public bool Encode(byte[] buffer, byte[] session, uint room)
        {
            if (buffer == null || buffer.Length < Length || session == null ||
                session.Length != 16 || Player == 0 || Frame.Patient == Player || !Frame.IsValid) return false;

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
            uint mask = 0;
            int cursor = Size;
            Write(buffer, 327, Hand(Frame.LeftGun) | Hand(Frame.RightGun) << 16);
            buffer[326] = Frame.Movement;
            buffer[325] = (byte)((byte)Frame.RescueHand | (Frame.CapButton << 2) | (Frame.Strong ? 16 : 0));
            if (Frame.Patient != 0)
            {
                Write(buffer, cursor, (uint)Frame.Patient);
                Write(buffer, cursor + 4, (uint)(Frame.Patient >> 32));
                cursor += 8;
            }
            if (Frame.Pockets != null)
                for (int i = 0; i < Holster.Count; i++)
                {
                    var slot = Frame.Pockets[i];
                    if (slot.Capacity == 0) continue;
                    mask |= 1u << i;
                    buffer[cursor++] = slot.Capacity;
                    WritePose(buffer, cursor, slot.Anchor);
                    cursor += 28;
                }
            if (!Frame.LeftReference.Empty)
            {
                mask |= 1u << 30;
                WritePose(buffer,cursor,Frame.LeftReference);
                cursor += 28;
            }
            if (!Frame.RightReference.Empty)
            {
                mask |= 1u << 31;
                WritePose(buffer,cursor,Frame.RightReference);
            }
            buffer[324] = Frame.Foregrip;
            Write(buffer, 320, mask | (Frame.LeftSqueeze ? 1u << 28 : 0) | (Frame.RightSqueeze ? 1u << 29 : 0));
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

        // Tokens end at 1024. The upper four bits say how far back the slide or bolt is.
        private static uint Hand(HeldGun gun) => gun.Token | (uint)gun.Bolt << 12;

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
            if (length < Size || length > Maximum ||
                !ReadHeader(buffer, length, session, room, 1, length, out var player)) return false;
            uint flags = Read(buffer, 320);
            uint mask = flags & ((1u << Holster.Count) - 1);
            bool leftRef = (flags & (1u << 30)) != 0, rightRef = (flags & (1u << 31)) != 0;
            int end = length - (leftRef ? 28 : 0) - (rightRef ? 28 : 0);
            var side = (Side)(buffer[325] & 3);
            byte capButton = (byte)((buffer[325] >> 2) & 3);
            bool strong = (buffer[325] & 16) != 0;
            if (buffer[325] > 31) return false;
            int start = Size + (side == Side.None ? 0 : 8);
            if (end < start || (end-start)%29 != 0) return false;
            ulong patient = side == Side.None ? 0 : Read(buffer, Size) | ((ulong)Read(buffer, Size+4) << 32);
            if (patient == player) return false;
            var pockets = mask == 0 ? null : new Holster[Holster.Count];
            int cursor = start;
            for (int i = 0; mask != 0; i++, mask >>= 1)
            {
                if ((mask & 1) == 0) continue;
                if (cursor + 29 > end || buffer[cursor] == 0) return false;
                pockets[i] = new Holster(buffer[cursor], ReadPose(buffer, cursor + 1));
                cursor += 29;
            }
            if (cursor != end) return false;
            var left = leftRef ? ReadPose(buffer,end) : default;
            var right = rightRef ? ReadPose(buffer,length-28) : default;
            if ((leftRef && left.Empty) || (rightRef && right.Empty)) return false;
            uint tokens = Read(buffer, 327);
            var frame = new PoseFrame(Read(buffer, 32), Read(buffer, 36),
                ReadPose(buffer, 40), ReadPose(buffer, 68), ReadPose(buffer, 96),
                ReadGun(buffer, 124, tokens & 4095, (byte)(tokens >> 12 & 15)), ReadGun(buffer, 184, tokens >> 16 & 4095, (byte)(tokens >> 28)),
                new Grip(Read(buffer, 244), Read(buffer, 248), buffer[260]), new Grip(Read(buffer, 252), Read(buffer, 256), buffer[261]),
                new Holster(buffer[262], ReadPose(buffer, 264)), new Holster(buffer[263], ReadPose(buffer, 292)), pockets,
                (flags & (1u << 28)) != 0, (flags & (1u << 29)) != 0, left, right, buffer[324], patient, side, capButton, buffer[326], strong: strong);
            if (!frame.IsValid) return false;
            packet = new PosePacket(player, frame);
            return true;
        }
    }
}
