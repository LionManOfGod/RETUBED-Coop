using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // Before a raid against strangers: guests say which other mods they run, and the host says
    // who the strangers are and how long the search still takes.
    public sealed partial class PoseSession
    {
        private const byte MatchPacket = 99, MovePacket = 100;
        private const int ReportHeader = 48, NewsHeader = 44, NewsEntry = 12, MostNames = 160, MoveHeader = 56, MostLobby = 64;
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

        // Friends who came together from another room have the same mark, and say how many they are.
        internal (ulong Mark, int Size) OwnParty { get; set; } = (0, 1);
        private readonly Dictionary<ulong, (ulong Mark, int Size)> parties = new Dictionary<ulong, (ulong, int)>();
        internal (ulong Mark, int Size) PartyOf(ulong id) => parties.TryGetValue(id, out var party) && party.Mark != 0 ? party : (id, 1);
        // Guest: which of the newcomers belong together, this player included.
        private readonly Dictionary<ulong, int> groups = new Dictionary<ulong, int>();
        internal bool CameWith(ulong id) => id != LocalId && groups.TryGetValue(id, out int theirs) && groups.TryGetValue(LocalId, out int own) && theirs == own;

        // Host: null until this player has said something.
        internal string ModsOf(ulong id) => reports.TryGetValue(id, out var text) ? text : null;

        // A whole group goes to another room for one raid, and meets again in a new room with this code.
        internal sealed class Move
        {
            internal string Lobby;
            internal ulong Mark;
            internal int Size;
            internal uint Lookup, Selector;
        }
        // Host: told until everybody has left. Guest: as the host said.
        internal Move Moving { get; set; }
        private long nextMove;

        private void TellMove(long now)
        {
            if (host != null || Moving == null || now < nextMove || Moving.Lobby.Length > MostLobby) return;
            nextMove = now + 200;
            var data = new byte[MoveHeader + Moving.Lobby.Length];
            PosePacket.WriteHeader(data, session, room, MovePacket, LocalId);
            PosePacket.Write(data, 32, (uint)Moving.Mark);
            PosePacket.Write(data, 36, (uint)(Moving.Mark >> 32));
            PosePacket.Write(data, 40, (uint)Moving.Size);
            PosePacket.Write(data, 44, Moving.Lookup);
            PosePacket.Write(data, 48, Moving.Selector);
            PosePacket.Write(data, 52, (uint)Moving.Lobby.Length);
            for (int i = 0; i < Moving.Lobby.Length; i++) data[MoveHeader + i] = (byte)Moving.Lobby[i];
            Tell(data, data.Length, LocalId, false);
        }

        private bool ReceiveMove(IPEndPoint source, int length)
        {
            if (host == null || length <= MoveHeader || length > MoveHeader + MostLobby || CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, MovePacket, length, out ulong player) || !ShirtSender(source, player)) return false;
            var move = new Move
            {
                Mark = PosePacket.Read(incoming, 32) | (ulong)PosePacket.Read(incoming, 36) << 32, Size = (int)Math.Min(99, PosePacket.Read(incoming, 40)),
                Lookup = PosePacket.Read(incoming, 44), Selector = PosePacket.Read(incoming, 48)
            };
            if (PosePacket.Read(incoming, 52) != length - MoveHeader || move.Mark == 0 || move.Size < 2 || move.Size > MaxPeers ||
                move.Lookup < 1000000 || move.Lookup > 9999999 || move.Selector < 10000 || move.Selector > 99999) return false;
            var letters = new char[length - MoveHeader];
            for (int i = 0; i < letters.Length; i++)
            {
                letters[i] = (char)incoming[MoveHeader + i];
                if (letters[i] >= 128 || !char.IsLetterOrDigit(letters[i]) && letters[i] != '-' && letters[i] != '_') return false;
            }
            move.Lobby = new string(letters);
            Moving = move;
            return true;
        }

        private void UpdateMatch(long now)
        {
            TellMove(now);
            if (LocalId == 0 || now < nextMatch || CampaignSeed.HasValue || tracks.Count == 0) return;
            nextMatch = now + 700;
            if (host != null)
            {
                // The host stopped looking.
                if (now - HeardMatchAt > 6000) { HeardMatch = null; Newcoming.Clear(); groups.Clear(); }
                if (OwnMods == null) return;
                string text = OwnMods.Length > MostNames ? OwnMods.Substring(0, MostNames) : OwnMods;
                var data = new byte[ReportHeader + text.Length];
                PosePacket.WriteHeader(data, session, room, MatchPacket, LocalId);
                PosePacket.Write(data, 32, (uint)text.Length);
                PosePacket.Write(data, 36, (uint)OwnParty.Size);
                PosePacket.Write(data, 40, (uint)OwnParty.Mark);
                PosePacket.Write(data, 44, (uint)(OwnParty.Mark >> 32));
                for (int i = 0; i < text.Length; i++) data[ReportHeader + i] = (byte)(text[i] < 32 || text[i] > 126 ? '?' : text[i]);
                Tell(data, data.Length, LocalId, false);
                return;
            }
            var gone = new List<ulong>();
            foreach (ulong id in reports.Keys) if (!tracks.ContainsKey(id)) gone.Add(id);
            foreach (ulong id in gone) { reports.Remove(id); parties.Remove(id); }
            if (!(Matching is { } news)) return;
            var packet = new byte[NewsHeader + NewsEntry * Newcoming.Count];
            PosePacket.WriteHeader(packet, session, room, MatchPacket, LocalId);
            PosePacket.Write(packet, 32, (uint)Math.Max(0, news.Seconds));
            PosePacket.Write(packet, 36, (uint)news.Players);
            PosePacket.Write(packet, 40, (uint)Newcoming.Count);
            int at = NewsHeader;
            var marks = new List<ulong>();
            foreach (ulong id in Newcoming)
            {
                PosePacket.Write(packet, at, (uint)id);
                PosePacket.Write(packet, at + 4, (uint)(id >> 32));
                ulong mark = PartyOf(id).Mark;
                if (!marks.Contains(mark)) marks.Add(mark);
                PosePacket.Write(packet, at + 8, (uint)marks.IndexOf(mark));
                at += NewsEntry;
            }
            Tell(packet, packet.Length, LocalId, false);
        }

        private bool ReceiveMatch(IPEndPoint source, int length, long now)
        {
            if (length < NewsHeader || CampaignSeed.HasValue || !PosePacket.ReadHeader(incoming, length, session, room, MatchPacket, length, out ulong player) || !ShirtSender(source, player)) return false;
            if (host == null)
            {
                uint count = PosePacket.Read(incoming, 32), size = PosePacket.Read(incoming, 36);
                if (count > MostNames || length != ReportHeader + count || size < 1 || size > MaxPeers) return false;
                var letters = new char[count];
                for (int i = 0; i < letters.Length; i++)
                {
                    byte c = incoming[ReportHeader + i];
                    // Shown on a screen that reads markup.
                    if (c < 32 || c > 126 || c == '<' || c == '>') return false;
                    letters[i] = (char)c;
                }
                reports[player] = new string(letters);
                parties[player] = (PosePacket.Read(incoming, 40) | (ulong)PosePacket.Read(incoming, 44) << 32, (int)size);
                return true;
            }
            uint seconds = PosePacket.Read(incoming, 32), players = PosePacket.Read(incoming, 36), strangers = PosePacket.Read(incoming, 40);
            if (seconds > 600 || players > MaxPeers + 1 || strangers > MaxPeers || length != NewsHeader + NewsEntry * strangers) return false;
            HeardMatch = new MatchNews((int)seconds, (int)players);
            HeardMatchAt = now;
            Newcoming.Clear();
            groups.Clear();
            for (int i = 0; i < strangers; i++)
            {
                int at = NewsHeader + NewsEntry * i;
                ulong id = PosePacket.Read(incoming, at) | (ulong)PosePacket.Read(incoming, at + 4) << 32;
                Newcoming.Add(id);
                groups[id] = (int)PosePacket.Read(incoming, at + 8);
            }
            return true;
        }

        // The host's own room is one squad, and so is each group that came together. A group too many joins the smallest squad.
        internal static Dictionary<ulong, int> MatchedSquads(ulong leader, IEnumerable<ulong> others, ICollection<ulong> strangers, Func<ulong, ulong> mark)
        {
            var made = new Dictionary<ulong, int> { [leader] = 1 };
            var sizes = new int[MaxSquads + 1];
            sizes[1] = 1;
            var late = new List<ulong>();
            foreach (ulong id in others)
                if (strangers.Contains(id)) late.Add(id); else { made[id] = 1; sizes[1]++; }
            late.Sort();
            var squadOf = new Dictionary<ulong, int>();
            foreach (ulong id in late)
            {
                if (!squadOf.TryGetValue(mark(id), out int best))
                {
                    best = 2;
                    for (int squad = 3; squad <= MaxSquads; squad++) if (sizes[squad] < sizes[best]) best = squad;
                    squadOf[mark(id)] = best;
                }
                made[id] = best;
                sizes[best]++;
            }
            return made;
        }
    }
}
