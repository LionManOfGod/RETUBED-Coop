using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RetubedCoop
{
    internal sealed class OrderCard
    {
        internal string Id, Title, Description, Reward, Owner;
        internal bool Procedural, Unlocked, Completed;
        internal Step[] Steps;
        internal struct Step
        {
            internal string Title, Help;
            internal bool Unlocked, Completed, Counter;
            internal int Current, Target;
        }

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private const int MaxOffers = 64, MaxReferenceBytes = 192;

        // References are identifiers, not rich text. Preserve their exact bytes.
        private static bool ValidReference(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > MaxReferenceBytes) return false;
            foreach (char c in value) if (char.IsControl(c)) return false;
            return true;
        }

        private static bool WriteReference(BinaryWriter writer,string value)
        {
            if (!ValidReference(value)) return false;
            byte[] data;
            try { data = Utf8.GetBytes(value); }
            catch (EncoderFallbackException) { return false; }
            if (data.Length > MaxReferenceBytes) return false;
            writer.Write((byte)data.Length);
            writer.Write(data);
            return true;
        }

        private static string ReadReference(BinaryReader reader)
        {
            int size = reader.ReadByte();
            if (size == 0 || size > MaxReferenceBytes) return null;
            var data = reader.ReadBytes(size);
            if (data.Length != size) return null;
            string value = Utf8.GetString(data);
            return ValidReference(value) ? value : null;
        }

        internal static byte[] Pack(OrderCard[] cards, Dictionary<string,string> offers = null)
        {
            if (offers != null && offers.Count > MaxOffers) return null;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Utf8))
            {
                writer.Write(checked((ushort)cards.Length));
                foreach (var card in cards)
                {
                    writer.Write(card.Id ?? "");
                    writer.Write(card.Title ?? "");
                    writer.Write(card.Description ?? "");
                    writer.Write(card.Reward ?? "");
                    writer.Write(card.Owner ?? "");
                    writer.Write(card.Procedural);
                    writer.Write(card.Unlocked);
                    writer.Write(card.Completed);
                    writer.Write(checked((ushort)card.Steps.Length));
                    foreach (var step in card.Steps)
                    {
                        writer.Write(step.Title ?? "");
                        writer.Write(step.Help ?? "");
                        writer.Write(step.Unlocked);
                        writer.Write(step.Completed);
                        writer.Write(step.Counter);
                        writer.Write(step.Current);
                        writer.Write(step.Target);
                    }
                }
                writer.Write((ushort)(offers?.Count ?? 0));
                if (offers != null)
                {
                    // Stable bytes keep identical boards on the same page revision.
                    var names = new List<string>(offers.Keys);
                    names.Sort(StringComparer.Ordinal);
                    foreach (string npc in names)
                        if (!WriteReference(writer,npc) || !WriteReference(writer,offers[npc])) return null;
                }
                return stream.ToArray();
            }
        }

        internal static OrderCard[] Unpack(byte[] bytes) => Unpack(bytes,out _);

        internal static OrderCard[] Unpack(byte[] bytes,out Dictionary<string,string> offers)
        {
            offers = null;
            if (bytes == null || bytes.Length > PoseSession.MaxOrderBytes) return null;
            try
            {
                using (var stream = new MemoryStream(bytes))
                using (var reader = new BinaryReader(stream, Utf8))
                {
                    string Text() => reader.ReadString().Replace('<', '＜').Replace('>', '＞');
                    int count = reader.ReadUInt16();
                    if (count > 512) return null;
                    var cards = new OrderCard[count];
                    for (int i = 0; i < count; i++)
                    {
                        var card = cards[i] = new OrderCard {
                            Id = Text(), Title = Text(), Description = Text(), Reward = Text(), Owner = Text(),
                            Procedural = reader.ReadBoolean(), Unlocked = reader.ReadBoolean(), Completed = reader.ReadBoolean()
                        };
                        int n = reader.ReadUInt16();
                        if (n > 512) return null;
                        card.Steps = new Step[n];
                        for (int j = 0; j < n; j++)
                            card.Steps[j] = new Step { Title = Text(), Help = Text(),
                                Unlocked = reader.ReadBoolean(), Completed = reader.ReadBoolean(), Counter = reader.ReadBoolean(),
                                Current = reader.ReadInt32(), Target = reader.ReadInt32() };
                    }
                    int offerCount = reader.ReadUInt16();
                    if (offerCount > MaxOffers) return null;
                    var decoded = new Dictionary<string,string>(offerCount,StringComparer.Ordinal);
                    for (int i=0;i<offerCount;i++)
                    {
                        string npc = ReadReference(reader);
                        string story = ReadReference(reader);
                        if (npc == null || story == null || decoded.ContainsKey(npc)) return null;
                        decoded.Add(npc,story);
                    }
                    if (stream.Position != stream.Length) return null;
                    offers = decoded;
                    return cards;
                }
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException) { return null; }
        }
    }
}
