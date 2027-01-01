using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RouteRecovery()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind,null,PrivateRoom.LoopbackTrial()) { CampaignEnabled=true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint,PrivateRoom.LoopbackTrial()) { CampaignEnabled=true };
        void Host(long t) { Thread.Sleep(15); host.Pump(t); }
        void Guest(long t) { Thread.Sleep(15); guest.Pump(t); }
        int bound = 0;
        host.SetProfile(Guid.NewGuid());
        host.ProfileJoined += (_,_) => bound++;
        var profile = Guid.NewGuid();
        guest.SetProfile(profile);
        const uint build = 20u ^ 0x434F4F50u;
        GuestTicket Ticket() => guest.CaptureGuestTicket(build, 0, 0, "facility", -123);
        Check(Ticket() == null, "no return ticket for a Hub");
        guest.Publish(Frame(1,10));
        guest.Pump(10);
        Host(20);
        Check(bound==1 && host.ProfilesReady,"profile registered before departure");
        host.StartCampaign(501,30);
        Guest(40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Host(60);
        Guest(70);
        guest.Publish(Frame(2,80));
        Host(90);
        host.Publish(Frame(2,90));
        Guest(90);
        var ticket = Ticket();
        Check(ticket != null && ticket.Profile == profile && ticket.Session == key &&
            ticket.Player == guest.LocalId && ticket.Leader == host.LocalId && ticket.Layout == 97 &&
            ticket.Seed == 501 && ticket.Stage == 0 && ticket.Port == host.LocalEndpoint.Port &&
            ticket.Room == (20u ^ 0x43414D50u) && host.CaptureGuestTicket(build,0,0,"facility",-123) == null,
            "only the guest captures the active facility");
        ticket.RouteKey[0] ^= 1;
        Check(ticket.RouteKey[0] != Ticket().RouteKey[0], "ticket cannot change live key");
        ticket = Ticket();
        var original = guest.LocalEndpoint;
        Guest(6089);
        Check(original.Equals(guest.LocalEndpoint),"no premature socket renewal");
        Host(6090);
        Guest(6090);
        Check(!original.Equals(guest.LocalEndpoint) && host.Parked(guest.LocalId),"guest port changed while parked");

        // A different endpoint can request a challenge but cannot supply a valid response.
        using var other = new UdpClient(bind);
        var room = 20u ^ 0x43414D50u;
        var sample = new PosePacket(guest.LocalId,Frame(3,6100));
        var packet = new byte[PosePacket.Maximum];
        Check(sample.Encode(packet,key.ToByteArray(),room),"route fixture");
        other.Send(packet,sample.Length,host.LocalEndpoint);
        Host(6110);
        other.Client.ReceiveTimeout = 1000;
        IPEndPoint sender = null;
        var challenge = Next(other, ref sender);
        Check(challenge.Length==48 && challenge[3]==48,"separate challenge for changed route");
        var reply = new byte[64];
        PosePacket.WriteHeader(reply,key.ToByteArray(),room,49,guest.LocalId);
        other.Send(reply,reply.Length,host.LocalEndpoint);
        Host(6120);
        Check(host.RouteChanges==0 && host.Parked(guest.LocalId),"wrong response leaves anchor intact");

        int returns = 0;
        guest.RestorePosition = (_,_) => returns++;
        guest.Publish(Frame(4,7000));
        Host(7010);
        Guest(7020);
        Host(7030);
        Check(host.RouteChanges==1 && host.Parked(guest.LocalId),"new endpoint still requires position sync");
        guest.Publish(Frame(5,7040));
        Host(7050);
        Guest(7060);
        Host(7070);
        guest.Publish(Frame(6,7080));
        Host(7090);
        Check(host.Tracks.ContainsKey(guest.LocalId) && returns==1 && bound==1,"return to original guest account");
        host.PullExit(7100,handle:2);
        Host(7110);
        Guest(7120);
        Check(guest.StageNumber==1 && !guest.Playing,"travel follows the new endpoint");
        Check(Ticket() == null, "no return ticket during travel");
        host.ConfirmLayout(98);
        guest.ConfirmLayout(98);
        guest.Pump(7130);
        Host(7140);
        Guest(7150);
        Check(host.Playing && guest.Playing,"both peers enter next level");
        var current = Ticket();
        Check(current.Stage == 1 && current.Room != ticket.Room && current.Layout == 98,
            "next facility has a separate ticket");

        // Preserve the same player, account and route key across real travel.
        // Both probes target an occupied, parked seat in the second facility.
        guest.Publish(Frame(7,7160));
        Host(7170);
        const long probeAt = 7200 + RemoteTrack.TimeoutMs;
        Host(probeAt - 30);
        Check(host.Parked(ticket.Player) && host.Playing && host.StageNumber == 1 &&
            ticket.Player == current.Player && ticket.RouteKey.SequenceEqual(current.RouteKey),
            "same player parked in the second facility");
        using var stale = new PoseSession(key,20,bind,host.LocalEndpoint,PrivateRoom.LoopbackTrial()) { CampaignEnabled=true };
        using var fresh = new PoseSession(key,20,bind,host.LocalEndpoint,PrivateRoom.LoopbackTrial()) { CampaignEnabled=true };
        stale.SetProfile(profile);
        fresh.SetProfile(profile);
        stale.BeginRejoin(ticket,probeAt);
        fresh.BeginRejoin(current,probeAt);
        stale.Pump(probeAt);
        fresh.Pump(probeAt);
        Host(probeAt + 10);
        Thread.Sleep(15);
        stale.Pump(probeAt + 20);
        fresh.Pump(probeAt + 20);
        Check(!stale.RejoinConfirmed && fresh.RejoinConfirmed && fresh.AnchorSequence == 7 &&
            host.Parked(ticket.Player) && host.RouteChanges == 1 && bound == 1,
            "previous facility ticket denied while current ticket confirms the same parked player");
        Console.WriteLine("PASS N1.03 previous floor refused and current floor accepted at pose 7, one profile binding");
        Console.WriteLine("PASS guest port renewal, private route confirmation, position restore and level travel");
    }
}
