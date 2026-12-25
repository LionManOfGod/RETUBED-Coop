using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Squads, leaving alone, and what enemies are told.
    static void RaidTests()
    {
        for (int squad = 0; squad < 16; squad++)
            Check(PoseSession.ValidStageValue(PoseSession.RaidStage(squad)) == (squad >= 1 && squad <= PoseSession.MaxSquads), "raid words name a squad");
        const uint hub = 78 ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true };
        using var one = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var two = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
        var all = new[] { host, one, two };
        long clock = 0;
        uint step = 0;
        void Turn(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock += 40;
                step++;
                foreach (var s in all) if (!s.Returning) s.Publish(Frame(step, (uint)clock));
                Thread.Sleep(2);
                foreach (var s in all) s.Pump(clock);
            }
        }
        Turn(6);
        Check(host.Tracks.Count == 2 && !all.Any(s => s.RaidFoes), "three players meet");
        host.NextRaid = PoseSession.RaidSquads.Alone;
        host.StartCampaign(9, clock);
        Turn(12);
        foreach (var s in all) { Check(s.CampaignSeed == 9 && s.Raid, "everybody knows it is a raid"); s.ConfirmLayout(5); }
        Turn(20);
        Check(all.All(s => s.Playing) && host.NextRaid == PoseSession.RaidSquads.Off, "the raid runs");
        Check(all.All(s => s.RaidFoes), "nobody gets back what enemies may have");
        Check(all.Select(s => s.OwnSquad).OrderBy(s => s).SequenceEqual(new[] { 1, 2, 3 }), "one squad each");
        Check(one.SquadOf(two.LocalId) == two.OwnSquad && !one.Teammate(two.LocalId) && one.Teammate(one.LocalId), "guests know the squads");
        host.RaidHostile = (viewer, other) => viewer == one.LocalId && other == two.LocalId;
        host.SetExitAlarm(1, 41000, 2);
        Turn(12);
        Check((one.MarkOf(two.LocalId) & PoseSession.RaidMark.Hostile) != 0 && two.MarkOf(one.LocalId) == PoseSession.RaidMark.None && one.ExitAlarm.State == 1 && two.ExitAlarm.Remaining == 41000,
            "only the squad that was hurt sees the mark");

        Check(!one.ReleaseRaider(two.LocalId, true, clock) && host.ReleaseRaider(one.LocalId, true, clock), "only the host lets players go");
        Turn(20);
        Check(one.Returning && one.Extracted && !host.Returning && host.Playing && two.Playing && !two.Returning, "one player leaves alone");
        Check(!host.ReleasesPending(clock) && !host.Tracks.ContainsKey(one.LocalId) && !host.Parked(one.LocalId) && !two.Tracks.ContainsKey(one.LocalId), "nothing stays behind");
        Check(host.RaidFoes && two.RaidFoes, "an enemy who left was there all the same");
        Check(host.ReleaseRaider(two.LocalId, false, clock), "a dead player goes too");
        Turn(20);
        Check(two.Returning && !two.Extracted && host.Parked(two.LocalId) && !host.StillInRaid.Any(), "the body stays");
        Check(host.EndRaid(clock, true) && host.CanReopenHub(clock) && host.ReturnSession == one.ReturnSession && host.ReturnSession == two.ReturnSession, "all meet in the same Hub");

        var life = new Squad { SameSide = (a, b) => a % 2 == b % 2 };
        var fallen = life.Join(1, 100);
        life.Join(2, 100);
        var friend = life.Join(3, 100);
        fallen.Damage(200);
        life.Tick(1000);
        Check(!life.Wake(1, 2, 25) && !life.Wake(1, 2, 25) && !life.Wake(1, 3, 25) && life.Wake(1, 3, 25), "only the own squad wakes somebody");
        fallen.Damage(200);
        life.Tick(2000);
        life.Tick(8000);
        Check(fallen.Phase == Life.Down, "a squad has time to help");
        friend.Damage(200);
        life.Tick(9000);
        life.Tick(9000 + Squad.AloneMs);
        Check(fallen.Phase == Life.Out && friend.Phase == Life.Out && !life.Wiped, "nobody left to help");
        Console.WriteLine("PASS raid squads, marks, leaving alone, dead bodies and the way back");
    }
}
