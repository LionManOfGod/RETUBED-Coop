using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Lets only so much out, as a slow line does.
    sealed class SlowLine : IDatagramLink
    {
        private readonly IDatagramLink inner;
        private readonly Func<long> clock;
        private readonly double most; // Bytes in a millisecond.
        private long last;
        private double room;
        internal SlowLine(IDatagramLink inner, int kbps, Func<long> clock) { this.inner = inner; this.clock = clock; most = kbps / 8.0; }
        public IPEndPoint Local => inner.Local;
        public bool TrySend(byte[] data, int length, IPEndPoint target)
        {
            room = Math.Min(most * 16, room + (clock() - last) * most);
            last = clock();
            if (room < length) return true;
            room -= length;
            return inner.TrySend(data, length, target);
        }
        public Arrival Take(byte[] buffer, out int length, out IPEndPoint source) => inner.Take(buffer, out length, out source);
        public IDatagramLink Reopen() => null;
        public void Dispose() => inner.Dispose();
    }

    static void BestHostTests()
    {
        const uint hub = 80 ^ 0x434F4F50u;
        // The better PC wins only with a clear lead.
        float Score(int up, uint pace, float ping = 20) => PoseSession.HostScore(up, 5000, 0, ping, pace, 100, 14);
        Check(Score(60000, 100) == Score(6000, 100), "more upload than needed changes nothing");
        Check(Score(2000, 100) * PoseSession.Margin < Score(6000, 100), "too little upload loses");
        Check(Score(6000, 100) < Score(6000, 120) * PoseSession.Margin, "a slightly faster PC does not take over");
        Check(Score(6000, 100) > Score(6000, 220) * PoseSession.Margin, "a much faster PC does");
        Check(PoseSession.HostScore(6000, 5000, .1f, 20, 100, 100, 14) < Score(6000, 100) * .7f, "lost packets count");

        for (int run = 0; run < 3; run++)
        {
            long clock = 0;
            uint step = 0;
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            // 0: the host's line is slow. 1: all alike. 2: a guest has the slow line and the fastest PC.
            var host = new PoseSession(key, hub, bind, null, null, run == 0 ? new SlowLine(new UdpLink(bind), 3000, () => clock) : null) { CampaignEnabled = true };
            var a = new PoseSession(key, hub, bind, host.LocalEndpoint, null, run == 2 ? new SlowLine(new UdpLink(bind), 3000, () => clock) : null) { CampaignEnabled = true };
            var b = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
            var all = new[] { host, a, b };
            foreach (var s in all) { s.Bundling = true; s.OwnPace = 1000; s.OwnFrame = 14; s.OwnCalm = true; }
            if (run == 0) b.OwnPace = 900;
            if (run == 2) a.OwnPace = 600;
            void Turn(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    clock += 14;
                    step++;
                    foreach (var s in all) s.Publish(Frame(step, (uint)clock));
                    foreach (var s in all) s.Flush();
                    if (i % 4 == 0) Thread.Sleep(1);
                    foreach (var s in all) s.Pump(clock);
                    foreach (var s in all) s.Flush();
                }
            }
            Turn(40);
            Check(host.BestHost(clock, (id, g) => true, out _) == 0, "nobody is chosen unmeasured");
            host.Gauging = true;
            Turn(1100);
            Check(host.GaugeOf(a.LocalId)?.Done == true && host.GaugeOf(b.LocalId)?.Done == true, $"both guests are measured, run {run}");
            ulong best = host.BestHost(clock, (id, g) => true, out string why);
            Console.WriteLine($"best host, run {run}: {why}. Host sends {host.GaugeOf(a.LocalId).Down} and {host.GaugeOf(b.LocalId).Down}");
            Check(best == (run == 0 ? b.LocalId : 0), "the right PC runs the game, " + run);
            if (run == 0) Check(host.BestHost(clock, (id, g) => id != b.LocalId, out _) == a.LocalId, "the next best when that one may not");
            a.OwnCalm = false;
            Turn(120);
            Check(host.BestHost(clock, (id, g) => true, out _) == 0, "nobody moves while a guest is busy");

            // Somebody else leads this room: that player's levers count, and only theirs.
            int pulls = 0;
            host.LeverPulled += (id, pull) => { if (id == b.LocalId && pull.Kind == PoseSession.Lever.Match && pull.A == 7) pulls++; };
            b.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Match, 7));
            Turn(20);
            Check(pulls == 0 && !b.MayPull && !host.LeaderHere, "a guest who does not lead pulls nothing");
            host.Led = new PoseSession.RoomCard(0x1234567890ABCDEF, 1234567, 65432, 9, "Jake's room");
            b.OwnLead = 0x1234567890ABCDEF;
            Turn(160);
            Check(host.LeaderId == b.LocalId && host.LeaderHere && b.MayPull && !a.MayPull && a.LeaderHere && a.LeaderId == b.LocalId, "everybody knows who leads");
            Check(a.Led is { } card && card.Token == 0x1234567890ABCDEF && card.Lookup == 1234567 && card.Selector == 65432 && card.Kind == 9 && card.Title == "Jake's room", "everybody can find the room again");
            b.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Match, 7));
            a.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Match, 7));
            Turn(20);
            Check(pulls == 1, "the leader's lever arrives once");
            Check(a.MovingTo == 0, "nobody moves yet");
            host.MovingTo = a.LocalId;
            Turn(20);
            Check(a.MovingTo == a.LocalId && b.MovingTo == a.LocalId, "everybody hears where the room goes");
            // The leader stays the leader in a level.
            host.MovingTo = 0;
            host.StartCampaign(4, clock);
            Turn(60);
            foreach (var s in all) s.ConfirmLayout(5);
            Turn(200);
            Check(all.All(s => s.Playing) && b.MayPull && host.LeaderHere, "the leader leads in a level too");
            foreach (var s in all) s.Dispose();
        }
    }
}
