using System;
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
        internal static byte[] Pack(OrderCard[] cards)
        {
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
                return stream.ToArray();
            }
        }

        internal static OrderCard[] Unpack(byte[] bytes)
        {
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
                    return stream.Position == stream.Length ? cards : null;
                }
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException) { return null; }
        }
    }
}
