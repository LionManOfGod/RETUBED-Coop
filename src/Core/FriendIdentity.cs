using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Who this player is to their friends. The friend code comes from the public half of a key, and
    // only the private half can sign for it. Knowing a code is not enough to pose as its owner.
    internal sealed class FriendIdentity : IDisposable
    {
        internal const int KeySize = 256, CodeLength = 12;
        // No I, L, O or U, which read like others.
        private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        private const int Stretch = 20000;
        private static readonly byte[] Exponent = { 1, 0, 1 };
        private readonly RSACryptoServiceProvider key;
        internal readonly byte[] Public;
        internal readonly string Code;

        private FriendIdentity(RSACryptoServiceProvider key)
        {
            this.key = key;
            Public = key.ExportParameters(false).Modulus;
            Code = CodeOf(Public) ?? throw new CryptographicException("Unexpected friend key.");
        }

        // Making a key takes a while. Call this away from the game's main thread.
        internal static FriendIdentity Open(string file)
        {
            var key = new RSACryptoServiceProvider(KeySize * 8) { PersistKeyInCsp = false };
            try
            {
                // An unreadable file throws. Replacing it would lose the player's code for good.
                if (File.Exists(file)) key.FromXmlString(File.ReadAllText(file));
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    string pending = file + ".new";
                    File.WriteAllText(pending, key.ToXmlString(true));
                    File.Move(pending, file);
                }
                return new FriendIdentity(key);
            }
            catch { key.Dispose(); throw; }
        }

        internal static string CodeOf(byte[] key)
        {
            if (key == null || key.Length != KeySize || key[0] < 128) return null;
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(key);
            // Slows down anybody trying keys until one gives a friend's code.
            for (int i = 0; i < Stretch; i++) hash = sha.ComputeHash(hash);
            ulong bits = BitConverter.ToUInt64(hash, 0);
            var code = new char[CodeLength];
            for (int i = 0; i < code.Length; i++, bits >>= 5) code[i] = Letters[(int)(bits & 31)];
            return new string(code);
        }

        // Accepts what people type: any case, spaces, dashes and look-alikes. Null if it is not a code.
        internal static string Read(string typed)
        {
            var code = new StringBuilder();
            foreach (char c in (typed ?? "").ToUpperInvariant())
            {
                if (c == ' ' || c == '-') continue;
                char letter = c == 'O' ? '0' : c == 'I' || c == 'L' ? '1' : c;
                if (Letters.IndexOf(letter) < 0) return null;
                code.Append(letter);
            }
            return code.Length == CodeLength ? code.ToString() : null;
        }

        internal static string Show(string code) => code.Substring(0,4) + "-" + code.Substring(4,4) + "-" + code.Substring(8);

        // The purpose keeps a host's signature from passing as a guest's.
        private static byte[] Message(string purpose, byte[] exchange)
        {
            var label = Encoding.UTF8.GetBytes("LionMan Coop friend v1 " + purpose + "\0");
            var message = new byte[label.Length + exchange.Length];
            label.CopyTo(message, 0);
            exchange.CopyTo(message, label.Length);
            return message;
        }

        // Exchange must be fresh for every join and known to both sides.
        internal byte[] Sign(string purpose, byte[] exchange) => key.SignData(Message(purpose, exchange), "SHA256");

        internal static bool Verify(byte[] key, string purpose, byte[] exchange, byte[] signature)
        {
            if (key == null || key.Length != KeySize || key[0] < 128 || signature == null || signature.Length != KeySize) return false;
            using var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false };
            try
            {
                rsa.ImportParameters(new RSAParameters { Modulus = key, Exponent = Exponent });
                return rsa.VerifyData(Message(purpose, exchange), "SHA256", signature);
            }
            catch (CryptographicException) { return false; }
        }

        public void Dispose() => key.Dispose();
    }
}
