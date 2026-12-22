using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void HostLoss()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        const uint build = 1234, hub = build ^ 0x434F4F50u;
        using var host = new PoseSession(id,hub,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
        using var peer = new PoseSession(id,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
        var members = new[] { guest, peer };
        void Until(PoseSession receiver,long now,Func<bool> ready,string message)
        {
            Check(SpinWait.SpinUntil(() => { receiver.Pump(now); return ready(); },1000),message);
        }
        void Play(int stage, long now)
        {
            foreach (var member in members)
            {
                Until(member,now,() => member.CampaignSeed == 42 && member.StageNumber == stage,"load host-loss stage");
                Check(!member.Playing && member.HostStatus == HostLink.Online && member.HostSilenceMs == 0,
                    "loading clears old host silence");
                member.ConfirmLayout(17);
                member.Pump(now + 10);
            }
            host.ConfirmLayout(17);
            Until(host,now + 20,() => host.Playing,"host loss fixture accepted both layouts");
            foreach (var member in members) Until(member,now + 30,() => member.Playing,"guest entered stage");
        }
        host.SetProfile(Guid.NewGuid());
        foreach (var member in members)
        {
            member.SetProfile(Guid.NewGuid());
            member.Publish(Frame(1,10));
            member.Pump(10);
        }
        Until(host,20,() => host.Tracks.Count == 2 && host.ProfilesReady,"host loss fixture profile admission");
        host.StartCampaign(42,30);
        Play(0,40);
        guest.Publish(Frame(2,80));
        peer.Publish(Frame(2,80));
        Until(host,90,() => host.Tracks.Count == 2,"both guests entered");
        host.Publish(Frame(1,100));
        Until(guest,110,() => guest.Tracks.ContainsKey(host.LocalId),"leader pose received");
        guest.Pump(3109);
        Check(guest.HostStatus == HostLink.Online && guest.HostSilenceMs == 2999,"short gaps stay online");
        guest.Pump(3110);
        Check(guest.HostStatus == HostLink.Reconnecting && guest.HostSilenceMs == 3000,"leader timeout");
        // The sender has paused. Its local clock has not advanced as far as the guest's.
        var rejected = guest.Rejected;
        host.Publish(Frame(1,100));
        Until(guest,3200,() => guest.Rejected > rejected,"duplicate leader pose rejected");
        Check(guest.HostStatus == HostLink.Reconnecting && guest.HostSilenceMs == 3090,"stale leader ignored");
        host.SetDifficulty(0);
        host.Publish(Frame(2,200));
        Until(guest,3300,() => guest.HostStatus == HostLink.Online,"live host returned");
        Check(guest.HostSilenceMs == 0 && guest.Playing,"fresh leader restored without leaving");
        guest.Pump(6400);
        Check(guest.HostStatus == HostLink.Reconnecting,"second outage");
        host.PullExit(220,false,1);
        host.Pump(230);
        Play(1,6500);
        var before = guest.CaptureGuestTicket(build,0,1,"facility",123);
        Check(before != null && before.Stage == 1,"ticket for the new stage");
        guest.Publish(Frame(3,6540));
        Until(host,6550,() => host.Tracks.ContainsKey(guest.LocalId),"enter second stage");
        peer.Publish(Frame(3,6550));
        Until(host,6560,() => host.Tracks.ContainsKey(peer.LocalId),"second guest entered");
        Until(guest,9600,() => guest.Tracks.ContainsKey(peer.LocalId),"teammate still relayed");
        Check(guest.HostStatus == HostLink.Reconnecting && guest.HostSilenceMs == 3070,
            "teammate traffic cannot replace a missing first leader pose");
        // Drop a real unacknowledged shot on the authority socket. The first retry
        // must arrive during grace. The next falls exactly on the loss deadline.
        var socket = (Socket)typeof(PoseSession).GetField("socket",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host);
        byte[] ReadShot()
        {
            var packet = new byte[2048];
            Check(socket.Poll(1000000,SelectMode.SelectRead),"expected a shot before host loss");
            int length = socket.Receive(packet);
            Check(length >= 32 && packet[3] == 4,"expected shot datagram");
            return packet.Take(length).ToArray();
        }
        Check(guest.RequestShot(101,202,Frame(4,66380).RightHand,66380),"pending shot during recovery");
        var shot = ReadShot();
        guest.Pump(66455);
        Check(ReadShot().SequenceEqual(shot),"ordinary 75ms retry allowed before loss");
        guest.Pump(66529);
        Check(guest.HostStatus == HostLink.Reconnecting && guest.HostSilenceMs == 59999,"allow long recovery");
        Check(!socket.Poll(0,SelectMode.SelectRead) && guest.PendingShots == 1,"retry not yet due at 74ms");
        guest.PullExit(66529,true,7);
        guest.Pump(66530);
        Check(!socket.Poll(100000,SelectMode.SelectRead),"loss tick sent an expired shot retry or exit request");
        Check(guest.HostStatus == HostLink.Lost && guest.HostSilenceMs == 60000 &&
            !guest.TravelFailed && !guest.Returning && !guest.Extracted,"loss signals a safe local return only");
        var after = guest.CaptureGuestTicket(build,0,1,"facility",123);
        Check(after != null && after.Leader == before.Leader && after.Player == before.Player &&
            after.Stage == before.Stage && after.Room == before.Room && after.RouteKey.SequenceEqual(before.RouteKey),
            "host loss preserves guest ticket identity");
        host.Pump(70000);
        Check(host.HostStatus == HostLink.Online && host.HostSilenceMs == 0,"host never loses itself");
        Console.WriteLine("PASS active guest host loss, leader-only recovery and ticket retention");
    }
}
