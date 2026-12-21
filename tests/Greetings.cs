using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void Greetings()
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        var key = Guid.NewGuid();
        using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        var field = typeof(PoseSession).GetField("socket",BindingFlags.Instance | BindingFlags.NonPublic);
        var receiver = (Socket)field.GetValue(host);
        var sender = (Socket)field.GetValue(guest);
        byte[] Take()
        {
            var packet = new byte[512];
            Check(receiver.Poll(1000000,SelectMode.SelectRead),"greeting sent");
            int length = receiver.Receive(packet);
            Check(length>40 && packet[3]==59,"greeting packet type");
            Array.Resize(ref packet,length);
            return packet;
        }
        const string npc = "Hub/Élodie/商人";
        int calls = 0;
        bool accept = true;
        host.GuestGreeting = (id,identity,frame) =>
        {
            Check(id==guest.LocalId && identity==npc &&
                frame.Sequence==host.Tracks[id].Latest.Sequence,"exact NPC reference and host pose");
            calls++;
            return accept;
        };
        Check(!guest.Greet(npc,0),"cannot greet without tracking");
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.Publish(Frame(1,20));
        Check(!host.Greet(npc,20) && !guest.Greet(null,20) && !guest.Greet(" ",20) &&
            !guest.Greet("npc\0id",20) && !guest.Greet("\ud800",20) && !guest.Greet(new string('商',65),20),
            "guest-only bounded strict UTF-8 reference");
        Check(guest.Greet(npc,20) && !guest.Greet(npc,21),"Hub greeting and local throttle");
        var original = Take();
        using var stranger = new UdpClient(bind);
        stranger.Send(original,original.Length,host.LocalEndpoint);
        var invalid = (byte[])original.Clone();
        invalid[40] = 255;
        sender.SendTo(invalid,host.LocalEndpoint);
        Pump(host,40);
        Check(calls==0,"wrong route and invalid UTF-8 ignored");
        guest.Pump(115);
        Pump(host,125);
        Check(calls==1,"retry recovers dropped first greeting");
        guest.Pump(210);
        Pump(host,220);
        Check(calls==1,"duplicate delivery cannot trigger another greeting");
        guest.Publish(Frame(2,230));
        PosePacket.Write(original,32,230);
        sender.SendTo(original,host.LocalEndpoint);
        Pump(host,240);
        Check(calls==1,"host independently throttles newer requests");
        Check(!guest.Greet(npc,610),"stale local pose");
        sender.SendTo(original,host.LocalEndpoint);
        Pump(host,620);
        Check(calls==1,"stale host tracking cannot grant a retry");

        host.StartCampaign(11,650);
        Pump(guest,660);
        Check(!guest.Greet(npc,660),"no greeting during travel");
        host.ConfirmLayout(73);
        guest.ConfirmLayout(73);
        guest.Pump(670);
        Pump(host,680);
        Pump(guest,690);
        guest.Publish(Frame(3,700));
        host.AllowInteraction = _ => false;
        Check(guest.Greet(npc,700),"facility request");
        Pump(host,710);
        host.AllowInteraction = null;
        guest.Pump(800);
        Pump(host,810);
        Check(calls==1,"denied greeting cannot become valid on retry");
        guest.AllowInteraction = _ => false;
        guest.Publish(Frame(4,1250));
        Check(!guest.Greet(npc,1250),"guest interaction gate");
        guest.AllowInteraction = null;
        accept = false;
        Check(guest.Greet(npc,1250),"send for NPC-specific decision");
        Pump(host,1260);
        accept = true;
        guest.Pump(1350);
        Pump(host,1360);
        Check(calls==2,"failed NPC proximity check consumed once");

        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(1,0,Life.Down,30000)),"down before greeting");
        Pump(guest,1400);
        guest.Publish(Frame(5,1800));
        Check(!guest.Greet(npc,1800),"downed guest cannot greet");
        Pump(host,1810);
        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(2,1)),"revive before greeting");
        Pump(guest,1830);
        guest.Publish(Frame(6,1900));
        Pump(host,1910);
        Check(guest.Greet(npc,1920),"standing guest can request again");
        var late = Take();
        PosePacket.Write(late,36,1);
        sender.SendTo(late,host.LocalEndpoint);
        Pump(host,1930);
        Check(calls==2,"pre-revive health revision refused on a newer pose");

        guest.Publish(Frame(7,2500));
        Pump(host,2510);
        Check(guest.Greet(npc,2520),"queue before disconnect");
        var delayed = Take();
        Pump(host,5600);
        Check(host.Parked(guest.LocalId),"parked before late input");
        // Simulate a resumed clock barely beyond the old pose. The old packet
        // would still meet the ordinary freshness bound on the new route.
        guest.Publish(Frame(8,2510));
        Pump(host,5610);
        Pump(guest,5620);
        Pump(host,5630);
        guest.Publish(Frame(9,2520));
        Pump(host,5640);
        Check(host.Tracks.ContainsKey(guest.LocalId),"guest resumed");
        sender.SendTo(delayed,host.LocalEndpoint);
        Pump(host,5650);
        Check(calls==2,"unseen old input cannot run after reconnect");
        guest.Publish(Frame(10,5700));
        Check(guest.Greet(npc,5700),"new live pose can greet after reconnect");
        Pump(host,5710);
        guest.Pump(5810);
        Pump(host,5820);
        Check(calls==3,"new greeting accepted once after reconnect");

        using var range = new PoseSession(key,12,bind) { CampaignEnabled=true };
        using var visitor = new PoseSession(key,12,bind,range.LocalEndpoint) { CampaignEnabled=true };
        visitor.Publish(Frame(1,10));
        Pump(range,20);
        range.StartSandbox(4,30);
        Pump(visitor,40);
        range.ConfirmLayout(98);
        visitor.ConfirmLayout(98);
        visitor.Pump(50);
        Pump(range,60);
        Pump(visitor,70);
        visitor.Publish(Frame(2,80));
        Check(visitor.Playing && visitor.Sandbox && !visitor.Greet(npc,80),"sandbox excludes greetings");
        Console.WriteLine("PASS Hub and facility greetings, loss, route checks, life, replay, reconnect and sandbox");
    }
}
