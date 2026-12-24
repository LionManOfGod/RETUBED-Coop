using System;
using System.Collections.Generic;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int MaxUpgrades = 64;
        // The host's level of each base upgrade, by the content ID of its flag.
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
