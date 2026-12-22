using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Gives the next item leaving an account one ID that survives a restart.
    // The receiving save remembers that ID, so a repeated delivery is ignored.
    internal sealed class OwnOutbox
    {
        private readonly string path;
        private byte[] digest;
        internal Guid Id { get; private set; }

        internal OwnOutbox(string folder, Guid owner)
        {
            path = Path.Combine(folder, owner.ToString("N") + ".outbox");
            if (!File.Exists(path)) return;
            var saved = File.ReadAllBytes(path);
            if (saved.Length != 48) throw new InvalidDataException("Invalid delivery record.");
            Id = new Guid(saved.Take(16).ToArray());
            digest = saved.Skip(16).ToArray();
        }

        internal Guid Stage(string record)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(record));
            if (Id != Guid.Empty && digest.SequenceEqual(hash)) return Id;
            var id = Guid.NewGuid();
            using (var output = new FileStream(path + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                output.Write(id.ToByteArray(), 0, 16);
                output.Write(hash, 0, 32);
                output.Flush(true);
            }
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
            digest = hash;
            return Id = id;
        }

        internal bool Holds(string record)
        {
            if (Id == Guid.Empty) return false;
            using var sha = SHA256.Create();
            return digest.SequenceEqual(sha.ComputeHash(Encoding.UTF8.GetBytes(record)));
        }

        internal void Clear()
        {
            File.Delete(path);
            Id = Guid.Empty;
            digest = null;
        }
    }
}
