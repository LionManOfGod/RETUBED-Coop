using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RetainedDeadline()
    {
        var key = Guid.NewGuid();
        var profile = Guid.NewGuid();
        const uint build = 111, hub = build ^ 0x434F4F50u;
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,hub,bind) { CampaignEnabled=true };
        using var first = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var fresh = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        host.SetProfile(Guid.NewGuid());
        first.SetProfile(profile);
        fresh.SetProfile(profile);
        first.Publish(Frame(1,10));
        first.Pump(10);
        Pump(host,20);
        host.StartCampaign(123,30);
        Pump(first,40);
        host.ConfirmLayout(90);
        first.ConfirmLayout(90);
        first.Pump(50);
        Pump(host,60);
        Pump(first,70);
        var pose = Frame(2,80);
        first.Publish(pose);
        var look = new Appearance { Height = 1.7f };
        look.Worn[0] = 42;
        look.WearTokens[0] = 5;
        look.Worn[3] = 43;
        look.WearTokens[3] = 6;
        first.PublishLook(look,0);
        Pump(host,100);
        var ticket = first.CaptureGuestTicket(build,0,0,"level",124);
        first.Dispose();
        int drops = 0, cleared = 0, teleports = 0;
        host.DropWearable = (_,slot,_,_,_) => { if (slot == 0) return false; drops++; return true; };
        fresh.RemoveWearable = (token,sequence) => { Check(token == 6,"only confirmed belt removed"); cleared++; };
        fresh.RestorePosition = (_,_) => teleports++;
        // Route a spare, authenticated guest through a lossy loopback relay.
        // Its probe must never move the host endpoint or start gameplay.
        using (var relay = new UdpClient(bind))
        using (var retry = new PoseSession(key,hub,bind,(IPEndPoint)relay.Client.LocalEndPoint) { CampaignEnabled=true })
        {
            relay.Client.ReceiveTimeout = 1500;
            var endpoint = (IPEndPoint)relay.Client.LocalEndPoint;
            retry.SetProfile(profile);
            int port = ticket.Port;
            ticket.Port = endpoint.Port;
            retry.BeginRejoin(ticket,4000);
            ticket.Port = port;
            byte[] Read()
            {
                IPEndPoint sender = null;
                return relay.Receive(ref sender);
            }
            void Forward(byte[] data,IPEndPoint to) => relay.Send(data,data.Length,to);
            void Request(long now)
            {
                retry.Pump(now);
                Forward(Read(),host.LocalEndpoint);
                Pump(host,now+10);
            }
            Request(4000);
            Forward(Read(),retry.LocalEndpoint);
            Pump(retry,4020);
            retry.CheckLoadedFacility(90,4100);
            Request(4100);
            var header = Read();
            var a = Read();
            var b = Read();
            Check(header[3] == 53 && a[3] == 54 && b[3] == 54,"two retained pages");
            Forward(a,retry.LocalEndpoint);
            Forward(a,retry.LocalEndpoint);
            Forward(header,retry.LocalEndpoint);
            b[44] ^= 1;
            Forward(b,retry.LocalEndpoint);
            Pump(retry,4120);
            Check(!retry.RejoinLayoutVerified && !retry.TravelFailed && !retry.Playing,
                "duplicate and damaged page cannot replace the missing belt");
            Request(4600);
            Read(); // Lose repeated header.
            Read(); // Lose the already accepted page.
            Forward(Read(),retry.LocalEndpoint);
            Pump(retry,4620);
            Check(retry.RejoinLayoutVerified && !retry.Playing && host.RouteChanges == 0 &&
                host.Parked(ticket.Player),"retry fills the missing slot without attaching a route");
        }
        fresh.BeginRejoin(ticket,29000);
        fresh.Pump(29000);
        Pump(host,29010);
        Pump(fresh,29020);
        fresh.CheckLoadedFacility(90,29030);
        fresh.Pump(29030);
        Pump(host,29040);
        Pump(fresh,29050);
        Check(fresh.RejoinLayoutVerified && drops == 0,"equipment verified inside grace");
        void Track(long now)
        {
            fresh.TrackRejoin(now,pose.Head,pose.LeftHand,pose.RightHand);
            Pump(host,now+10);
            Pump(fresh,now+20);
            Pump(host,now+30);
        }
        Track(29400);
        Track(29600);
        Check(teleports == 1 && host.Parked(ticket.Player) && drops == 0,"initial ack before deadline");
        Track(30100);
        Check(host.Parked(ticket.Player) && drops == 1 && cleared == 1,"new receipts supersede early ack");
        Track(30300);
        Check(host.PublishHealth(ticket.Player,new HealthSnapshot(3,73)),"route live after new ack");
        Pump(fresh,30350);
        var gear = fresh.TakeRetained();
        Check(gear != null && gear[0]?.Token == 5 && gear[3] == null && teleports == 1 &&
            fresh.TakeRetained() == null && drops == 1,"only the declined hat returns");
        // Crash after the accepted anchor and before the first live outfit.
        // The belt is public, but the hat was never spawned in the world.
        var nextTicket = fresh.CaptureGuestTicket(build,0,0,"level",124);
        fresh.Dispose();
        Pump(host,34000);
        Check(host.Parked(ticket.Player),"second loss parks the restarted guest");
        using var again = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        again.SetProfile(profile);
        again.RestorePosition = (_,_) => teleports++;
        again.BeginRejoin(nextTicket,34100);
        again.Pump(34100);
        Pump(host,34110);
        Pump(again,34120);
        again.CheckLoadedFacility(90,34130);
        again.Pump(34130);
        Pump(host,34140);
        Pump(again,34150);
        for (int now=34200; now<=35000 && host.Parked(ticket.Player); now+=200)
        {
            again.TrackRejoin(now,pose.Head,pose.LeftHand,pose.RightHand);
            Pump(host,now+10);
            Pump(again,now+20);
            Pump(host,now+30);
        }
        Check(host.PublishHealth(ticket.Player,new HealthSnapshot(4,73)),"second restart accepted");
        Pump(again,35100);
        var second = again.TakeRetained();
        Check(second != null && second[0]?.Token == 5 && second[3] == null && drops == 1 && teleports == 2,
            "second loss before outfit refresh preserves the private hat without restoring the public belt");
        again.RestoreAppearanceCounters((parts,highest) => {
            Check(highest == 6,"second restart reserves both prior tokens");
            Array.Copy(parts,look.Sequence,3);
        });
        again.Publish(new PoseFrame(again.RejoinSequence+1,again.PacketTime(35200),
            pose.Head,pose.LeftHand,pose.RightHand).WithMovement(PoseFrame.MovementSample));
        look.Worn[0] = look.Worn[3] = 0;
        look.WearTokens[0] = look.WearTokens[3] = 0;
        again.PublishLook(look,0);
        Pump(host,35210);
        Check(host.Looks[ticket.Player].Sequence[0]==2,"fresh empty outfit accepted");
        host.DropWearable = (_,_,_,_,_) => throw new Exception("stale item reached the world");
        Pump(host,65210);
        Check(drops==1 && host.Parked(ticket.Player),"live empty outfit supersedes retained equipment");
        Console.WriteLine("PASS repeated guest restart preserves untransferred gear until the first live outfit");
        Console.WriteLine("PASS guest rejoin crossing equipment deadline retains only untransferred gear");
    }
}
