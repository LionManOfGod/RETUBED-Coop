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
        private long retryAt;
        internal int Count => pending.Count;

        internal RewardJournal(string slot,Func<string,Payout> decode,Func<Guid,bool,CampaignAccount> resolve,
            Action<CampaignAccount> refresh,Action<string> warn)
        {
            this.slot = slot;
            this.resolve = resolve;
            this.refresh = refresh;
            this.warn = warn;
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
            Retry(0);
        }

        internal bool Has(string receipt) => pending.Values.Any(p => p.Receipt == receipt);

        internal void Submit(Payout payout,Func<Payout,string> encode)
        {
            payout.Validate();
            if (Has(payout.Receipt)) return;
            Directory.CreateDirectory(slot);
            string path = Path.Combine(slot,"work-order.pending");
            if (File.Exists(path)) path = Path.Combine(slot,"work-order-" + Guid.NewGuid().ToString("N") + ".pending");
            byte[] bytes = Encoding.UTF8.GetBytes(encode(payout));
            using (var stream = new FileStream(path + ".new",FileMode.Create,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes,0,bytes.Length);
                stream.Flush(true);
            }
            File.Move(path + ".new",path);
            pending.Add(path,payout);
            Deliver(path,payout,true);
        }

        internal void Retry(long now)
        {
            if (now < retryAt) return;
            retryAt = now + 5000;
            if (pending.Count == 0) return;
            foreach (var entry in pending.ToArray()) Deliver(entry.Key,entry.Value,false);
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
