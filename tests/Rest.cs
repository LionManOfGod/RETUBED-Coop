using System.Linq;
using System;
using System.Net;
using System.Text;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Two guests at the scoreboard with the host. One leaves there. The other goes on.
    static void Rest()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("coop-rest-");
        try { FriendsAtRest(folder.FullName); }
        finally { folder.Delete(true); }
    }

    static void FriendsAtRest(string folder)
    {
        using var owner = FriendIdentity.Open(System.IO.Path.Combine(folder,"host"));
        using var friend = FriendIdentity.Open(System.IO.Path.Combine(folder,"guest"));
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(room, 21, bind) { CampaignEnabled = true };
        using var stays = new PoseSession(room, 21, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var leaves = new PoseSession(room, 21, bind, host.LocalEndpoint) { CampaignEnabled = true };
        long now = 10;
        uint number = 0;
        void Round(int times = 1, Action each = null)
        {
            for (int i = 0; i < times; i++)
            {
                now += 100;
                each?.Invoke();
                foreach (var peer in new[] { stays, leaves, host, stays, leaves }) { Thread.Sleep(4); peer.Pump(now); }
            }
        }
        void Poses() { number++; foreach (var peer in new[] { host, stays, leaves }) peer.Publish(Frame(number, peer.PacketTime(now))); }
        Round(2, Poses);
        host.StartCampaign(601, now);
        Round(4);
        foreach (var peer in new[] { host, stays, leaves }) peer.ConfirmLayout(33);
        Round(8, Poses);
        Check(host.Playing && stays.Playing && leaves.Playing, "rest trial started");
        host.Identity = owner;
        stays.Identity = friend;
        bool Verified() => host.CodeOf(stays.LocalId) == friend.Code && stays.CodeOf(host.LocalId) == owner.Code;
        void Verify(Action send, string phase)
        {
            for (int i = 0; i < 90 && !Verified(); i++) Round(1,send);
            Check(Verified(), "friends must verify in both directions before the ten-second kick at " + phase);
            Check(host.CodeOf(leaves.LocalId) == null, "the unverified guest remains unknown");
        }
        Verify(Poses,"level one");
        host.CanAdvance = (_, _, _) => true;
        host.PullExit(now, handle: 5);
        Round(6);
        Check(!host.Playing && host.StageNumber == 1 && stays.StageNumber == 1 && leaves.StageNumber == 1, "party reached the scoreboard");

        Check(!Verified(), "the next stage requires fresh verification");
        // Longer than any loading deadline.
        void Stand() { foreach (var peer in new[] { host, stays, leaves }) peer.KeepResting(now); Poses(); }
        host.ShowBoard(Encoding.UTF8.GetBytes("host 1200"));
        stays.ShowBoard(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 900).Select(i => (i * 7919).ToString("x")))));
        Round(20, Stand);
        Verify(Stand,"the scoreboard");
        now += 150000;
        Round(20, Stand);
        Check(!host.TravelFailed && !stays.TravelFailed && host.Resting && host.Rest == PoseSession.RestStep.Wait, "nobody is moved on");
        Check(host.Tracks.Count == 2 && stays.Tracks.Count == 2 && leaves.Tracks.Count == 2, "everybody sees everybody at the scoreboard");
        Check(leaves.Boards[host.LocalId].Complete && Encoding.UTF8.GetString(PoseSession.Unpack(leaves.Boards[host.LocalId].Data)) == "host 1200" &&
            leaves.Boards[stays.LocalId].Complete, "guest reads the scoreboards");
        stays.StartCountdown(now);
        Check(stays.Rest == PoseSession.RestStep.Wait, "only the host goes on");

        leaves.DisconnectHub();
        void StandTwo() { foreach (var peer in new[] { host, stays }) { peer.KeepResting(now); peer.Publish(Frame(++number, peer.PacketTime(now))); } }
        Round(6, StandTwo);
        Check(!host.Tracks.ContainsKey(leaves.LocalId) && host.Tracks.ContainsKey(stays.LocalId), "one guest left alone");

        Check(Verified(), "friends remain verified through a long scoreboard pause");
        host.StartCountdown(now);
        Round(3, StandTwo);
        Check(stays.Rest == PoseSession.RestStep.Count && stays.CountdownLeft(now) == 5, "countdown from five");
        Round(50, StandTwo);
        Check(host.Rest == PoseSession.RestStep.Go && stays.Rest == PoseSession.RestStep.Go, "everybody goes together");
        host.FinishResting(now);
        stays.FinishResting(now);
        host.ConfirmLayout(44);
        stays.ConfirmLayout(44);
        Round(8, () => { foreach (var peer in new[] { host, stays }) peer.Publish(Frame(++number, peer.PacketTime(now))); });
        Check(host.Playing && stays.Playing && host.DroppedLoaders == 0 && host.Tracks.Count == 1, "next level without the one who left");

        void Play() { foreach (var peer in new[] { host, stays }) peer.Publish(Frame(++number, peer.PacketTime(now))); }
        Verify(Play,"level two");
        Console.WriteLine("PASS friends reverify at the scoreboard and enter level two together");
        Round(12, Play);
        Check(stays.HostFriendlyFire == true && stays.FireIn(now) == 0, "friendly fire is told");
        host.SetFriendlyFire(false, now, false);
        host.CountLevel(now, true);
        Round(4, Play);
        Check(host.FriendlyFire && stays.HostFriendlyFire == true && stays.FireIn(now) == 10 && stays.LevelIn(now) == 10 && !stays.FireNext, "ten seconds warning");
        host.SetFriendlyFire(true, now, false);
        host.CountLevel(now, false);
        Round(4, Play);
        Check(host.FriendlyFire && stays.FireIn(now) == 0 && stays.LevelIn(now) == 0, "called off");
        host.SetFriendlyFire(false, now, false);
        Round(110, Play);
        Check(!host.FriendlyFire && stays.HostFriendlyFire == false && stays.FireIn(now) == 0, "friendly fire off after the countdown");

        // The host's game is gone.
        host.PullExit(now, handle: 5);
        Round(6);
        for (int i = 0; i < 30; i++) { now += 1000; stays.KeepResting(now); stays.Pump(now); }
        Check(stays.HostGone(now), "guest notices the missing host");
        Console.WriteLine("PASS intermission with scoreboards, one leaving, countdown and missing host");
    }
}
