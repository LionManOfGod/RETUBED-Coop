using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // Epic carries less in one packet than the mod's largest datagram. Longer ones travel in
    // two parts. If either is lost the whole is, like any other datagram.
    internal sealed class DatagramParts
    {
        private const int Mark = 3, Slots = 16;

        private sealed class Half
        {
            internal ushort Id;
            internal byte Part;
            internal byte[] Data;
        }

        private readonly int limit;
        private readonly Dictionary<IPEndPoint, Half[]> waiting = new Dictionary<IPEndPoint, Half[]>();
        private ushort next;

        internal DatagramParts(int limit)
        {
            if (limit <= Mark) throw new ArgumentOutOfRangeException(nameof(limit));
            this.limit = limit;
        }

        internal int Maximum => 2 * (limit - Mark);

        internal byte[][] Split(byte[] data, int length)
        {
            if (length < 0 || length > Maximum) throw new ArgumentOutOfRangeException(nameof(length));
            ushort id = unchecked(++next);
            if (length <= limit - Mark) return new[] { Part(data, 0, length, 0, id) };
            int first = (length + 1) / 2;
            return new[] { Part(data, 0, first, 1, id), Part(data, first, length - first, 2, id) };
        }

        private static byte[] Part(byte[] data, int from, int length, byte part, ushort id)
        {
            var packet = new byte[Mark + length];
            packet[0] = part;
            packet[1] = (byte)id;
            packet[2] = (byte)(id >> 8);
            Buffer.BlockCopy(data, from, packet, Mark, length);
            return packet;
        }

        // The datagram's length once it is whole, otherwise -1.
        internal int Join(IPEndPoint source, byte[] packet, int length, byte[] output)
        {
            if (length < Mark || length > limit || length > packet.Length || packet[0] > 2) return -1;
            int size = length - Mark;
            if (packet[0] == 0)
            {
                if (size > output.Length) return -1;
                Buffer.BlockCopy(packet, Mark, output, 0, size);
                return size;
            }
            if (!waiting.TryGetValue(source, out var slots)) waiting.Add(source, slots = new Half[Slots]);
            ushort id = (ushort)(packet[1] | packet[2] << 8);
            var other = slots[id % Slots];
            if (other == null || other.Id != id || other.Part == packet[0])
            {
                var data = new byte[size];
                Buffer.BlockCopy(packet, Mark, data, 0, size);
                slots[id % Slots] = new Half { Id = id, Part = packet[0], Data = data };
                return -1;
            }
            slots[id % Slots] = null;
            int total = size + other.Data.Length;
            if (total > output.Length) return -1;
            bool last = packet[0] == 2;
            Buffer.BlockCopy(other.Data, 0, output, last ? 0 : size, other.Data.Length);
            Buffer.BlockCopy(packet, Mark, output, last ? other.Data.Length : 0, size);
            return total;
        }

        internal void Forget(IPEndPoint source) => waiting.Remove(source);
    }
}
