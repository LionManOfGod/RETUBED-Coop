using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace RetubedCoop
{
    // The final JSON stays compatible with earlier builds. Only staged files
    // carry a checksum so a torn write cannot be mistaken for a saved run.
    internal sealed class TransitCheckpoint
    {
        internal readonly Guid Key;
        internal readonly string Final;
        private readonly string source;
        internal bool Staged => source != Final;

        private TransitCheckpoint(Guid key,string source)
        {
            Key = key;
            this.source = source;
            Final = source.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ? source :
                Path.Combine(Path.GetDirectoryName(source),Name(key)+".json");
        }

        private static string Name(Guid key) => key.ToString("N").ToUpperInvariant();
        private static string StageName(Guid key,byte[] bytes)
        {
            using var hash = SHA256.Create();
            return Name(key)+"."+BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","")+".json.new";
        }

        private static bool Candidate(string path) =>
            path.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".json.new",StringComparison.OrdinalIgnoreCase);

        private static bool ForKey(string path,Guid key) =>
            Path.GetFileName(path).StartsWith(Name(key)+".",StringComparison.OrdinalIgnoreCase);

        internal static TransitCheckpoint Find(string directory,Guid? expected = null)
        {
            // Guests may hold unrelated transitions from other hosts.
            var files = Directory.GetFiles(directory).Where(p => Candidate(p) &&
                (!expected.HasValue || ForKey(p,expected.Value))).ToArray();
            if (files.Length != 1) throw new InvalidDataException("Expected one matching campaign transition.");
            string name = Path.GetFileName(files[0]);
            if (!Guid.TryParseExact(name.Split('.')[0],"N",out var key) || key == Guid.Empty ||
                (name.EndsWith(".json",StringComparison.OrdinalIgnoreCase) && name.Length != 37))
                throw new InvalidDataException("Invalid campaign transition name.");
            return new TransitCheckpoint(key,files[0]);
        }

        internal static FileStream BeginStage(string directory,Guid key,byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) throw new InvalidDataException("Empty campaign checkpoint.");
            Directory.CreateDirectory(directory);
            if (key == Guid.Empty || Directory.GetFiles(directory).Any(p => ForKey(p,key)))
                throw new InvalidDataException("Overlapping campaign checkpoint.");
            string temp = Path.Combine(directory,StageName(key,bytes));
            return new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        }

        internal static TransitCheckpoint Stage(string directory,Guid key,byte[] bytes)
        {
            string temp;
            using (var stream = BeginStage(directory,key,bytes))
            {
                temp = stream.Name;
                stream.Write(bytes,0,bytes.Length);
                stream.Flush(true);
            }
            return new TransitCheckpoint(key,temp);
        }

        internal byte[] Read()
        {
            var bytes = File.ReadAllBytes(source);
            if (bytes.Length == 0) throw new InvalidDataException("Empty campaign checkpoint.");
            if (Staged && !string.Equals(Path.GetFileName(source),StageName(Key,bytes),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Incomplete or unverified staged checkpoint.");
            return bytes;
        }

        internal void Promote()
        {
            if (!Staged) return;
            if (Path.GetFileName(Find(Path.GetDirectoryName(source),Key).source) != Path.GetFileName(source))
                throw new InvalidDataException("Campaign checkpoint changed during recovery.");
            Read();
            File.Move(source,Final);
        }

        internal static void Abandon(string directory)
        {
            foreach (var file in Directory.GetFiles(directory))
                if (Candidate(file) && Guid.TryParseExact(Path.GetFileName(file).Split('.')[0],"N",out _))
                    File.Move(file,file+".abandoned");
        }
    }
}
