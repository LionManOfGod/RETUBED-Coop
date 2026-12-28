using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    // The game counts only what the player of this computer did, and enemies live on the host.
    // So the host counts for every guest and tells them, and their own scoreboard shows it.
    public sealed partial class PoseSession
    {
        private const byte TallyPacket = 105;
        private const int TallySize = 56;
        internal sealed class Tally { internal int Kills, Points, Civilians; internal float Dealt, Taken; }
        private readonly Dictionary<ulong, Tally> tallies = new Dictionary<ulong, Tally>();
        private readonly byte[] tallyPacket = new byte[TallySize];
        private int tallyStage = -1;
        private long nextTally;
        // A guest's own, in this level.
        private Tally ownTally;
        internal Tally OwnTally => tallyStage == StageNumber ? ownTally : null;

        internal Tally TallyOf(ulong id)
        {
            if (tallyStage != StageNumber) { tallyStage = StageNumber; tallies.Clear(); }
            if (!tallies.TryGetValue(id, out var tally)) tallies.Add(id, tally = new Tally());
            return tally;
        }

        private void TickTally(long now)
        {
            if (host != null || !Playing || Sandbox || now < nextTally) return;
            nextTally = now + 500;
            foreach (ulong id in routes.Keys) TellTally(id);
        }

        private void TellTally(ulong id)
        {
            if (host != null || Sandbox || !routes.TryGetValue(id, out var route)) return;
            var tally = TallyOf(id);
            PosePacket.WriteHeader(tallyPacket, session, room, TallyPacket, LocalId);
            PosePacket.Write(tallyPacket, 32, (uint)StageNumber);
            PosePacket.Write(tallyPacket, 36, (uint)tally.Kills);
            PosePacket.Write(tallyPacket, 40, (uint)tally.Points);
            PosePacket.Write(tallyPacket, 44, (uint)tally.Civilians);
            PosePacket.Write(tallyPacket, 48, (uint)Math.Min(1e9f, tally.Dealt * 10));
            PosePacket.Write(tallyPacket, 52, (uint)Math.Min(1e9f, tally.Taken * 10));
            Send(tallyPacket, route, TallySize);
        }

        private bool ReceiveTally(int length)
        {
            if (host == null || !Playing || !PosePacket.ReadHeader(incoming, length, session, room, TallyPacket, TallySize, out var id) ||
                id != leader || PosePacket.Read(incoming, 32) != StageNumber) return false;
            if (tallyStage != StageNumber) { tallyStage = StageNumber; ownTally = null; }
            var tally = ownTally ??= new Tally();
            // They only grow. A late packet changes nothing.
            tally.Kills = Math.Max(tally.Kills, (int)Math.Min(100000, PosePacket.Read(incoming, 36)));
            tally.Points = Math.Max(tally.Points, (int)Math.Min(100000000, PosePacket.Read(incoming, 40)));
            tally.Civilians = Math.Max(tally.Civilians, (int)Math.Min(100000, PosePacket.Read(incoming, 44)));
            tally.Dealt = Math.Max(tally.Dealt, PosePacket.Read(incoming, 48) / 10f);
            tally.Taken = Math.Max(tally.Taken, PosePacket.Read(incoming, 52) / 10f);
            return true;
        }
    }
}
