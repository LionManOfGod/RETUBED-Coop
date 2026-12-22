using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RetubedCoop
{
    internal sealed class ProceduralOffer
    {
        internal string Template, Token;
        internal int Id;
        internal Step[] Steps;

        internal struct Step
        {
            internal int Count, Constraint, Reset;
        }
    }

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
        // Top two bits of the story count. Zero leaves scene visibility unspecified.
        private const int CannedHidden = 0x4000, CannedVisible = 0x8000, VisibilityMask = CannedHidden | CannedVisible;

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

        private static bool ValidToken(string token) =>
            token != null && token.Length == 32 && Guid.TryParseExact(token,"N",out var guid) &&
            guid != Guid.Empty && guid.ToString("N") == token;

        private static bool WriteProcedural(BinaryWriter writer, Dictionary<string,ProceduralOffer> offers)
        {
            if (offers != null && offers.Count > MaxOffers) return false;
            writer.Write((ushort)(offers?.Count ?? 0));
            if (offers == null || offers.Count == 0) return true;
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>(offers.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string npc in names)
            {
                var offer = offers[npc];
                if (offer == null || offer.Id < 1 || offer.Id > 9999 ||
                    offer.Steps == null || offer.Steps.Length < 1 || offer.Steps.Length > 128 ||
                    !ValidToken(offer.Token) || !tokens.Add(offer.Token) ||
                    !WriteReference(writer,npc) || !WriteReference(writer,offer.Template) ||
                    !WriteReference(writer,offer.Token)) return false;
                writer.Write((ushort)offer.Id);
                writer.Write((byte)offer.Steps.Length);
                foreach (var step in offer.Steps)
                {
                    // 65535 is reserved for an absent constraint or reset group.
                    if (step.Count < -1 || step.Constraint < -1 || step.Constraint >= ushort.MaxValue ||
                        step.Reset < -1 || step.Reset >= ushort.MaxValue) return false;
                    writer.Write(step.Count);
                    writer.Write(unchecked((ushort)step.Constraint));
                    writer.Write(unchecked((ushort)step.Reset));
                }
            }
            return true;
        }

        private static Dictionary<string,ProceduralOffer> ReadProcedural(BinaryReader reader)
        {
            int Group()
            {
                int index = reader.ReadUInt16();
                return index == ushort.MaxValue ? -1 : index;
            }
            int count = reader.ReadUInt16();
            if (count > MaxOffers) return null;
            var decoded = new Dictionary<string,ProceduralOffer>(count,StringComparer.Ordinal);
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            for (int i=0;i<count;i++)
            {
                string npc = ReadReference(reader), template = ReadReference(reader), token = ReadReference(reader);
                if (npc == null || template == null || decoded.ContainsKey(npc) ||
                    !ValidToken(token) || !tokens.Add(token)) return null;
                int id = reader.ReadUInt16(), steps = reader.ReadByte();
                if (id < 1 || id > 9999 || steps < 1 || steps > 128) return null;
                var offer = new ProceduralOffer {
                    Template=template, Token=token, Id=id, Steps=new ProceduralOffer.Step[steps]
                };
                for (int j=0;j<steps;j++)
                {
                    int amount = reader.ReadInt32();
                    if (amount < -1) return null;
                    offer.Steps[j] = new ProceduralOffer.Step {
                        Count=amount, Constraint=Group(), Reset=Group()
                    };
                }
                decoded.Add(npc,offer);
            }
            return decoded;
        }

        internal static byte[] Pack(OrderCard[] cards, Dictionary<string,string> offers = null,
            Dictionary<string,ProceduralOffer> procedural = null, bool? cannedMeatVisible = null, uint? shopMask = null)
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
                int visibility = !cannedMeatVisible.HasValue ? 0 : cannedMeatVisible.Value ? CannedVisible : CannedHidden;
                if (shopMask.HasValue)
                {
                    if ((shopMask.Value & ~30u) != 0) return null;
                    visibility |= (int)((shopMask.Value | 1u) << 8);
                }
                writer.Write((ushort)((offers?.Count ?? 0) | visibility));
                if (offers != null)
                {
                    // Stable bytes keep identical boards on the same page revision.
                    var names = new List<string>(offers.Keys);
                    names.Sort(StringComparer.Ordinal);
                    foreach (string npc in names)
                        if (!WriteReference(writer,npc) || !WriteReference(writer,offers[npc])) return null;
                }
                return WriteProcedural(writer,procedural) ? stream.ToArray() : null;
            }
        }

        internal static OrderCard[] Unpack(byte[] bytes) => Unpack(bytes,out _);

        internal static OrderCard[] Unpack(byte[] bytes,out Dictionary<string,string> offers) =>
            Unpack(bytes,out offers,out _);

        internal static OrderCard[] Unpack(byte[] bytes,out Dictionary<string,string> offers,
            out Dictionary<string,ProceduralOffer> procedural) => Unpack(bytes,out offers,out procedural,out _);

        internal static OrderCard[] Unpack(byte[] bytes,out Dictionary<string,string> offers,
            out Dictionary<string,ProceduralOffer> procedural,out bool? cannedMeatVisible) =>
            Unpack(bytes,out offers,out procedural,out cannedMeatVisible,out _);

        internal static OrderCard[] Unpack(byte[] bytes,out Dictionary<string,string> offers,
            out Dictionary<string,ProceduralOffer> procedural,out bool? cannedMeatVisible,out uint? shopMask)
        {
            shopMask = null;
            offers = null;
            procedural = null;
            cannedMeatVisible = null;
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
                    int header = reader.ReadUInt16();
                    int visibility = header & VisibilityMask;
                    int shops = (header >> 8) & 31;
                    if (shops != 0 && (shops & 1) == 0) return null;
                    int offerCount = header & ~(VisibilityMask | 0x1f00);
                    if (visibility == VisibilityMask || offerCount > MaxOffers) return null;
                    var decoded = new Dictionary<string,string>(offerCount,StringComparer.Ordinal);
                    for (int i=0;i<offerCount;i++)
                    {
                        string npc = ReadReference(reader);
                        string story = ReadReference(reader);
                        if (npc == null || story == null || decoded.ContainsKey(npc)) return null;
                        decoded.Add(npc,story);
                    }
                    var generated = ReadProcedural(reader);
                    if (generated == null || stream.Position != stream.Length) return null;
                    offers = decoded;
                    procedural = generated;
                    if (shops != 0) shopMask = (uint)(shops & 30);
                    if (visibility != 0) cannedMeatVisible = visibility == CannedVisible;
                    return cards;
                }
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException) { return null; }
        }
    }
}
