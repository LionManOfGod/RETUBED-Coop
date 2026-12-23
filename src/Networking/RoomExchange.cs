using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Proves that two PCs know the same room code without sending it. A short
    // code is only safe if a listener cannot test guesses offline, so this is a
    // password-authenticated key exchange in the style of CPace: Diffie-Hellman
    // from a generator derived from the code. One exchange tests one guess.
    internal sealed class RoomExchange
    {
        internal const int PublicSize = 256, NonceSize = 16, TagSize = 32;
        // RFC 3526 group 14, a 2048-bit safe prime.
        internal static readonly BigInteger Prime = BigInteger.Parse("0" +
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74" +
            "020BBEA63B139B22514A08798E3404DDEF9519B3CD3A431B302B0A6DF25F1437" +
            "4FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED" +
            "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3DC2007CB8A163BF05" +
            "98DA48361C55D39A69163FA8FD24CF5F83655D23DCA3AD961C62F356208552BB" +
            "9ED529077096966D670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B" +
            "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9DE2BCBF695581718" +
            "3995497CEA956AE515D2261898FA051015728E5A8AACAA68FFFFFFFFFFFFFFFF",
            NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private readonly uint build;
        private readonly byte[] guestNonce, secret = Random(32);
        internal readonly byte[] Public;

        internal RoomExchange(uint build, uint code, byte[] guestNonce)
        {
            this.build = build;
            this.guestNonce = guestNonce;
            Public = Bytes(BigInteger.ModPow(Generator(build, code, guestNonce), Number(secret, 0, secret.Length), Prime));
        }

        private static BigInteger Generator(uint build, uint code, byte[] nonce)
        {
            using var sha = SHA256.Create();
            // Longer than the prime, so the remainder is close to uniform.
            var wide = new byte[288];
            for (int i = 0; i < 9; i++)
                sha.ComputeHash(Join("LionMan Coop room code v1", BitConverter.GetBytes(i), BitConverter.GetBytes(build),
                    BitConverter.GetBytes(code), nonce)).CopyTo(wide, i * 32);
            // Squaring stays in the prime-order subgroup.
            var value = Number(wide, 0, wide.Length) % Prime;
            return value * value % Prime;
        }

        // Null rejects a public value that would force a predictable secret.
        internal Keys Agree(byte[] peer, byte[] hostNonce, bool hosting)
        {
            var other = Number(peer, 0, peer.Length);
            if (peer.Length != PublicSize || other <= BigInteger.One || other >= Prime - BigInteger.One) return null;
            using var sha = SHA256.Create();
            using var mac = new HMACSHA256(sha.ComputeHash(Bytes(BigInteger.ModPow(other, Number(secret, 0, secret.Length), Prime))));
            return new Keys(mac.ComputeHash(Join("transcript", BitConverter.GetBytes(build), guestNonce, hostNonce,
                hosting ? peer : Public, hosting ? Public : peer)));
        }

        internal sealed class Keys
        {
            private readonly byte[] key;
            internal Keys(byte[] key) { this.key = key; }
            private byte[] Tag(string label, params byte[][] parts)
            {
                using var mac = new HMACSHA256(key);
                return mac.ComputeHash(Join(label, parts));
            }
            internal byte[] GuestProof() => Tag("guest");
            internal byte[] HostProof(byte[] hidden) => Tag("host", hidden);
            // Used for one 16-byte session key in one exchange.
            internal byte[] Mask(byte[] session)
            {
                var mask = Tag("session");
                var result = new byte[16];
                for (int i = 0; i < result.Length; i++) result[i] = (byte)(session[i] ^ mask[i]);
                return result;
            }
        }

        internal static byte[] Random(int length)
        {
            var bytes = new byte[length];
            using var generator = RandomNumberGenerator.Create();
            generator.GetBytes(bytes);
            return bytes;
        }

        internal static bool Same(byte[] expected, byte[] data, int offset, int length)
        {
            if (offset < 0 || data.Length - offset < length || expected.Length < length) return false;
            int difference = 0;
            for (int i = 0; i < length; i++) difference |= expected[i] ^ data[offset + i];
            return difference == 0;
        }

        private static BigInteger Number(byte[] bytes, int offset, int length)
        {
            // The extra zero keeps the little-endian value positive.
            var value = new byte[length + 1];
            Array.Copy(bytes, offset, value, 0, length);
            return new BigInteger(value);
        }

        private static byte[] Bytes(BigInteger value)
        {
            var result = new byte[PublicSize];
            var bytes = value.ToByteArray();
            Array.Copy(bytes, result, Math.Min(bytes.Length, result.Length));
            return result;
        }

        // Lengths keep different inputs from producing the same bytes.
        private static byte[] Join(string label, params byte[][] parts)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8);
            writer.Write(label);
            foreach (var part in parts) { writer.Write(part.Length); writer.Write(part); }
            writer.Flush();
            return stream.ToArray();
        }
    }
}
