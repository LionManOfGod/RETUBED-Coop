using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // A host that nobody plays: who counts, who may pull a lever, and which squads there are.
    static void ServerTests()
    {
        const uint hub = 79 ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true };
        using var one = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var two = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
        var all = new[] { host, one, two };
        var pulls = new List<(ulong Who, PoseSession.LeverPull Pull)>();
        host.LeverPulled += (id, pull) => pulls.Add((id, pull));
        long clock = 0;
        uint step = 0;
        void Turn(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock += 40;
                step++;
                foreach (var s in all) s.Publish(Frame(step, (uint)clock));
                Thread.Sleep(2);
                foreach (var s in all) s.Pump(clock);
            }
        }
        Turn(6);
        one.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Raid, 2));
        Turn(6);
        Check(pulls.Count == 0 && one.People == 3 && host.People == 3 && host.Seats == PoseSession.MaxPeers + 1, "a host who plays decides alone");
        host.BeServer();
        one.BeServer();
        Check(!one.Server, "only a host can be a server");
        Turn(30);
        Check(one.Server && two.Server && one.IsServer(host.LocalId) && host.IsServer(host.LocalId) && !one.IsServer(two.LocalId), "everybody hears that it is a server");
        Check(all.All(s => s.People == 2 && s.Seats == PoseSession.MaxPeers) && one.Others == 1 && host.Others == 2, "a server is no player");
        Check(one.HostFriendlyFire == true, "the other rules still arrive");
        host.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Raid, 2));
        two.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Campaign, 513, 77, 5));
        Turn(12);
        Check(pulls.Count == 1 && pulls[0].Who == two.LocalId && pulls[0].Pull.Kind == PoseSession.Lever.Campaign && pulls[0].Pull.A == 513 && pulls[0].Pull.B == 77 && pulls[0].Pull.C == 5,
            "a pull arrives once");
        host.SetMods(new[] { new PoseSession.ModEntry("a.b", "1.0.0", "Name <b>\n"), new PoseSession.ModEntry("", "1", "no id") }, true);
        Turn(60);
        Check(two.HostMods.Count == 1 && two.HostMods[0].Id == "a.b" && two.HostMods[0].Version == "1.0.0" && two.HostMods[0].Name == "Name b" && two.ModsNeeded && !two.ModsCut, "the mods of the host arrive");
        host.SetMods(Enumerable.Range(0, 60).Select(i => new PoseSession.ModEntry("some.long.mod.id." + i, "1.0.0", "A mod with a name " + i)), false);
        Turn(60);
        Check(one.HostMods.Count > 10 && one.HostMods.Count < 60 && one.ModsCut && !one.ModsNeeded, "a long list is cut to one packet");
        host.SetWord(1, new byte[] { 1, 2 });
        one.SetWord(1, new byte[] { 3 });
        one.SetWord(2, new byte[1100]);
        host.SetWord(PoseSession.BlueprintChannel, new byte[] { 7 });
        one.SetWord(PoseSession.BlueprintChannel, new byte[] { 2 });
        Turn(10);
        Check(host.WordOf(one.LocalId, PoseSession.BlueprintChannel)?.Single() == 2 &&
            two.WordOf(one.LocalId, PoseSession.BlueprintChannel) == null &&
            two.WordOf(host.LocalId, PoseSession.BlueprintChannel)?.Single() == 7,
            "blueprint reports go only to host, party receives the merged result");
        var said = two.WordOf(one.LocalId, 1);
        Check(two.WordOf(host.LocalId, 1).SequenceEqual(new byte[] { 1, 2 }) && said.SequenceEqual(new byte[] { 3 }) && host.WordOf(one.LocalId, 2).Length == 1100 &&
            one.WordOf(one.LocalId, 1) == null && two.WordOf(one.LocalId, 0) == null, "words reach everybody");
        one.SetWord(1, new byte[] { 3 });
        Turn(40);
        Check(ReferenceEquals(said, two.WordOf(one.LocalId, 1)), "the same word is not news");
        one.SetWord(1, new byte[0]);
        Turn(10);
        Check(two.WordOf(one.LocalId, 1).Length == 0, "the newest word counts");
        var reports = new System.Collections.Generic.HashSet<ulong>();
        byte[] Blueprint(byte mark, byte bits) => new byte[] { mark,0,0,0,0,0,0,0,bits };
        foreach (var catalog in new byte[] { 10,11,10 })
        {
            bool ok = false;
            byte[] result = null, own = null, theirs = null;
            for (int i=0;i<24;i++)
            {
                one.ExchangeBlueprints(Blueprint(10,7),reports,out own);
                two.ExchangeBlueprints(Blueprint(catalog,6),reports,out theirs);
                ok = host.ExchangeBlueprints(Blueprint(10,0),reports,out result);
                Turn(1);
            }
            int expected = catalog == 10 ? 6 : 0;
            Check(ok && result[^1] == expected && own[^1] == expected && theirs[^1] == expected,
                "dedicated server does not count as a collector and mismatched catalogs keep offers eligible");
        }
        host.NextRaid = PoseSession.RaidSquads.Alone;
        host.StartCampaign(9, clock);
        Turn(12);
        foreach (var s in all) s.ConfirmLayout(5);
        Turn(20);
        Check(all.All(s => s.Playing && s.Raid), "the raid runs");
        Check(all.All(s => all.All(o => s.WordOf(o.LocalId, 1) == null)), "words stay where they were said");
        Check(new[] { one.OwnSquad, two.OwnSquad }.OrderBy(s => s).SequenceEqual(new[] { 1, 2 }), "the server takes no squad of its own");
        Console.WriteLine("PASS a server without a player");
    }
}
