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

        private const uint Magic = 0x314B5453;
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
            using var file = File.OpenRead(path);
            using var reader = new BinaryReader(file,new UTF8Encoding(false,true));
            if (file.Length > 4194304 || reader.ReadUInt32() != Magic) throw new InvalidDataException("Invalid store file.");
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
            if (file.Position != file.Length) throw new InvalidDataException("Trailing store data.");
        }

        internal CampaignStock Reopen() => new CampaignStock(Path.GetDirectoryName(path));

        internal IReadOnlyList<Box> Read(string key) => stores.TryGetValue(key,out var saved) ? saved.Boxes : null;

        internal void Save(string key,Restock rule,Box[] remaining)
        {
            if (string.IsNullOrEmpty(key) || key.Length > 512 || rule > Restock.Never ||
                remaining == null || remaining.Length > 512) throw new InvalidDataException("Invalid store update.");
            var next = new Dictionary<string,(Restock Rule,Box[] Boxes)>(stores);
            if (rule == Restock.Always || (rule == Restock.SoldOut && remaining.Length == 0))
            {
                if (!next.Remove(key)) return;
            }
            else next[key] = (rule,(Box[])remaining.Clone());
            Commit(next);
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
            var next = new Dictionary<string,(Restock Rule,Box[] Boxes)>(stores);
            foreach (var pair in stores) if (pair.Value.Rule == Restock.AfterLevel) next.Remove(pair.Key);
            if (next.Count != stores.Count) Commit(next);
        }

        private void Commit(Dictionary<string,(Restock Rule,Box[] Boxes)> next)
        {
            if (next.Count > 128) throw new InvalidDataException("Too many campaign shops.");
            string pending = path+".new";
            using (var file = new FileStream(pending,FileMode.Create,FileAccess.Write,FileShare.None))
            using (var writer = new BinaryWriter(file,new UTF8Encoding(false,true)))
            {
                writer.Write(Magic);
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
                writer.Flush();
                if (file.Length > 4194304) throw new InvalidDataException("Store file too large.");
                file.Flush(true);
            }
            if (File.Exists(path)) File.Replace(pending,path,path+".bak");
            else File.Move(pending,path);
            stores = next;
        }
    }
}
