using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RetubedCoop
{
    // One host writer per campaign. Native object records never come from a guest.
    public sealed class CampaignAccount
    {
        private const int Magic = 0x31434352, MaxItems = 10000, MaxBytes = 32 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string path;
        private readonly Guid profile;
        private readonly List<string> stash = new List<string>();
        public IReadOnlyList<string> Stash => stash;
        public int Balance { get; private set; }
        internal Guid Owner => profile;
        internal bool Exists => File.Exists(path);
        internal bool InFolder(string directory) => string.Equals(Path.GetFullPath(path),
            Path.GetFullPath(Path.Combine(directory, profile.ToString("N") + ".account")), StringComparison.OrdinalIgnoreCase);

        public static Guid Profile(string directory)
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "player.id");
            if (!File.Exists(file))
            {
                var id = Guid.NewGuid();
                using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(id.ToByteArray(), 0, 16);
                    stream.Flush(true);
                }
                return id;
            }
            if (new FileInfo(file).Length != 16) throw new InvalidDataException("Invalid co-op identity.");
            var existing = new Guid(File.ReadAllBytes(file));
            if (existing == Guid.Empty) throw new InvalidDataException("Empty co-op identity.");
            return existing;
        }

        public CampaignAccount(string directory, Guid profile)
        {
            if (profile == Guid.Empty) throw new ArgumentException(nameof(profile));
            this.profile = profile;
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, profile.ToString("N") + ".account");
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".bak")) throw new InvalidDataException("Missing account with existing backup.");
                return;
            }
            using (var input = File.OpenRead(path))
            using (var reader = new BinaryReader(input, Utf8))
            {
                if (input.Length > MaxBytes || reader.ReadInt32() != Magic ||
                    new Guid(reader.ReadBytes(16)) != profile) throw new InvalidDataException("Wrong account format or owner.");
                Balance = reader.ReadInt32();
                int count = reader.ReadInt32();
                if (Balance < 0 || count < 0 || count > MaxItems) throw new InvalidDataException("Invalid account.");
                for (int i = 0; i < count; i++)
                {
                    int size = reader.ReadInt32();
                    if (size <= 0 || size > input.Length - input.Position) throw new InvalidDataException("Invalid stash record.");
                    stash.Add(Utf8.GetString(reader.ReadBytes(size)));
                }
                if (input.Position != input.Length) throw new InvalidDataException("Trailing account data.");
            }
        }

        // Travel writes ordinary stash records. Only this live account can redeem
        // its in-memory tokens. Reopening after a crash requires no replay.
        internal sealed class TravelRecord
        {
            internal readonly string Json;
            internal TravelRecord(string json)
            {
                if (string.IsNullOrEmpty(json)) throw new InvalidDataException("Empty travel record.");
                Json = new string(json.ToCharArray());
            }
        }

        internal TravelRecord[] StageTravel(params string[] records)
        {
            var staged = Array.ConvertAll(records, json => new TravelRecord(json));
            Save(Balance, Array.ConvertAll(staged, record => record.Json));
            return staged;
        }

        internal void FinishTravel(TravelRecord record)
        {
            int index = stash.FindIndex(json => ReferenceEquals(json,record.Json));
            if (index < 0) throw new InvalidOperationException("Missing travel record for this account.");
            Remove(index);
        }

        public void Remove(int index)
        {
            var record = stash[index];
            stash.RemoveAt(index);
            try { Save(Balance); }
            catch { stash.Insert(index, record); throw; }
        }

        public void Save(int balance, params string[] additions)
        {
            if (balance < 0 || additions.Length > MaxItems - stash.Count) throw new InvalidDataException("Account limits exceeded.");
            string pending = path + ".new";
            using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(output, Utf8))
            {
                writer.Write(Magic);
                writer.Write(profile.ToByteArray());
                writer.Write(balance);
                writer.Write(stash.Count + additions.Length);
                foreach (var record in stash) WriteRecord(writer, record);
                foreach (var record in additions) WriteRecord(writer, record);
                writer.Flush();
                output.Flush(true);
            }
            if (File.Exists(path)) File.Replace(pending, path, path + ".bak");
            else File.Move(pending, path);
            Balance = balance;
            stash.AddRange(additions);
        }

        private static void WriteRecord(BinaryWriter writer, string record)
        {
            if (string.IsNullOrEmpty(record) || writer.BaseStream.Position + 4 + Utf8.GetByteCount(record) > MaxBytes)
                throw new InvalidDataException("Invalid stash or account size.");
            byte[] bytes = Utf8.GetBytes(record);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }
}
