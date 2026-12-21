using System;

namespace RetubedCoop
{
    // Null rounds denotes ordinary loot. An empty array denotes an empty magazine.
    public sealed class ExtractedItem
    {
        public const int Limit = 200;
        internal const int Header = 60, Maximum = Header + Limit * 5;
        public readonly int Seed;
        public readonly (uint Content, bool Fired)[] Rounds;

        public ExtractedItem(int seed, (uint Content, bool Fired)[] rounds = null)
        {
            if (rounds != null && (rounds.Length > Limit || Array.Exists(rounds, r => r.Content == 0)))
                throw new ArgumentException(nameof(rounds));
            Seed = seed;
            Rounds = rounds;
        }

        internal int Write(byte[] packet)
        {
            PosePacket.Write(packet, 52, unchecked((uint)Seed));
            PosePacket.Write(packet, 56, Rounds == null ? 0u : (uint)Rounds.Length + 1);
            int offset = Header;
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
            if (--count > Limit || Header + 5 * count != length) return null;
            var rounds = new (uint Content, bool Fired)[count];
            for (int i = 0; i < rounds.Length; i++)
            {
                int offset = Header + 5 * i;
                uint content = PosePacket.Read(packet, offset);
                byte fired = packet[offset + 4];
                if (content == 0 || fired > 1) return null;
                rounds[i] = (content, fired == 1);
            }
            return new ExtractedItem(seed, rounds);
        }
    }
}
