using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

namespace RetubedCoop
{
    // One file per co-op campaign slot. An empty list means a sold-out
    // shop, whereas a missing shop takes the game's next stock selection.
    internal sealed class CampaignStock
    {
        internal enum Restock : byte { Always, AfterLevel, SoldOut, Never }

        internal readonly struct Box
        {
            internal readonly ItemState.Offer Offer;
            internal readonly TrackedPose Shelf;
            internal readonly string Section;

            internal Box(ItemState.Offer offer,TrackedPose shelf,string section)
            {
                if (!offer.Valid || !shelf.IsValid || section == null || section.Length > 256)
                    throw new InvalidDataException("Invalid store box.");
                Offer = offer;
                Shelf = shelf;
                Section = section;
            }
        }

        private const uint Magic = 0x314B5453, PendingMagic = 0x324B5453;
        private const int MaxBytes = 4194304;
        internal bool NeedsRecovery { get; private set; }

        private readonly struct Payment
        {
            internal readonly Guid Owner;
            internal readonly bool Host;
            internal readonly int Before, After;
            internal Payment(Guid owner,byte role,int before,int after)
            {
                if (owner == Guid.Empty || role > 1 || after < 0 || before <= after)
                    throw new InvalidDataException("Invalid pending shop payment.");
                Owner = owner;
                Host = role == 1;
                Before = before;
                After = after;
            }
        }
        private readonly string path;
        private Dictionary<string,(Restock Rule,Box[] Boxes)> stores = new Dictionary<string,(Restock,Box[])>();

        internal CampaignStock(string directory)
        {
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory,"stores.bin");
            if (!File.Exists(path))
            {
                if (File.Exists(path+".bak")) throw new InvalidDataException("Missing store file with existing backup.");
                return;
            }
            var payment = Load();
            if (payment.HasValue)
            {
                NeedsRecovery = true;
                Recover(payment.Value);
            }
        }

        private Payment? Load()
        {
            using var file = File.OpenRead(path);
            using var reader = new BinaryReader(file,new UTF8Encoding(false,true));
            uint format = reader.ReadUInt32();
            if (file.Length > MaxBytes + 25 || (format != Magic && format != PendingMagic))
                throw new InvalidDataException("Invalid store file.");
            int count = reader.ReadInt32();
            if (count < 0 || count > 128) throw new InvalidDataException("Invalid store count.");
            for (int i=0;i<count;i++)
            {
                string key = reader.ReadString();
                var rule = (Restock)reader.ReadByte();
                int n = reader.ReadInt32();
                if (key.Length == 0 || key.Length > 512 || stores.ContainsKey(key) ||
                    rule <= Restock.Always || rule > Restock.Never || n < 0 || n > 512)
                    throw new InvalidDataException("Invalid store entry.");
                var boxes = new Box[n];
                for (int j=0;j<n;j++)
                {
                    var offer = new ItemState.Offer(reader.ReadUInt32(),reader.ReadInt32(),reader.ReadInt32());
                    var shelf = new TrackedPose(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),
                        reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    boxes[j] = new Box(offer,shelf,reader.ReadString());
                }
                stores.Add(key,(rule,boxes));
            }
            if (file.Position > MaxBytes || file.Length-file.Position != (format == PendingMagic ? 25 : 0))
                throw new InvalidDataException("Trailing or incomplete store data.");
            if (format == Magic) return null;
            return new Payment(new Guid(reader.ReadBytes(16)),reader.ReadByte(),reader.ReadInt32(),reader.ReadInt32());
        }

        internal CampaignStock Reopen() => new CampaignStock(Path.GetDirectoryName(path));

        internal IReadOnlyList<Box> Read(string key) => stores.TryGetValue(key,out var saved) ? saved.Boxes : null;

        internal void Save(string key,Restock rule,Box[] remaining)
        {
            RequireClean();
            var next = Updated(key,rule,remaining);
            if (next != stores) Commit(next);
        }

        private Dictionary<string,(Restock Rule,Box[] Boxes)> Updated(string key,Restock rule,Box[] remaining)
        {
            if (string.IsNullOrEmpty(key) || key.Length > 512 || rule > Restock.Never ||
                remaining == null || remaining.Length > 512) throw new InvalidDataException("Invalid store update.");
            var next = new Dictionary<string,(Restock Rule,Box[] Boxes)>(stores);
            if (rule == Restock.Always || (rule == Restock.SoldOut && remaining.Length == 0))
            {
                if (!next.Remove(key)) return stores;
            }
            else next[key] = (rule,(Box[])remaining.Clone());
            return next;
        }

        private string Folder(bool host) => Path.Combine(Path.GetDirectoryName(path),host ? "host" : "guests");

        internal void RequireClean()
        {
            if (NeedsRecovery) throw new InvalidOperationException("Reopen the co-op slot to recover checkout.");
        }

        // Publish the old shelves and debit intent together. Only the final
        // replacement can publish the sale and remove the recovery record.
        internal void Prepare(CampaignAccount account,bool host,int price)
        {
            RequireClean();
            if (account == null || !account.Exists || !account.InFolder(Folder(host)) || price <= 0 || price > account.Balance)
                throw new InvalidOperationException("Invalid campaign checkout account.");
            account.VerifyCheckout(account.Balance,debited:false);
            Commit(stores,new Payment(account.Owner,(byte)(host ? 1 : 0),account.Balance,account.Balance-price));
        }

        private void Recover(Payment payment)
        {
            var buyer = new CampaignAccount(Folder(payment.Host),payment.Owner);
            if (!buyer.Exists) throw new InvalidDataException("Missing wallet for pending checkout.");
            if (buyer.Balance == payment.After)
            {
                buyer.VerifyCheckout(payment.Before,debited:true);
                buyer.Save(payment.Before);
            }
            else if (buyer.Balance != payment.Before)
                throw new InvalidDataException("Pending checkout does not match the saved wallet.");
            Commit(stores);
        }

        internal bool Purchase(Wallets wallets,ulong buyer,bool host,int price,string key,Restock rule,Box[] remaining)
        {
            RequireClean();
            if (price < 0 || price > wallets.Balance(buyer)) return false;
            var next = Updated(key,rule,remaining);
            if (price == 0)
            {
                if (next != stores) Commit(next);
                return true;
            }
            var account = wallets.Account(buyer);
            Prepare(account,host,price);
            int before = account.Balance;
            try
            {
                return wallets.Withdraw(buyer,price,() =>
                {
                    Commit(next);
                    return true;
                });
            }
            finally
            {
                // Withdraw refunds on failure. Keep the marker if the refund
                // itself failed, so the next open can finish it safely.
                if (NeedsRecovery && account.Balance == before) Commit(stores);
            }
        }

        internal int LevelStockCount
        {
            get
            {
                int count = 0;
                foreach (var shop in stores.Values)
                    if (shop.Rule == Restock.AfterLevel) count++;
                return count;
            }
        }

        internal void CompletedLevel()
        {
            RequireClean();
            var next = new Dictionary<string,(Restock Rule,Box[] Boxes)>(stores);
            foreach (var pair in stores) if (pair.Value.Rule == Restock.AfterLevel) next.Remove(pair.Key);
            if (next.Count != stores.Count) Commit(next);
        }

        private void Commit(Dictionary<string,(Restock Rule,Box[] Boxes)> next,Payment? payment = null)
        {
            if (next.Count > 128) throw new InvalidDataException("Too many campaign shops.");
            string pending = path+".new";
            using (var file = new FileStream(pending,FileMode.Create,FileAccess.Write,FileShare.None))
            using (var writer = new BinaryWriter(file,new UTF8Encoding(false,true)))
            {
                writer.Write(payment.HasValue ? PendingMagic : Magic);
                writer.Write(next.Count);
                foreach (var entry in next)
                {
                    writer.Write(entry.Key);
                    writer.Write((byte)entry.Value.Rule);
                    writer.Write(entry.Value.Boxes.Length);
                    foreach (var box in entry.Value.Boxes)
                    {
                        if (!box.Offer.Valid || !box.Shelf.IsValid) throw new InvalidDataException("Missing product.");
                        writer.Write(box.Offer.Product);
                        writer.Write(box.Offer.Quantity);
                        writer.Write(box.Offer.Price);
                        var p = box.Shelf;
                        writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z);
                        writer.Write(p.Qx); writer.Write(p.Qy); writer.Write(p.Qz); writer.Write(p.Qw);
                        writer.Write(box.Section);
                    }
                }
                if (file.Position > MaxBytes) throw new InvalidDataException("Store file too large.");
                if (payment is Payment debit)
                {
                    writer.Write(debit.Owner.ToByteArray());
                    writer.Write((byte)(debit.Host ? 1 : 0));
                    writer.Write(debit.Before);
                    writer.Write(debit.After);
                }
                writer.Flush();
                file.Flush(true);
            }
            if (File.Exists(path)) File.Replace(pending,path,NeedsRecovery ? null : path+".bak");
            else File.Move(pending,path);
            stores = next;
            NeedsRecovery = payment.HasValue;
        }
    }
}
