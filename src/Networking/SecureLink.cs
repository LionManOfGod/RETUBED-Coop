using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Encrypts and authenticates every gameplay datagram with keys from the
    // session ID, which RoomExchange only gives to someone with the room code.
    // Everyone in a room shares these keys: this keeps outsiders out, not guests
    // apart. Layout: sender (8), counter (8), AES-CTR data, HMAC-SHA256 tag (16).
    internal sealed class SecureLink : IDisposable
    {
        internal const int Overhead = Header + Tag;
        private const int Header = 16, Tag = 16, MaxSenders = 256;
        private readonly byte[] sender = RoomExchange.Random(8);
        private readonly HMACSHA256 mac;
        private readonly Aes aes;
        private readonly ICryptoTransform cipher;
        private readonly Dictionary<ulong, Window> windows = new Dictionary<ulong, Window>();
        private byte[] blocks = new byte[1280], stream = new byte[1280];
        private ulong counter;

#if COOP_TESTS
        // Older offline tests forge datagrams below this layer. Release builds
        // do not contain this switch.
        internal static bool Plain;
#endif

        internal SecureLink(byte[] session)
        {
            mac = new HMACSHA256(Derive(session, "LionMan Coop tag v1"));
            aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.Key = Derive(session, "LionMan Coop data v1");
            cipher = aes.CreateEncryptor();
        }

        private static byte[] Derive(byte[] session, string label)
        {
            using var mac = new HMACSHA256(session);
            return mac.ComputeHash(Encoding.UTF8.GetBytes(label));
        }

        internal int Seal(byte[] data, int length, byte[] output)
        {
#if COOP_TESTS
            if (Plain) { Array.Copy(data, output, length); return length; }
#endif
            sender.CopyTo(output, 0);
            BitConverter.GetBytes(++counter).CopyTo(output, 8);
            Crypt(data, 0, length, output, Header, output);
            Array.Copy(mac.ComputeHash(output, 0, Header + length), 0, output, Header + length, Tag);
            return length + Overhead;
        }

        // Returns the data length, or -1 for forged, altered or repeated packets.
        internal int Open(byte[] packet, int length, byte[] output)
        {
#if COOP_TESTS
            if (Plain) { Array.Copy(packet, output, length); return length; }
#endif
            int size = length - Overhead;
            if (size < 0 || size > output.Length || length > packet.Length ||
                !RoomExchange.Same(mac.ComputeHash(packet, 0, length - Tag), packet, length - Tag, Tag)) return -1;
            ulong from = BitConverter.ToUInt64(packet, 0);
            if (from == BitConverter.ToUInt64(sender, 0)) return -1;
            if (!windows.TryGetValue(from, out var window))
            {
                if (windows.Count >= MaxSenders) return -1;
                windows.Add(from, window = new Window());
            }
            if (!window.Admit(BitConverter.ToUInt64(packet, 8))) return -1;
            Crypt(packet, Header, size, output, 0, packet);
            return size;
        }

        private void Crypt(byte[] input, int from, int length, byte[] output, int to, byte[] header)
        {
            int size = (length + 15) / 16 * 16;
            if (size == 0) return;
            if (blocks.Length < size) { blocks = new byte[size]; stream = new byte[size]; }
            // Sender and counter never repeat under one key. The counter stays
            // below 2^48, so its top two bytes number the blocks.
            for (int i = 0; i < size; i += 16)
            {
                Array.Copy(header, 0, blocks, i, 14);
                blocks[i + 14] = (byte)(i >> 4);
                blocks[i + 15] = (byte)(i >> 12);
            }
            cipher.TransformBlock(blocks, 0, size, stream, 0);
            for (int i = 0; i < length; i++) output[to + i] = (byte)(input[from + i] ^ stream[i]);
        }

        // Accepts reordered packets up to 1024 behind the newest, each once.
        private sealed class Window
        {
            private const int Size = 1024;
            private readonly ulong[] slots = new ulong[Size];
            private ulong newest;
            internal bool Admit(ulong value)
            {
                if (value == 0 || value >> 48 != 0 || value + Size <= newest) return false;
                int slot = (int)(value % Size);
                if (slots[slot] >= value) return false;
                slots[slot] = value;
                if (value > newest) newest = value;
                return true;
            }
        }

        public void Dispose()
        {
            cipher.Dispose();
            aes.Dispose();
            mac.Dispose();
        }
    }
}
