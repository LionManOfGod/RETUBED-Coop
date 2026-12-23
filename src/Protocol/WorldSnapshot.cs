using System;

namespace RetubedCoop
{
    // One facility's shared hardware. Flags and turrets follow the position order
    // that every computer derives from the same generated layout.
    public sealed class WorldSnapshot
    {
        public const int MaxFlags = 4096, MaxTurrets = 64, Header = 64, MaxSize = Header + MaxFlags/8 + MaxTurrets*4;

        public struct Turret
        {
            public const byte Searching = 1, Locked = 2, Disrupted = 4, Blind = 8;
            public ushort Angle;
            public byte Flags, Shots;
        }

        public uint Signature;
        public float Alarm;                       // Seconds left. Zero is quiet.
        public float Gravity = 1, GravityLook;    // Positive look is heavy, negative is light.
        public float Clock = 1, ClockLook;        // Positive look is slow, negative is fast.
        public int FlagCount, TurretCount;
        public readonly byte[] Flags = new byte[MaxFlags/8];
        public readonly Turret[] Turrets = new Turret[MaxTurrets];

        public bool this[int index]
        {
            get => (Flags[index >> 3] & 1 << (index & 7)) != 0;
            set
            {
                if (value) Flags[index >> 3] |= (byte)(1 << (index & 7));
                else Flags[index >> 3] &= (byte)~(1 << (index & 7));
            }
        }

        private static bool In(float value, float low, float high) => value >= low && value <= high;

        public bool Valid
        {
            get
            {
                if (FlagCount < 0 || FlagCount > MaxFlags || TurretCount < 0 || TurretCount > MaxTurrets ||
                    !In(Alarm,0,600) || !In(Gravity,0,10) || !In(GravityLook,-1,1) ||
                    !In(Clock,.1f,4) || !In(ClockLook,-1,1)) return false;
                for (int i = 0; i < TurretCount; i++) if (Turrets[i].Flags > 15) return false;
                return true;
            }
        }

        private static void Put(byte[] buffer, int at, float value) =>
            PosePacket.Write(buffer,at,unchecked((uint)BitConverter.SingleToInt32Bits(value)));
        private static float Get(byte[] buffer, int at) =>
            BitConverter.Int32BitsToSingle(unchecked((int)PosePacket.Read(buffer,at)));

        internal int Encode(byte[] buffer)
        {
            PosePacket.Write(buffer,36,Signature);
            Put(buffer,40,Alarm);
            Put(buffer,44,Gravity);
            Put(buffer,48,GravityLook);
            Put(buffer,52,Clock);
            Put(buffer,56,ClockLook);
            PosePacket.Write(buffer,60,(uint)(FlagCount | TurretCount << 16));
            int bytes = (FlagCount+7)/8, at = Header + bytes;
            Buffer.BlockCopy(Flags,0,buffer,Header,bytes);
            for (int i = 0; i < TurretCount; i++, at += 4)
                PosePacket.Write(buffer,at,Turrets[i].Angle | (uint)Turrets[i].Flags << 16 | (uint)Turrets[i].Shots << 24);
            return at;
        }

        internal bool Decode(byte[] bytes, int length)
        {
            if (length < Header || length > MaxSize) return false;
            uint counts = PosePacket.Read(bytes,60);
            FlagCount = (int)(counts & 0xffff);
            TurretCount = (int)(counts >> 16);
            if (FlagCount > MaxFlags || TurretCount > MaxTurrets) return false;
            int packed = (FlagCount+7)/8, at = Header + packed;
            if (length != at + TurretCount*4) return false;
            Signature = PosePacket.Read(bytes,36);
            Alarm = Get(bytes,40);
            Gravity = Get(bytes,44);
            GravityLook = Get(bytes,48);
            Clock = Get(bytes,52);
            ClockLook = Get(bytes,56);
            Buffer.BlockCopy(bytes,Header,Flags,0,packed);
            for (int i = 0; i < TurretCount; i++, at += 4)
            {
                uint word = PosePacket.Read(bytes,at);
                Turrets[i] = new Turret { Angle = (ushort)word, Flags = (byte)(word >> 16), Shots = (byte)(word >> 24) };
            }
            return Valid;
        }
    }
}
