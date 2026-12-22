using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Personal VendOS uploads can precede room admission. Until the host
    // supplies a stable campaign scope there is no safe destination on disk.
    internal sealed class UploadJournal
    {
        private const int Magic = 0x31444E56, MaxEntries = 16384, MaxBytes = 4194304;
        private static readonly Encoding Utf8 = new UTF8Encoding(false,true);
        private readonly HashSet<string> items = new(StringComparer.Ordinal);
        private Guid owner, scope;
        private string path;
        private bool dirty;

        internal Guid Scope => scope;
        internal IReadOnlyCollection<string> Items => items;

        private static bool Valid(string id) => id != null && id.Length <= 512 &&
            id.StartsWith("extref://",StringComparison.Ordinal) && !id.Any(char.IsControl);

        internal void Record(string id)
        {
            if (!Valid(id) || items.Count >= MaxEntries && !items.Contains(id))
                throw new InvalidDataException("Invalid VendOS upload.");
            if (items.Add(id)) dirty = true;
        }

        internal void Bind(string directory,Guid player,Guid campaign)
        {
            if (player == Guid.Empty || campaign == Guid.Empty || scope != Guid.Empty)
                throw new InvalidOperationException("Missing or repeated upload identity.");
            string file = Path.Combine(directory,campaign.ToString("N")+"."+player.ToString("N")+".uploads");
            if (File.Exists(file))
            {
                using var input = File.OpenRead(file);
                if (input.Length < 72 || input.Length > MaxBytes) throw new InvalidDataException("Invalid upload size.");
                using var reader = new BinaryReader(input,Utf8);
                var payload = reader.ReadBytes((int)input.Length-32);
                using var digest = SHA256.Create();
                if (!digest.ComputeHash(payload).SequenceEqual(reader.ReadBytes(32)))
                    throw new InvalidDataException("Damaged VendOS uploads.");
                using var data = new BinaryReader(new MemoryStream(payload),Utf8);
                if (data.ReadInt32() != Magic || new Guid(data.ReadBytes(16)) != player ||
                    new Guid(data.ReadBytes(16)) != campaign)
                    throw new InvalidDataException("VendOS uploads belong to another account.");
                int count = data.ReadInt32();
                if (count < 1 || count > MaxEntries) throw new InvalidDataException("Invalid upload count.");
                var saved = new HashSet<string>(StringComparer.Ordinal);
                for (int i=0;i<count;i++)
                {
                    string id = data.ReadString();
                    if (!Valid(id) || !saved.Add(id)) throw new InvalidDataException("Invalid saved upload.");
                }
                if (data.BaseStream.Position != payload.Length || saved.Union(items).Count() > MaxEntries)
                    throw new InvalidDataException("Unexpected VendOS records.");
                items.UnionWith(saved);
            }
            owner = player;
            scope = campaign;
            path = file;
        }

        internal void Flush()
        {
            if (!dirty || path == null) return;
            using var payload = new MemoryStream();
            using var writer = new BinaryWriter(payload,Utf8,true);
            writer.Write(Magic);
            writer.Write(owner.ToByteArray());
            writer.Write(scope.ToByteArray());
            writer.Write(items.Count);
            foreach (string id in items.OrderBy(x => x,StringComparer.Ordinal)) writer.Write(id);
            writer.Flush();
            if (payload.Length+32 > MaxBytes) throw new InvalidDataException("Too many VendOS uploads.");
            payload.Position = 0;
            using var digest = SHA256.Create();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var output = File.Create(path+".new"))
            {
                payload.WriteTo(output);
                output.Write(digest.ComputeHash(payload),0,32);
                output.Flush(true);
            }
            if (File.Exists(path)) File.Replace(path+".new",path,null);
            else File.Move(path+".new",path);
            dirty = false;
        }
    }
}
