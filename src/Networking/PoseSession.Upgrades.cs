using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int MaxUpgrades = 64;
        // Guest: the best level anybody in the room has of each base upgrade, by the content ID of its flag.
        internal IReadOnlyDictionary<uint,int> Upgrades { get; private set; }
        internal event Action UpgradesChanged;
        private uint upgradeSequence = (uint)Environment.TickCount;

        internal bool PublishUpgrades(IReadOnlyCollection<KeyValuePair<uint,int>> levels)
        {
            if (host != null || LocalId == 0 || levels.Count == 0 || levels.Count > MaxUpgrades || levels.Any(l => l.Key == 0 || l.Value < 0 || l.Value > 255)) return false;
            var data = new byte[40+levels.Count*8];
            PosePacket.WriteHeader(data,session,room,80,LocalId);
            PosePacket.Write(data,32,++upgradeSequence);
            PosePacket.Write(data,36,(uint)levels.Count);
            int at = 40;
            foreach (var level in levels)
            {
                PosePacket.Write(data,at,level.Key);
                PosePacket.Write(data,at+4,(uint)level.Value);
                at += 8;
            }
            Tell(data,data.Length,0,false);
            return true;
        }

        private const byte LevelsPacket = 94;
        private const int LevelsHeader = 48;
        private const long LevelsKeptMs = 90000;
        private sealed class Levels
        {
            internal Dictionary<uint,int> Of;
            internal uint Sequence;
            internal long Seen;
        }
        private readonly Dictionary<ulong,Levels> levels = new Dictionary<ulong,Levels>();
        private KeyValuePair<uint,int>[] ownLevels;
        private uint levelSequence = (uint)Environment.TickCount;
        private long nextLevels;
        // Somebody's own levels changed, or a player with levels left.
        internal event Action LevelsChanged;

        // What this player owns. Everybody hears it, so everybody can look at it.
        internal bool SetLevels(IReadOnlyCollection<KeyValuePair<uint,int>> own)
        {
            if (own.Count == 0 || own.Count > MaxUpgrades || own.Any(l => l.Key == 0 || l.Value < 0 || l.Value > 255)) return false;
            ownLevels = own.ToArray();
            nextLevels = 0;
            return true;
        }

        internal IReadOnlyDictionary<uint,int> LevelsOf(ulong id) => levels.TryGetValue(id,out var entry) ? entry.Of : null;

        // The best level among the other players.
        internal int BestLevel(uint id)
        {
            int best = 0;
            foreach (var entry in levels.Values) if (entry.Of.TryGetValue(id,out int level) && level > best) best = level;
            return best;
        }

        // The best level in this player's squad. Who is out of the raid still counts.
        internal int SquadLevel(uint id, ulong player)
        {
            int best = 0;
            foreach (var entry in levels)
                if (SameSquad(entry.Key,player) && entry.Value.Of.TryGetValue(id,out int level) && level > best) best = level;
            return best;
        }

        internal bool AnyLevel(uint id, int value) => levels.Values.Any(entry => entry.Of.TryGetValue(id,out int level) && level == value);

        private void UpdateLevels(long now)
        {
            if (LocalId == 0 || now < nextLevels) return;
            nextLevels = now + 1000;
            // A player who is loading a level goes quiet for a while and keeps their levels.
            var gone = new List<ulong>();
            foreach (var entry in levels)
                if (tracks.ContainsKey(entry.Key)) entry.Value.Seen = now;
                else if (!(Raid && squads.ContainsKey(entry.Key)) && (departed.Contains(entry.Key) || now-entry.Value.Seen > LevelsKeptMs)) gone.Add(entry.Key);
            foreach (ulong id in gone) levels.Remove(id);
            if (gone.Count != 0) LevelsChanged?.Invoke();
            if (tracks.Count == 0) return;
            if (ownLevels != null) TellLevels(LocalId,ownLevels);
            if (host == null) foreach (var entry in levels) TellLevels(entry.Key,entry.Value.Of);
        }

        private void TellLevels(ulong owner, IReadOnlyCollection<KeyValuePair<uint,int>> of)
        {
            var data = new byte[LevelsHeader+of.Count*8];
            PosePacket.WriteHeader(data,session,room,LevelsPacket,LocalId);
            WriteOwner(data,owner);
            PosePacket.Write(data,40,++levelSequence);
            PosePacket.Write(data,44,(uint)of.Count);
            int at = LevelsHeader;
            foreach (var level in of)
            {
                PosePacket.Write(data,at,level.Key);
                PosePacket.Write(data,at+4,(uint)level.Value);
                at += 8;
            }
            Tell(data,data.Length,owner,false);
        }

        private bool ReceiveLevels(IPEndPoint source, int length, long now)
        {
            if (length < LevelsHeader+8 || length > LevelsHeader+MaxUpgrades*8 || (length-LevelsHeader)%8 != 0 ||
                !PosePacket.ReadHeader(incoming,length,session,room,LevelsPacket,length,out ulong player) || !ShirtSender(source,player) ||
                PosePacket.Read(incoming,44) != (length-LevelsHeader)/8) return false;
            ulong owner = ReadOwner(incoming);
            if (owner == LocalId || host == null && owner != player) return false;
            if (host != null) HostId = player;
            var next = new Dictionary<uint,int>();
            for (int at = LevelsHeader; at < length; at += 8)
            {
                uint id = PosePacket.Read(incoming,at), level = PosePacket.Read(incoming,at+4);
                if (id == 0 || level > 255 || next.ContainsKey(id)) return false;
                next.Add(id,(int)level);
            }
            uint sequence = PosePacket.Read(incoming,40);
            if (!tracks.ContainsKey(owner)) return true;
            if (!levels.TryGetValue(owner,out var known))
            {
                if (levels.Count >= MaxPeers*2) return true;
                levels.Add(owner,known = new Levels());
            }
            else if (unchecked((int)(sequence-known.Sequence)) <= 0) return true;
            bool same = known.Of != null && known.Of.Count == next.Count && next.All(n => known.Of.TryGetValue(n.Key,out int old) && old == n.Value);
            known.Of = next;
            known.Sequence = sequence;
            known.Seen = now;
            if (!same) LevelsChanged?.Invoke();
            return true;
        }

        private bool ReceiveUpgrades(int length)
        {
            if (host == null || length < 48 || length > 40+MaxUpgrades*8 ||
                !PosePacket.ReadHeader(incoming,length,session,room,80,length,out ulong player) || player == LocalId ||
                PosePacket.Read(incoming,36) != (length-40)/8 || (length-40)%8 != 0) return false;
            var next = new Dictionary<uint,int>();
            for (int at = 40; at < length; at += 8)
            {
                uint id = PosePacket.Read(incoming,at), level = PosePacket.Read(incoming,at+4);
                if (id == 0 || level > 255 || next.ContainsKey(id)) return false;
                next.Add(id,(int)level);
            }
            if (!Fresh(player,80,PosePacket.Read(incoming,32))) return true;
            if (Upgrades != null && Upgrades.Count == next.Count && next.All(n => Upgrades.TryGetValue(n.Key,out int old) && old == n.Value)) return true;
            Upgrades = next;
            UpgradesChanged?.Invoke();
            return true;
        }
    }
}
