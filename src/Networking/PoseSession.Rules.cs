using System;

namespace RetubedCoop
{
    // Host settings that everybody plays by. Told again each second, so a late or lost one sorts itself out.
    public sealed partial class PoseSession
    {
        private const byte RulesPacket = 93;
        private const int RulesSize = 40;
        private uint rulesSequence = (uint)Environment.TickCount;
        private long nextRules;
        private bool friendlyFire = true;

        // Guest: null until the host has said it.
        internal bool? HostFriendlyFire { get; private set; }

        internal void SetFriendlyFire(bool on)
        {
            if (friendlyFire != on) nextRules = 0;
            friendlyFire = on;
        }

        private void UpdateRules(long now)
        {
            if (host != null || LocalId == 0 || now < nextRules || tracks.Count == 0) return;
            nextRules = now + 1000;
            var data = new byte[RulesSize];
            PosePacket.WriteHeader(data,session,room,RulesPacket,LocalId);
            PosePacket.Write(data,32,++rulesSequence);
            PosePacket.Write(data,36,friendlyFire ? 1u : 0u);
            Tell(data,data.Length,0,false);
        }

        private bool ReceiveRules(int length)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,RulesPacket,RulesSize,out ulong player) || player == LocalId) return false;
            uint flags = PosePacket.Read(incoming,36);
            if (flags > 1) return false;
            if (Fresh(player,RulesPacket,PosePacket.Read(incoming,32))) HostFriendlyFire = flags == 1;
            return true;
        }
    }
}
