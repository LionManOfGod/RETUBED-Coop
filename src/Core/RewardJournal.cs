using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RetubedCoop
{
    // Keep the JSON field names compatible with the original work-order.pending.
    internal sealed class Payout
    {
        public Guid Host { get; set; }
        public Guid[] Guests { get; set; }
        public string Receipt { get; set; }
        public int Money { get; set; }
        public int Meat { get; set; }
        public int Metal { get; set; }
        public int Mustard { get; set; }
        public int Experience { get; set; }
        public string[] Items { get; set; }

        internal void Validate()
        {
            if (Host == Guid.Empty || Guests == null || Guests.Length > PoseSession.MaxPeers ||
                Guests.Contains(Host) || Guests.Contains(Guid.Empty) || Guests.Distinct().Count() != Guests.Length ||
                string.IsNullOrEmpty(Receipt) || Encoding.UTF8.GetByteCount(Receipt) > 4096 ||
                (Money | Meat | Metal | Mustard | Experience) < 0 || Items == null || Items.Any(string.IsNullOrEmpty))
                throw new InvalidDataException("Invalid work order payout.");
        }
    }

    // A full stash or a locked account must not block another participant or
    // prevent the owner from opening the Hub to make room. Each entry keeps
    // its original recipients and serialized loot until everyone is paid.
    internal sealed class RewardJournal
    {
        private readonly string slot;
        private readonly Func<Guid,bool,CampaignAccount> resolve;
        private readonly Action<CampaignAccount> refresh;
        private readonly Action<string> warn;
        private readonly Dictionary<string,Payout> pending = new();
        // The Hub rebuilds CampaignStorage on extraction and wipe. Keep only
        // serialized work and its immutable owner snapshot across that boundary.
        internal sealed class SessionBuffer
        {
            private readonly Dictionary<string,Dictionary<string,string>> slots =
                new(StringComparer.OrdinalIgnoreCase);

            internal Dictionary<string,string> ForSlot(string directory)
            {
                string key = Path.GetFullPath(directory);
                if (!slots.TryGetValue(key,out var entries)) slots.Add(key,entries = new());
                return entries;
            }
        }

        private readonly Dictionary<string,string> unwritten;
        private readonly Func<string,Payout> decode;
        private long retryAt;
        internal int Count => pending.Count + unwritten.Count;
        internal bool HasUnsaved => unwritten.Count != 0;

        internal RewardJournal(string slot,Func<string,Payout> decode,Func<Guid,bool,CampaignAccount> resolve,
            Action<CampaignAccount> refresh,Action<string> warn,SessionBuffer buffer = null)
        {
            this.slot = slot;
            unwritten = (buffer ?? new SessionBuffer()).ForSlot(slot);
            this.resolve = resolve;
            this.refresh = refresh;
            this.warn = warn;
            this.decode = decode;
            ReadPending(slot);
            ReadPending(Path.Combine(slot,"host"));
            Retry(0);
        }

        private void ReadPending(string slot)
        {
            if (!Directory.Exists(slot)) return;
            foreach (string path in Directory.GetFiles(slot,"work-order*.pending"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (name != "work-order" && !(name.StartsWith("work-order-",StringComparison.Ordinal) &&
                    Guid.TryParseExact(name.Substring("work-order-".Length),"N",out _))) continue;
                var payout = decode(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty payout.");
                payout.Validate();
                pending.Add(path,payout);
            }
        }

        internal bool Has(string receipt) => unwritten.ContainsKey(receipt) ||
            pending.Values.Any(p => p.Receipt == receipt);

        internal void Submit(Payout payout,Func<Payout,string> encode)
        {
            payout.Validate();
            if (Has(payout.Receipt)) return;
            // Freeze the exact roll and membership before any I/O or later retry.
            unwritten.Add(payout.Receipt,encode(payout));
            Persist(payout.Receipt,true);
        }

        private static void WriteRecord(string path,byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".new";
            bool created = false;
            try
            {
                using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created = true;
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                File.Move(temp,path);
            }
            catch (Exception e) when (HostExtraction.SaveError(e))
            {
                // Never remove a pre-existing or locked temporary file.
                if (created)
                    try { File.Delete(temp); }
                    catch (Exception cleanup) when (HostExtraction.SaveError(cleanup)) { }
                throw;
            }
        }

        private void Persist(string receipt,bool initial)
        {
            string json = unwritten[receipt];
            var payout = decode(json) ?? throw new InvalidDataException("Empty payout.");
            payout.Validate();
            if (payout.Receipt != receipt) throw new InvalidDataException("Reward receipt changed during serialization.");
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            string name = "work-order-" + Guid.NewGuid().ToString("N") + ".pending";
            string path = Path.Combine(slot,"work-order.pending");
            if (File.Exists(path)) path = Path.Combine(slot,name);
            try { WriteRecord(path,bytes); }
            catch (Exception error) when (HostExtraction.SaveError(error))
            {
                path = Path.Combine(slot,"host",name);
                try { WriteRecord(path,bytes); }
                catch (Exception fallback) when (HostExtraction.SaveError(fallback))
                {
                    if (initial) warn("Reward held in memory. Keep the host open and check campaign storage. " + fallback.Message);
                    return;
                }
                if (initial) warn("Saved pending reward in the host account folder. " + error.Message);
            }
            pending.Add(path,payout);
            unwritten.Remove(receipt);
            Deliver(path,payout,true);
        }

        internal bool FlushUnsaved()
        {
            if (HasUnsaved)
                foreach (string receipt in unwritten.Keys.ToArray()) Persist(receipt,false);
            return !HasUnsaved;
        }

        internal void Retry(long now)
        {
            if (now < retryAt) return;
            retryAt = now + 5000;
            if (pending.Count != 0)
                foreach (var entry in pending.ToArray()) Deliver(entry.Key,entry.Value,false);
            FlushUnsaved();
        }

        private void Deliver(string path,Payout payout,bool initial)
        {
            bool complete = true;
            foreach (var owner in payout.Guests.Prepend(payout.Host))
            {
                CampaignAccount account;
                try
                {
                    account = resolve(owner,owner == payout.Host);
                    if (account.Owner != owner) throw new InvalidOperationException("Reward account mismatch.");
                    if (account.Paid(payout.Receipt)) continue;
                    account.Reward(payout.Receipt,payout.Money,payout.Meat,payout.Metal,payout.Mustard,
                        payout.Experience,payout.Items);
                }
                catch (Exception e) when (HostExtraction.SaveError(e) || e is OverflowException)
                {
                    if (initial) warn("Work order payment pending. " + e.Message);
                    complete = false;
                    continue;
                }
                refresh(account);
            }
            if (!complete) return;
            try { File.Delete(path); }
            catch (Exception e) when (HostExtraction.SaveError(e))
            {
                if (initial) warn("Paid work order cleanup pending. " + e.Message);
                return;
            }
            pending.Remove(path);
        }
    }
}
