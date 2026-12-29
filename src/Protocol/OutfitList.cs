using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Which outfits this player wants to see. An outfit's ID comes from its pictures alone, so the same
    // pictures have the same ID on everybody. Each PC works it out from what it received: nobody can claim another's.
    internal sealed class OutfitList
    {
        internal const int Most = 500;
        internal sealed class Entry { internal bool Approved; internal string From = ""; internal long At; }
        private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        internal readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();

        internal static string Id(byte[] pictures)
        {
            using (var sum = SHA256.Create()) return string.Concat(sum.ComputeHash(pictures).Take(16).Select(b => b.ToString("x2")));
        }
        internal static bool IsId(string text) => text != null && text.Length == 32 && text.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');

        // The short form that people read.
        internal static string Code(string id)
        {
            ulong bits = Convert.ToUInt64(id.Substring(0, 10), 16);
            var text = new StringBuilder();
            for (int i = 7; i >= 0; i--)
            {
                text.Append(Letters[(int)(bits >> i * 5 & 31)]);
                if (i == 4) text.Append('-');
            }
            return text.ToString();
        }

        // An item's number carries the first bits of its outfit's ID, so every PC knows which outfit a shirt is.
        internal static int Seed(string id, int random) => unchecked((int)(First(id) << 14 | (uint)random & 0x3FFF));
        internal static bool Fits(int seed, string id) => unchecked((uint)seed) >> 14 == First(id);
        private static uint First(string id) => Convert.ToUInt32(id.Substring(0, 8), 16) >> 14;

        internal bool Approves(string id) => Entries.TryGetValue(id, out var entry) && entry.Approved;
        internal int Approved => Entries.Values.Count(e => e.Approved);

        // True when this outfit is new and got approved by itself.
        internal bool See(string id, string from, bool auto, long now)
        {
            if (!auto || Entries.ContainsKey(id)) return false;
            Set(id, true, from, now);
            return true;
        }

        internal void Set(string id, bool approved, string from, long now)
        {
            if (!Entries.TryGetValue(id, out var entry)) Entries.Add(id, entry = new Entry());
            entry.Approved = approved;
            entry.At = now;
            if (!string.IsNullOrEmpty(from)) entry.From = from.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            // The oldest approvals go first. What somebody hid stays hidden for as long as possible.
            while (Entries.Count > Most) Entries.Remove(Entries.Where(e => e.Key != id).OrderByDescending(e => e.Value.Approved).ThenBy(e => e.Value.At).First().Key);
        }

        internal void ForgetApproved() { foreach (string id in Entries.Where(e => e.Value.Approved).Select(e => e.Key).ToArray()) Entries.Remove(id); }

        internal string Write() => string.Concat(Entries.Select(e => $"{e.Key}\t{(e.Value.Approved ? 1 : 0)}\t{e.Value.At}\t{e.Value.From}\n"));
        internal void Read(string text)
        {
            Entries.Clear();
            foreach (string line in text.Split('\n'))
            {
                var part = line.TrimEnd('\r').Split('\t');
                if (part.Length == 4 && IsId(part[0]) && long.TryParse(part[2], out long at) && Entries.Count < Most)
                    Entries[part[0]] = new Entry { Approved = part[1] == "1", At = at, From = part[3] };
            }
        }
    }
}
