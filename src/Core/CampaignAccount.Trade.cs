using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class CampaignAccount
    {
        private const string PendingTrade = "trade.pending";
        private const uint TradeFormat = 0x31445254; // TRD1

        private static bool TradePending(string file)
        {
            var directory = Directory.GetParent(file);
            return directory?.Parent != null && (directory.Name == "host" || directory.Name == "guests") &&
                File.Exists(Path.Combine(directory.Parent.FullName,PendingTrade));
        }

        // Only identifiers and fingerprints enter the decision record. Derive
        // both paths from the current slot, never from serialized paths.
        private static byte[] Fingerprint(string file)
        {
            if (!File.Exists(file)) return new byte[32];
            using var stream = File.OpenRead(file);
            using var hash = SHA256.Create();
            return hash.ComputeHash(stream);
        }

        private void Describe(BinaryWriter writer,string slot)
        {
            bool host = InFolder(Path.Combine(slot,"host"));
            if (!host && !InFolder(Path.Combine(slot,"guests"))) throw new InvalidDataException("Trade outside slot.");
            var saved = new CampaignAccount(Path.GetDirectoryName(path),profile);
            if (saved.Balance != Balance || saved.RewardId != RewardId ||
                saved.Meat != Meat || saved.Metal != Metal || saved.Mustard != Mustard ||
                saved.Experience != Experience || !receipts.SetEquals(saved.receipts) ||
                !stash.SequenceEqual(saved.stash,StringComparer.Ordinal))
                throw new InvalidDataException("Trade account changed on disk.");
            writer.Write((byte)(host ? 1 : 0));
            writer.Write(profile.ToByteArray());
            writer.Write(Fingerprint(path));
            writer.Write(Fingerprint(path+".trade"));
        }

        internal static void RecoverTrade(string slot,Action<int> checkpoint = null)
        {
            string marker = Path.Combine(slot,PendingTrade);
            if (!File.Exists(marker)) return;
            var targets = new string[2];
            var pending = new bool[2];
            Guid first = Guid.Empty;
            using (var file = File.OpenRead(marker))
            using (var reader = new BinaryReader(file))
            {
                if (file.Length != 166 || reader.ReadUInt32() != TradeFormat)
                    throw new InvalidDataException("Malformed pending trade.");
                for (int i = 0; i < 2; i++)
                {
                    byte role = reader.ReadByte();
                    var owner = new Guid(reader.ReadBytes(16));
                    if (role > 1 || owner == Guid.Empty || owner == first)
                        throw new InvalidDataException("Invalid trade participants.");
                    first = owner;
                    string target = targets[i] = Path.Combine(slot,role == 1 ? "host" : "guests",owner.ToString("N")+".account");
                    if (File.Exists(target + ".deposit"))
                        throw new InvalidDataException("Conflicting trade and deposit decisions.");
                    var before = reader.ReadBytes(32);
                    var after = reader.ReadBytes(32);
                    var current = Fingerprint(target);
                    if (after.All(b => b == 0) || before.SequenceEqual(after))
                        throw new InvalidDataException("Missing trade update.");
                    if (current.SequenceEqual(after)) continue;
                    if (!current.SequenceEqual(before) || !Fingerprint(target+".trade").SequenceEqual(after))
                        throw new InvalidDataException("Pending trade conflicts with account data.");
                    pending[i] = true;
                }
            }
            // Check both sides first. Already-installed records are left alone.
            for (int i = 0; i < 2; i++)
            {
                if (pending[i]) ReplaceAccount(targets[i]+".trade",targets[i]);
                checkpoint?.Invoke(i+1);
            }
            File.Delete(marker);
        }

        // Match WriteAccount's fixed header and optional reward ledger. A full
        // buyer must decline before either participant stages a replacement.
        private bool FitsTrade(string record)
        {
            if (stash.Count >= MaxItems) return false;
            long bytes = 28L + 4 + Utf8.GetByteCount(record);
            foreach (var item in stash) bytes += 4L + Utf8.GetByteCount(item);
            if (receipts.Count != 0)
            {
                bytes += 40;
                foreach (var key in receipts) bytes += 4L + Utf8.GetByteCount(key);
            }
            return bytes <= MaxBytes;
        }

        internal static bool Trade(string slot,Wallets wallets,ulong seller,ulong buyer,int index,
            string listed,int price, Action<int> checkpoint = null)
        {
            var from = wallets.Account(seller);
            var to = wallets.Account(buyer);
            if (from == null || to == null || from.CheckoutBlocked || to.CheckoutBlocked || from.Owner == to.Owner || index < 0 ||
                index >= from.stash.Count || !ReferenceEquals(listed,from.stash[index]) ||
                price < 0 || price > wallets.Balance(buyer) || from.Balance > int.MaxValue-price ||
                !from.Exists || !to.FitsTrade(listed)) return false;
            string marker = Path.Combine(slot,PendingTrade);
            if (File.Exists(marker)) throw new IOException("Unfinished trade in this slot.");
            bool InSlot(CampaignAccount account) => account.InFolder(Path.Combine(slot,"host")) ||
                account.InFolder(Path.Combine(slot,"guests"));
            if (!InSlot(from) || !InSlot(to) ||
                (from.InFolder(Path.Combine(slot,"host")) && to.InFolder(Path.Combine(slot,"host")))) return false;
            try
            {
                from.stash.RemoveAt(index);
                try { from.WriteAccount(from.path+".trade",from.Balance+price,Array.Empty<string>()); }
                finally { from.stash.Insert(index,listed); }
                to.WriteAccount(to.path+".trade",to.Balance-price,new[] { listed });
                using (var file = new FileStream(marker+".new",FileMode.Create,FileAccess.Write,FileShare.None))
                using (var writer = new BinaryWriter(file))
                {
                    writer.Write(TradeFormat);
                    from.Describe(writer,slot);
                    to.Describe(writer,slot);
                    writer.Flush();
                    file.Flush(true);
                }
                File.Move(marker+".new",marker);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // No decision was published. Both live accounts are unchanged.
                return false;
            }

            checkpoint?.Invoke(0);
            RecoverTrade(slot,checkpoint);
            from.stash.RemoveAt(index);
            from.Balance += price;
            to.stash.Add(listed);
            to.Balance -= price;
            wallets.Refresh(seller);
            wallets.Refresh(buyer);
            return true;
        }
    }
}
