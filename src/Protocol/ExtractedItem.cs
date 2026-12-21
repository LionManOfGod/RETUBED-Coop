using System;

namespace RetubedCoop
{
    // Null rounds denotes ordinary loot. An empty array denotes an empty magazine.
    public sealed class ExtractedItem
    {
        public const int Limit = 200;
        internal const int Header = 60, Maximum = 1200, GunHeader = 76, MountSize = 20;
        public struct Mount
        {
            public uint Item;
            public int Seed;
            public byte Parent, Socket, Slot, Point;
            public bool Flipped;
            public float Rail, Turns;
            internal bool Valid(int index) => Item != 0 && Parent <= index && Point < 128 &&
                Math.Abs(Rail) <= 2 && Turns >= 0 && Turns <= 256;
        }
        public sealed class Weapon
        {
            public uint Magazine, Chamber;
            public int MagazineSeed;
            public bool Fired;
            public Mount[] Mounts = Array.Empty<Mount>();
        }
        public readonly Weapon Gun;
        public readonly int Seed;
        public readonly (uint Content, bool Fired)[] Rounds;

        public ExtractedItem(int seed, (uint Content, bool Fired)[] rounds = null, Weapon gun = null)
        {
            if (rounds != null && (rounds.Length > Limit || Array.Exists(rounds, r => r.Content == 0)))
                throw new ArgumentException(nameof(rounds));
            if (gun != null)
            {
                if (gun.Mounts == null || gun.Mounts.Length > 24 ||
                    (gun.Magazine == 0) != (rounds == null) || (gun.Chamber == 0 && gun.Fired) ||
                    GunHeader + MountSize * gun.Mounts.Length + 5 * (rounds?.Length ?? 0) > Maximum)
                    throw new ArgumentException(nameof(gun));
                for (int i=0; i<gun.Mounts.Length; i++)
                    if (!gun.Mounts[i].Valid(i)) throw new ArgumentException(nameof(gun));
            }
            Gun = gun;
            Seed = seed;
            Rounds = rounds;
        }

        internal int Write(byte[] packet)
        {
            PosePacket.Write(packet, 52, unchecked((uint)Seed));
            PosePacket.Write(packet, 56, Rounds == null ? 0u : (uint)Rounds.Length + 1);
            int offset = Header;
            if (Gun != null)
            {
                PosePacket.Write(packet,56,0x80000000u | (uint)(Rounds?.Length ?? 0));
                PosePacket.Write(packet,60,Gun.Magazine);
                PosePacket.Write(packet,64,unchecked((uint)Gun.MagazineSeed));
                PosePacket.Write(packet,68,Gun.Chamber);
                PosePacket.Write(packet,72,(uint)Gun.Mounts.Length | (Gun.Fired ? 256u : 0));
                offset = GunHeader;
                foreach (var m in Gun.Mounts)
                {
                    PosePacket.Write(packet,offset,m.Item);
                    PosePacket.Write(packet,offset+4,unchecked((uint)m.Seed));
                    packet[offset+8] = m.Parent;
                    packet[offset+9] = m.Socket;
                    packet[offset+10] = m.Slot;
                    packet[offset+11] = (byte)(m.Point | (m.Flipped ? 128 : 0));
                    PosePacket.WriteFloat(packet,offset+12,m.Rail);
                    PosePacket.WriteFloat(packet,offset+16,m.Turns);
                    offset += MountSize;
                }
            }
            if (Rounds != null)
                foreach (var round in Rounds)
                {
                    PosePacket.Write(packet, offset, round.Content);
                    packet[offset + 4] = round.Fired ? (byte)1 : (byte)0;
                    offset += 5;
                }
            return offset;
        }

        internal static ExtractedItem Read(byte[] packet, int length)
        {
            if (length < Header || length > Maximum || packet == null || packet.Length < length) return null;
            int seed = unchecked((int)PosePacket.Read(packet, 52));
            uint count = PosePacket.Read(packet, 56);
            if (count == 0) return length == Header ? new ExtractedItem(seed) : null;
            int start = Header;
            Weapon gun = null;
            if ((count & 0x80000000u) != 0)
            {
                count &= 0x7fffffffu;
                if (length < GunHeader || count > Limit) return null;
                uint flags = PosePacket.Read(packet,72), n = flags & 255;
                if (flags > 511 || n > 24 || GunHeader + n*MountSize + count*5 != length) return null;
                gun = new Weapon { Magazine = PosePacket.Read(packet,60),
                    MagazineSeed = unchecked((int)PosePacket.Read(packet,64)), Chamber = PosePacket.Read(packet,68),
                    Fired = flags >= 256, Mounts = new Mount[n] };
                if ((gun.Magazine == 0 && count != 0) || (gun.Chamber == 0 && gun.Fired)) return null;
                start = GunHeader;
                for (int i=0; i<n; i++,start+=MountSize)
                {
                    var m = new Mount { Item = PosePacket.Read(packet,start), Seed = unchecked((int)PosePacket.Read(packet,start+4)),
                        Parent = packet[start+8], Socket = packet[start+9], Slot = packet[start+10],
                        Point = (byte)(packet[start+11] & 127), Flipped = packet[start+11] >= 128,
                        Rail = PosePacket.ReadFloat(packet,start+12), Turns = PosePacket.ReadFloat(packet,start+16) };
                    if (!m.Valid(i)) return null;
                    gun.Mounts[i] = m;
                }
                if (gun.Magazine == 0) return new ExtractedItem(seed,null,gun);
            }
            else if (--count > Limit || Header + 5 * count != length) return null;
            var rounds = new (uint Content, bool Fired)[count];
            for (int i = 0; i < rounds.Length; i++)
            {
                int offset = start + 5 * i;
                uint content = PosePacket.Read(packet, offset);
                byte fired = packet[offset + 4];
                if (content == 0 || fired > 1) return null;
                rounds[i] = (content, fired == 1);
            }
            return new ExtractedItem(seed, rounds, gun);
        }
    }
}
