using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // Before a raid against strangers: guests say which other mods they run, and the host says
    // who the strangers are and how long the search still takes.
    public sealed partial class PoseSession
    {
        private const byte MatchPacket = 99;
        private const int ReportHeader = 36, NewsHeader = 44, MostNames = 160;
        // Seconds until the raid starts for sure.
        internal readonly struct MatchNews
        {
            internal readonly int Seconds, Players;
            internal MatchNews(int seconds, int players) { Seconds = seconds; Players = players; }
        }

        // This player's own mods that a raid against strangers does not allow. Null: not checked yet.
        internal string OwnMods { get; set; }
        // Host: set while strangers may come in, and through the raid.
        internal MatchNews? Matching { get; set; }
        // Host: chosen by the host. Guest: as the host says.
        internal readonly HashSet<ulong> Newcoming = new HashSet<ulong>();
        // Guest: what the host said, and when. The first word marks this room's next raid as one against strangers.
        internal MatchNews? HeardMatch { get; private set; }
        internal long HeardMatchAt { get; private set; }
        private readonly Dictionary<ulong, string> reports = new Dictionary<ulong, string>();
        private long nextMatch;

        // Host: null until this player has said something.
        internal string ModsOf(ulong id) => reports.TryGetValue(id, out var text) ? text : null;

        private void UpdateMatch(long now)
        {
            if (LocalId == 0 || now < nextMatch || CampaignSeed.HasValue || tracks.Count == 0) return;
            nextMatch = now + 700;
            if (host != null)
            {
                // The host stopped looking.
                if (now - HeardMatchAt > 6000) { HeardMatch = null; Newcoming.Clear(); }
                if (OwnMods == null) return;
                string text = OwnMods.Length > MostNames ? OwnMods.Substring(0, MostNames) : OwnMods;
                var data = new byte[ReportHeader + text.Length];
                PosePacket.WriteHeader(data, session, room, MatchPacket, LocalId);
                PosePacket.Write(data, 32, (uint)text.Length);
                for (int i = 0; i < text.Length; i++) data[ReportHeader + i] = (byte)(text[i] < 32 || text[i] > 126 ? '?' : text[i]);
                Tell(data, data.Length, LocalId, false);
                return;
            }
            var gone = new List<ulong>();
            foreach (ulong id in reports.Keys) if (!tracks.ContainsKey(id)) gone.Add(id);
            foreach (ulong id in gone) reports.Remove(id);
            if (!(Matching is { } news)) return;
            var packet = new byte[NewsHeader + 8 * Newcoming.Count];
            PosePacket.WriteHeader(packet, session, room, MatchPacket, LocalId);
            PosePacket.Write(packet, 32, (uint)Math.Max(0, news.Seconds));
            PosePacket.Write(packet, 36, (uint)news.Players);
            PosePacket.Write(packet, 40, (uint)Newcoming.Count);
            int at = NewsHeader;
            foreach (ulong id in Newcoming)
            {
                PosePacket.Write(packet, at, (uint)id);
                PosePacket.Write(packet, at + 4, (uint)(id >> 32));
                at += 8;
            }
            Tell(packet, packet.Length, LocalId, false);
        }

        private bool ReceiveMatch(IPEndPoint source, int length, long now)
        {
            if (length < ReportHeader || CampaignSeed.HasValue || !PosePacket.ReadHeader(incoming, length, session, room, MatchPacket, length, out ulong player) || !ShirtSender(source, player)) return false;
            if (host == null)
            {
                uint count = PosePacket.Read(incoming, 32);
                if (count > MostNames || length != ReportHeader + count) return false;
                var letters = new char[count];
                for (int i = 0; i < letters.Length; i++)
                {
                    byte c = incoming[ReportHeader + i];
                    // Shown on a screen that reads markup.
                    if (c < 32 || c > 126 || c == '<' || c == '>') return false;
                    letters[i] = (char)c;
                }
                reports[player] = new string(letters);
                return true;
            }
            uint seconds = PosePacket.Read(incoming, 32), players = PosePacket.Read(incoming, 36), strangers = length < NewsHeader ? 99 : PosePacket.Read(incoming, 40);
            if (seconds > 600 || players > MaxPeers + 1 || strangers > MaxPeers || length != NewsHeader + 8 * strangers) return false;
            HeardMatch = new MatchNews((int)seconds, (int)players);
            HeardMatchAt = now;
            Newcoming.Clear();
            for (int i = 0; i < strangers; i++)
                Newcoming.Add(PosePacket.Read(incoming, NewsHeader + 8 * i) | (ulong)PosePacket.Read(incoming, NewsHeader + 8 * i + 4) << 32);
            return true;
        }

        // The host's own room is one squad. Everybody else fights for themself, and a player too many joins the smallest squad.
        internal static Dictionary<ulong, int> MatchedSquads(ulong leader, IEnumerable<ulong> others, ICollection<ulong> strangers)
        {
            var made = new Dictionary<ulong, int> { [leader] = 1 };
            var sizes = new int[MaxSquads + 1];
            sizes[1] = 1;
            var late = new List<ulong>();
            foreach (ulong id in others)
                if (strangers.Contains(id)) late.Add(id); else { made[id] = 1; sizes[1]++; }
            late.Sort();
            foreach (ulong id in late)
            {
                int best = 2;
                for (int squad = 3; squad <= MaxSquads; squad++) if (sizes[squad] < sizes[best]) best = squad;
                made[id] = best;
                sizes[best]++;
            }
            return made;
        }
    }
}
