namespace RetubedCoop
{
    // Leaves out empty bytes. The first byte is how many bytes the last group is short of 8. Then each group
    // of 8 has a byte that says which of them follow.
    internal static class ZeroPack
    {
        // 0 when the result would not be smaller.
        internal static int Pack(byte[] from, int start, int count, byte[] into)
        {
            int at = 1;
            into[0] = (byte)(-count & 7);
            for (int i = 0; i < count; i += 8)
            {
                if (at + 9 > into.Length) return 0;
                int mask = at++;
                into[mask] = 0;
                for (int k = 0; k < 8 && i + k < count; k++)
                {
                    byte value = from[start + i + k];
                    if (value == 0) continue;
                    into[mask] |= (byte)(1 << k);
                    into[at++] = value;
                }
                if (at >= count) return 0;
            }
            return at;
        }

        // How many bytes it was, or -1 when this was not made by Pack.
        internal static int Unpack(byte[] from, int start, int count, byte[] into, int to, int most)
        {
            if (count < 2 || from[start] > 7) return -1;
            int end = start + count, at = start + 1, size = 0;
            while (at < end)
            {
                byte mask = from[at++];
                if (size + 8 > most + from[start]) return -1;
                int real = at;
                for (int bits = mask; bits != 0; bits &= bits - 1) real++;
                if (real > end) return -1;
                bool last = real == end;
                int width = last ? 8 - from[start] : 8;
                if (mask >> width != 0) return -1;
                for (int k = 0; k < width; k++) into[to + size + k] = (mask >> k & 1) != 0 ? from[at++] : (byte)0;
                size += width;
            }
            return size;
        }
    }
}
