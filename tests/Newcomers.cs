using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Somebody who was never in the Hub room joins a level that is already running.
    static void NewcomerTests()
    {
        const uint build = 77, hub = build ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        var scope = Guid.NewGuid();
        // A player keeps the key for one room between two starts of the game.
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "coop-newcomers-" + key);
        System.IO.Directory.CreateDirectory(folder);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true, UploadScope = scope, Bundling = true };
        host.SetProfile(Guid.NewGuid());
        int joined = 0;
        (int Money, int Applied)? cash = null;
        host.ProfileJoined += (_, __) => { joined++; cash = host.JoiningCash; };
        PoseSession Client(Guid owner)
        {
            var peer = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true, Bundling = true };
            peer.OwnCash = _ => (120, 7);
            peer.SetProfile(owner, folder);
            return peer;
        }
        void Pump(PoseSession peer, long now) { Thread.Sleep(10); peer.Pump(now); peer.Flush(); }
        long clock = 0;
        PoseSession.JoinAnswer Ask(PoseSession peer)
        {
            // Asks after a pause, then twice a second.
            for (int i = 0; i < 6; i++) { clock += 600; Pump(peer, clock); Pump(host, clock); Pump(peer, clock); }
            return peer.Joining;
        }

        var profile = Guid.NewGuid();
        using var guest = Client(profile);
        Check(Ask(guest) == PoseSession.JoinAnswer.None && joined == 0, "a Hub room answers the usual way");
        host.StartCampaign(5, clock);
        Check(Ask(guest) == PoseSession.JoinAnswer.Loading && joined == 0, "a newcomer waits while the host loads");
        host.ConfirmLayout(97);
        host.Pump(clock += 300);
        host.Publish(Frame(1, 10));
        host.DescribeLevel = () => new PoseSession.LevelPlace(2, 3, "facility", 44);
        Check(host.Playing, "a host alone plays");
        Check(Ask(guest) == PoseSession.JoinAnswer.Ticket && joined == 1 && host.Newcomers == 1, "a newcomer gets in once");
        Check(cash == (120, 7), "a newcomer brings the money of its own save");
        var ticket = guest.JoinTicket;
        Check(guest.JoinsFresh && ticket.Layout == 97 && ticket.Biome == 2 && ticket.Floor == 3 && ticket.LevelSeed == 44 &&
            ticket.Level == "facility" && ticket.Build == build && ticket.Seed == 5, "the ticket names the running level");

        // It goes in over a new connection, as a restarted game does.
        using var inside = Client(profile);
        inside.BeginRejoin(ticket, clock);
        int moved = 0;
        inside.RestorePosition = (_, __) => moved++;
        void Both() { clock += 60; Pump(inside, clock); Pump(host, clock); Pump(inside, clock); }
        for (int i = 0; i < 12 && !inside.RejoinConfirmed; i++) Both();
        Check(inside.RejoinConfirmed, "the host confirms the level");
        inside.CheckLoadedFacility(97, clock);
        for (int i = 0; i < 12 && !inside.RejoinLayoutVerified; i++) Both();
        Check(inside.RejoinLayoutVerified, "the host confirms the generated level");
        var there = Frame(1, 10);
        for (int i = 0; i < 40 && !inside.Playing; i++)
        {
            inside.TrackRejoin(clock, there.Head, there.LeftHand, there.RightHand);
            Both();
            if (host.Tracks.ContainsKey(ticket.Player)) host.PublishHealth(ticket.Player, new HealthSnapshot(1, 6));
        }
        Check(inside.Playing && moved > 0 && host.Tracks.ContainsKey(ticket.Player), "a newcomer plays along");
        for (int i = 0; i < 3; i++)
        {
            inside.Publish(new PoseFrame(inside.RejoinSequence + 1 + (uint)i, inside.PacketTime(clock), there.Head, there.LeftHand, there.RightHand));
            Both();
        }

        // Once in, the same player keeps the seat.
        using var again = Client(profile);
        // The host first has to notice that the old connection is gone.
        for (int i = 0; i < 3 && Ask(again) != PoseSession.JoinAnswer.Ticket; i++) { }
        Check(again.Joining == PoseSession.JoinAnswer.Ticket && !again.JoinsFresh && again.JoinTicket.Player == ticket.Player && joined == 1,
            "a player who dropped out gets the same seat back");
        using var second = Client(Guid.NewGuid());
        using var third = Client(Guid.NewGuid());
        using var fourth = Client(Guid.NewGuid());
        host.Publish(Frame(2, 20));
        Check(Ask(second) == PoseSession.JoinAnswer.Ticket && Ask(third) == PoseSession.JoinAnswer.Ticket, "four players fit");
        for (int i = 3; i < PoseSession.MaxPeers; i++)
        {
            using var more = Client(Guid.NewGuid());
            host.Publish(Frame((uint)i, (uint)i * 10));
            Check(Ask(more) == PoseSession.JoinAnswer.Ticket, $"player {i + 2} of twelve fits");
        }
        Check(Ask(fourth) == PoseSession.JoinAnswer.Full && joined == PoseSession.MaxPeers, "a thirteenth does not");
        host.EndWipedRun(clock);
        Check(Ask(fourth) == PoseSession.JoinAnswer.Ended, "nobody joins a level that just ended");
        System.IO.Directory.Delete(folder, true);
        Console.WriteLine("PASS joining a running level, waiting while it loads, a full room and an ended level");
    }
}
