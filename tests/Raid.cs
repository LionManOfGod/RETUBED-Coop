using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Twelve players, each one a squad.
    static void TwelveTests()
    {
        const uint hub = 79 ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        var all = new System.Collections.Generic.List<PoseSession> { new PoseSession(key, hub, bind) { CampaignEnabled = true } };
        var host = all[0];
        for (int i = 0; i < 11; i++) all.Add(new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true });
        foreach (var s in all) s.Bundling = true;
        long clock = 0;
        uint step = 0;
        void Turn(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock += 40;
                step++;
                foreach (var s in all) if (!s.Returning) s.Publish(Frame(step, (uint)clock));
                foreach (var s in all) s.Flush();
                Thread.Sleep(2);
                foreach (var s in all) s.Pump(clock);
                foreach (var s in all) s.Flush();
            }
        }
        Turn(20);
        Check(all.All(s => s.Tracks.Count == 11), "twelve players see each other");
        using (var late = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true })
        {
            all.Add(late); Turn(6); all.Remove(late);
            Check(host.Tracks.Count == 11 && !host.Tracks.ContainsKey(late.LocalId), "a thirteenth stays out");
        }
        host.NextRaid = PoseSession.RaidSquads.Alone;
        host.StartCampaign(9, clock);
        Turn(20);
        foreach (var s in all) { Check(s.CampaignSeed == 9 && s.Raid && s.RaidStarts == 12, "twelve know the raid and its starts"); s.ConfirmLayout(5); }
        Turn(30);
        Check(all.All(s => s.Playing), "a raid of twelve runs");
        Check(all.Select(s => s.OwnSquad).OrderBy(s => s).SequenceEqual(Enumerable.Range(1, 12)), "twelve squads");
        Check(all.All(s => all.All(o => s.SquadOf(o.LocalId) == o.OwnSquad)), "everybody knows all twelve squads");
        long before = host.WireBytes, packets = host.WirePackets;
        Turn(25);
        Console.WriteLine($"twelve players, only movement: the host sends {(host.WireBytes - before) / 1024} KB and {host.WirePackets - packets} packets in a second at 25 a second");
        foreach (var s in all) s.Dispose();
    }

    // Everybody lost, and the host goes on while a guest still loads the last scoreboard.
    static void LostRaid(bool comes)
    {
        const uint hub = 80 ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true };
        using var slow = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
        var all = new[] { host, slow };
        long clock = 0;
        uint step = 0;
        void Turn(int count, params PoseSession[] stand)
        {
            for (int i = 0; i < count; i++)
            {
                clock += 40;
                step++;
                foreach (var s in all) if (!s.Returning) s.Publish(Frame(step, (uint)clock));
                foreach (var s in stand) { s.KeepResting(clock); if (s == host || s.HostRests) s.Publish(Frame(step, s.PacketTime(clock))); }
                Thread.Sleep(2);
                foreach (var s in all) s.Pump(clock);
            }
        }
        Turn(8);
        host.NextRaid = PoseSession.RaidSquads.Together;
        host.StartCampaign(9, clock);
        Turn(12);
        foreach (var s in all) s.ConfirmLayout(5);
        Turn(20);
        Check(all.All(s => s.Playing && s.Raid), "the raid runs");
        Check(host.EndRaid(clock, false), "everybody lost");
        Turn(5, host);
        Check(slow.Returning, "the guest hears that it is over");
        host.StartCountdown(clock);
        Turn(200, host);
        Check(host.Rest == PoseSession.RestStep.Count, "the host waits for one who still loads");
        if (comes) Turn(60, host, slow); else Turn(700, host);
        Check(host.Rest == PoseSession.RestStep.Go && host.WentAhead == !comes, "and goes on " + (comes ? "together" : "without them after a while"));
        if (comes) Check(slow.Rest == PoseSession.RestStep.Go && slow.HostRests && !slow.WentAhead && slow.ReturnSession == host.ReturnSession, "to the same Hub");
    }

    // Squads, leaving alone, and what enemies are told.
    private static void MatchBlueprints()
    {
        const uint hub = 83 ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,hub,bind) { CampaignEnabled = true, RaidBlueprints = true };
        using var friend = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
        using var other = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
        using var last = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
        var peers = new[] { host,friend,other,last };
        long clock = 0;
        uint step = 0;
        void Tick()
        {
            clock += 40;
            step++;
            foreach (var peer in peers) peer.Publish(Frame(step,(uint)clock));
            Thread.Sleep(2);
            foreach (var peer in peers) peer.Pump(clock);
        }
        for (int i=0;i<35;i++) Tick();
        Check(peers.All(s => s.Tracks.Count == 3), "four blueprint participants");
        host.Newcoming.Add(other.LocalId);
        host.Newcoming.Add(last.LocalId);
        var roster = new System.Collections.Generic.HashSet<ulong>();
        var agreed = new byte[4][];
        var ready = new bool[4];
        // First four bits each unknown to one participant. Bit four known
        // to everybody, bit five unknown to everybody.
        for (int turn=0;turn<45;turn++)
        {
            for (int i=0;i<peers.Length;i++)
            {
                var message = new byte[PoseSession.BlueprintHeader+1];
                message[0] = 99;
                message[^1] = (byte)(31 ^ (1<<i));
                ready[i] = peers[i].ExchangeBlueprints(message,roster,out agreed[i]);
            }
            Tick();
        }
        Check(ready.All(r => r) && agreed.All(v => v != null && v[^1] == 16) &&
              roster.SetEquals(host.Tracks.Keys), "each missing unlock stays eligible regardless of squad");
        Check(friend.WordOf(other.LocalId,PoseSession.BlueprintChannel)==null, "no individual unlock lists relayed");
        host.NextRaid = PoseSession.RaidSquads.Matched;
        host.StartCampaign(55,clock);
        for (int i=0;i<20;i++) Tick();
        Check(peers.All(s => s.Raid && s.LevelOptions == (63 & ~(8|16))) &&
            friend.OwnSquad == host.OwnSquad && last.OwnSquad != host.OwnSquad &&
            other.OwnSquad != host.OwnSquad, "matched parties use same blueprint flags");
        Console.WriteLine("PASS four-player matched raid blueprint stock across squads");
    }

    static void RaidTests()
    {
        MatchBlueprints();
        uint normal = PoseSession.RaidStage(1);
        uint withChips = PoseSession.RaidStage(1,blueprints:true);
        Check(PoseSession.ValidStageValue(withChips) && PoseSession.LevelOptionsOf(withChips) == (PoseSession.LevelOptionsOf(normal) & ~(8|16))
            && withChips != normal, "raid blueprint defaults leave the other loot options alone");
        for (int squad = 0; squad < 16; squad++)
            Check(PoseSession.ValidStageValue(PoseSession.RaidStage(squad)) == (squad >= 1 && squad <= 12), "raid words name a squad");
        for (int starts = 1; starts <= 12; starts++)
        {
            uint word = PoseSession.RaidStage(12, 0x1fu, starts);
            Check(PoseSession.ValidStageValue(word) && PoseSession.StartsOf(word) >= starts && PoseSession.StartsOf(word) <= starts + 1 + (starts == 1 ? 1 : 0) && PoseSession.LevelExtrasOf(word) == 0, "raid words say how many squads start");
        }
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
        var score = host.TallyOf(two.LocalId);
        score.Kills = 3; score.Points = 450; score.Dealt = 812.5f; score.Taken = 40;
        Turn(20);
        Check(two.OwnTally.Kills == 3 && two.OwnTally.Points == 450 && two.OwnTally.Dealt == 812.5f && two.OwnTally.Taken == 40 && one.OwnTally.Kills == 0, "guests hear their own score");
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

        // The last scoreboard: both were there before the host.
        void Stand(int count, params PoseSession[] who)
        {
            for (int i = 0; i < count; i++)
            {
                clock += 40;
                step++;
                foreach (var s in who) { s.KeepResting(clock); if (s == host || s.HostRests) s.Publish(Frame(step, s.PacketTime(clock))); }
                Thread.Sleep(2);
                foreach (var s in all) s.Pump(clock);
            }
        }
        Stand(10, one, two);
        Check(!one.HostRests && one.Tracks.Count == 0 && one.Rest == PoseSession.RestStep.Wait, "wait for the raid to end");
        Stand(5, all);
        host.ShowBoard(new byte[] { 1, 2, 3 });
        two.ShowBoard(new byte[] { 4, 5 });
        Stand(120, all);
        Check(one.HostRests && all.All(s => s.Tracks.Count == 2), "everybody meets at the last scoreboard " + string.Join(" ", all.Select(s => s.Tracks.Count)));
        Check(one.Boards[two.LocalId].Complete && one.Boards[host.LocalId].Complete && PoseSession.Unpack(one.Boards[two.LocalId].Data).Length == 2, "and reads the scores");
        clock += 40000;
        Stand(20, all);
        Check(all.All(s => s.Resting && s.Tracks.Count == 2 && !s.HostGone(clock)), "nobody is sent away");
        two.DisconnectHub();
        Stand(90, host, one);
        Check(!host.Tracks.ContainsKey(two.LocalId) && !one.Tracks.ContainsKey(two.LocalId) && host.Tracks.Count == 1, "one leaves for the menu");
        host.StartCountdown(clock);
        Stand(5, host, one);
        Check(one.CountdownLeft(clock) == 5, "five seconds to the Hub");
        Stand(130, host, one);
        Check(host.Rest == PoseSession.RestStep.Go && one.Rest == PoseSession.RestStep.Go, "back to the Hub together");
        host.FinishResting(clock);
        one.FinishResting(clock);
        Check(host.CanReopenHub(clock) && one.CanReopenHub(clock), "the Hub opens at once");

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
        life.Tick(3600000);
        Check(fallen.Phase == Life.Down, "no raid bleed-out with a standing teammate");
        friend.Damage(200);
        life.Tick(3601000);
        life.Tick(3601000 + Squad.AloneMs);
        Check(fallen.Phase == Life.Out && friend.Phase == Life.Out && !life.Wiped, "nobody left to help");
        LostRaid(true);
        LostRaid(false);
        Console.WriteLine("PASS raid squads, marks, leaving alone, dead bodies and the way back");
    }
}
