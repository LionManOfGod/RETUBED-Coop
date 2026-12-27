using System;

namespace RetubedCoop
{
    // Host settings that everybody plays by. Told again each second, so a late or lost one sorts itself out.
    public sealed partial class PoseSession
    {
        private const byte RulesPacket = 93;
        private const int RulesSize = 48;
        internal const int CountMs = 10000;
        private uint rulesSequence = (uint)Environment.TickCount;
        private long nextRules;
        private bool friendlyFire = true, nextFire = true;
        // When a warning everybody sees runs out, on this player's clock. 0: none runs.
        private long fireAt, levelAt;

        // Guest: null until the host has said it.
        internal bool? HostFriendlyFire { get; private set; }

        // Host: what counts right now.
        internal bool FriendlyFire => friendlyFire;

        // Host: the others are warned for ten seconds. Changing it back in that time calls it off.
        internal void SetFriendlyFire(bool on, long now, bool atOnce)
        {
            nextRules = 0;
            nextFire = on;
            fireAt = on == friendlyFire || atOnce || tracks.Count == 0 ? 0 : now + CountMs;
            if (fireAt == 0) friendlyFire = on;
        }

        internal void CountLevel(long now, bool start)
        {
            nextRules = 0;
            levelAt = start ? now + CountMs : 0;
        }

        private static int Seconds(long at, long now) => at <= now ? 0 : (int)Math.Min(CountMs / 1000, (at - now + 999) / 1000);
        internal int LevelIn(long now) => Seconds(levelAt, now);
        internal int FireIn(long now) => Seconds(fireAt, now);
        internal bool FireNext => host == null ? nextFire : HostFriendlyFire == false;

        private void UpdateRules(long now)
        {
            if (host == null && fireAt != 0 && now >= fireAt)
            {
                fireAt = nextRules = 0;
                friendlyFire = nextFire;
            }
            if (host != null || LocalId == 0 || now < nextRules || tracks.Count == 0) return;
            nextRules = now + (fireAt > now || levelAt > now ? 250 : 1000);
            var data = new byte[RulesSize];
            PosePacket.WriteHeader(data,session,room,RulesPacket,LocalId);
            PosePacket.Write(data,32,++rulesSequence);
            PosePacket.Write(data,36,(friendlyFire ? 1u : 0u) | (Server ? 2u : 0u));
            PosePacket.Write(data,40,(uint)Math.Max(0,levelAt - now));
            PosePacket.Write(data,44,(uint)Math.Max(0,fireAt - now));
            Tell(data,data.Length,0,false);
        }

        private bool ReceiveRules(int length, long now)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,RulesPacket,RulesSize,out ulong player) || player == LocalId) return false;
            uint flags = PosePacket.Read(incoming,36);
            uint level = PosePacket.Read(incoming,40), fire = PosePacket.Read(incoming,44);
            if (flags > 3 || level > CountMs || fire > CountMs) return false;
            if (!Fresh(player,RulesPacket,PosePacket.Read(incoming,32))) return true;
            HostFriendlyFire = (flags & 1) != 0;
            Server = (flags & 2) != 0;
            if (HostId == 0) HostId = player;
            levelAt = level == 0 ? 0 : now + level;
            fireAt = fire == 0 ? 0 : now + fire;
            return true;
        }
    }
}
