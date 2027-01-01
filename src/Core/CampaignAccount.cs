using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RetubedCoop
{
    // One host writer per campaign. Native object records never come from a guest.
    public sealed partial class CampaignAccount
    {
        private const int Magic = 0x31434352, RewardMagic = 0x32434352, MaxItems = 10000, MaxBytes = 32 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string path;
        private readonly Guid profile;
        private readonly List<string> stash = new List<string>();
        public IReadOnlyList<string> Stash => stash;
        public int Balance { get; private set; }
        private readonly HashSet<string> receipts = new HashSet<string>(StringComparer.Ordinal);
        internal Guid RewardId { get; private set; }
        internal int Meat { get; private set; }
        internal int Metal { get; private set; }
        internal int Mustard { get; private set; }
        internal int Experience { get; private set; }
        internal Guid Owner => profile;
        internal bool Exists => File.Exists(path);
        internal bool InFolder(string directory) => string.Equals(Path.GetFullPath(path),
            Path.GetFullPath(Path.Combine(directory, profile.ToString("N") + ".account")), StringComparison.OrdinalIgnoreCase);

        public static Guid Profile(string directory) => Identity(directory,"player.id");
        internal static Guid UploadScope(string directory) => Identity(directory,"campaign.id");

        private static Guid Identity(string directory,string name)
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name);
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

        public CampaignAccount(string directory, Guid profile) : this(directory,profile,false) { }

        private CampaignAccount(string directory, Guid profile, bool backup, string held = null)
        {
            if (profile == Guid.Empty) throw new ArgumentException(nameof(profile));
            this.profile = profile;
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, profile.ToString("N") + ".account");
            if (held != null) path = held;
            else if (backup) path += ".bak";
            else RecoverDeposit();
            if (!File.Exists(path))
            {
                if (backup) throw new InvalidDataException("Missing pre-debit checkout backup.");
                if (File.Exists(path + ".bak")) throw new InvalidDataException("Missing account with existing backup.");
                return;
            }
            using (var input = File.OpenRead(path))
            using (var reader = new BinaryReader(input, Utf8))
            {
                int format = reader.ReadInt32();
                if (input.Length > MaxBytes || (format != Magic && format != RewardMagic) ||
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
                // Legacy accounts ended after the last stash record.
                if (format == Magic)
                {
                    if (input.Position != input.Length) throw new InvalidDataException("Trailing legacy account data.");
                    return;
                }
                if (input.Length - input.Position < 40) throw new InvalidDataException("Truncated work order receipts.");
                if (reader.ReadInt32() != 0x3152574F) throw new InvalidDataException("Invalid reward data.");
                RewardId = new Guid(reader.ReadBytes(16));
                if (RewardId == Guid.Empty) throw new InvalidDataException("Missing reward ledger.");
                Meat = reader.ReadInt32();
                Metal = reader.ReadInt32();
                Mustard = reader.ReadInt32();
                Experience = reader.ReadInt32();
                int paid = reader.ReadInt32();
                if ((Meat | Metal | Mustard | Experience | paid) < 0 || paid > 100000)
                    throw new InvalidDataException("Invalid reward totals.");
                for (int i = 0; i < paid; i++)
                {
                    int size = reader.ReadInt32();
                    if (size <= 0 || size > 4096 || size > input.Length - input.Position ||
                        !receipts.Add(Utf8.GetString(reader.ReadBytes(size))))
                        throw new InvalidDataException("Invalid work order receipt.");
                }
                if (input.Position != input.Length) throw new InvalidDataException("Trailing account data.");
            }
        }

        // A shop debit changes only the balance. The primary before payment
        // and the backup after payment must agree with the same account state.
        internal void VerifyCheckout(int before, bool debited)
        {
            var original = new CampaignAccount(Path.GetDirectoryName(path),profile,debited);
            if (!original.Exists || original.Balance != before || original.RewardId != RewardId ||
                original.Meat != Meat || original.Metal != Metal || original.Mustard != Mustard ||
                original.Experience != Experience || !receipts.SetEquals(original.receipts) ||
                !stash.SequenceEqual(original.stash,StringComparer.Ordinal))
                throw new InvalidDataException("Checkout conflicts with saved account state.");
        }

        // Travel writes ordinary stash records. Only this live account can redeem
        // its in-memory tokens. Reopening after a crash requires no replay.
        internal sealed class TravelRecord
        {
            internal readonly string Json;
            internal TravelRecord(string json, bool existing = false)
            {
                if (string.IsNullOrEmpty(json)) throw new InvalidDataException("Empty travel record.");
                Json = existing ? json : new string(json.ToCharArray());
            }
        }

        internal TravelRecord[] StageTravel(params string[] records)
        {
            var staged = Array.ConvertAll(records, json => new TravelRecord(json));
            Save(Balance, Array.ConvertAll(staged, record => record.Json));
            return staged;
        }

        internal int TravelIndex(TravelRecord ticket)
        {
            int index = stash.FindIndex(json => ReferenceEquals(json,ticket.Json));
            if (index < 0) throw new InvalidOperationException("Missing travel record for this account.");
            return index;
        }

        internal TravelRecord BindTravel(Guid owner,int index,string expected)
        {
            if (owner != profile || index < 0 || index >= stash.Count || stash[index] != expected)
                throw new InvalidDataException("Travel stash entry changed.");
            return new TravelRecord(stash[index],true);
        }

        internal void FinishTravel(TravelRecord record)
        {
            Remove(TravelIndex(record));
        }

        public void Remove(int index)
        {
            var record = stash[index];
            stash.RemoveAt(index);
            try { Save(Balance); }
            catch { stash.Insert(index, record); throw; }
        }

        internal bool Paid(string key) => receipts.Contains(key);

        internal void Reward(string key, int money, int meat, int metal, int mustard, int xp, string[] additions)
        {
            if (Paid(key)) return;
            if (string.IsNullOrEmpty(key) || Utf8.GetByteCount(key) > 4096 || receipts.Count >= 100000 ||
                (money | meat | metal | mustard | xp) < 0) throw new InvalidDataException("Invalid work order reward.");
            var before = (Meat, Metal, Mustard, Experience, RewardId);
            if (RewardId == Guid.Empty) RewardId = Guid.NewGuid();
            receipts.Add(key);
            try
            {
                checked
                {
                    Meat += meat;
                    Metal += metal;
                    Mustard += mustard;
                    Experience += xp;
                    Save(Balance + money, additions);
                }
            }
            catch
            {
                (Meat, Metal, Mustard, Experience, RewardId) = before;
                receipts.Remove(key);
                throw;
            }
        }

        internal FileStream LockDepositTrial() =>
            new FileStream(path+".new",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);

        // A failed checkout can leave a debit that only a fresh slot open
        // can reconcile. Keep this binding read-only even after another
        // instance recovers the files: its cached balance is no longer current.
        internal bool CheckoutBlocked { get; private set; }
        internal void BlockCheckout() => CheckoutBlocked = true;
        private void RequireSettledCheckout()
        {
            if (CheckoutBlocked) throw new IOException("Reopen the co-op slot to settle a purchase.");
        }

        public void Save(int balance, params string[] additions)
        {
            RequireSettledCheckout();
            if (TradePending(path)) throw new IOException("Reopen the campaign slot to settle a trade.");
            RecoverDeposit();
            string pending = path + ".new";
            WriteAccount(pending,balance,additions);
            ReplaceAccount(pending,path);
            Balance = balance;
            stash.AddRange(additions);
        }

        private static void ReplaceAccount(string pending,string path)
        {
            if (File.Exists(path)) File.Replace(pending, path, path + ".bak");
            else File.Move(pending, path);
        }

        private void WriteAccount(string pending,int balance,string[] additions)
        {
            if (balance < 0 || additions.Length > MaxItems - stash.Count) throw new InvalidDataException("Account limits exceeded.");
            using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(output, Utf8))
            {
                writer.Write(receipts.Count == 0 ? Magic : RewardMagic);
                writer.Write(profile.ToByteArray());
                writer.Write(balance);
                writer.Write(stash.Count + additions.Length);
                foreach (var record in stash) WriteRecord(writer, record);
                foreach (var record in additions) WriteRecord(writer, record);
                if (receipts.Count > 0)
                {
                    writer.Write(0x3152574F);
                    writer.Write(RewardId.ToByteArray());
                    writer.Write(Meat);
                    writer.Write(Metal);
                    writer.Write(Mustard);
                    writer.Write(Experience);
                    writer.Write(receipts.Count);
                    foreach (var receipt in receipts) WriteRecord(writer, receipt);
                }
                writer.Flush();
                output.Flush(true);
            }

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
