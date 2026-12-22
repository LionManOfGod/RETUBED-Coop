using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RescueRoom()
    {
        const uint build = 1234, hub = build ^ 0x434F4F50u, options = CampaignRoute.Shuffled | 1u;
        var session = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var local = new IPEndPoint(IPAddress.Loopback,0);
        void WaitFor(PoseSession peer,long now,Func<bool> ready,string proof)
        {
            Check(SpinWait.SpinUntil(() => { peer.Pump(now); return ready(); },1000),proof);
        }

        int calls = 0;
        bool next = true;
        using var host = new PoseSession(session,hub,local) {
            CampaignEnabled=true, CaptureRescueRoom=()=> { calls++; return next; }
        };
        host.SetProfile(Guid.NewGuid());
        PoseSession Client()
        {
            var peer = new PoseSession(session,hub,local,host.LocalEndpoint) {
                CampaignEnabled=true, CaptureRescueRoom=()=>throw new Exception("guest sampled local rescue flag")
            };
            peer.SetProfile(profile);
            return peer;
        }
        using var guest = Client();
        guest.Publish(Frame(1,10));
        guest.Pump(10);
        WaitFor(host,20,()=>host.Tracks.ContainsKey(guest.LocalId) && host.ProfilesReady,"registered rescue guest");
        var recovery = Guid.NewGuid();
        host.StartCampaign(777,30,options,recovery,2);
        next = false;
        WaitFor(guest,40,()=>guest.CampaignSeed.HasValue,"restored stage load");
        Check(calls==1 && host.RescueRoomEligible && guest.RescueRoomEligible && guest.RecoveryKey==recovery &&
            guest.StageNumber==2 && guest.CampaignOptions==options,"restored eligibility before generation");
        long accepted = guest.Accepted;
        host.Pump(240);
        WaitFor(guest,250,()=>guest.Accepted>accepted,"retransmitted load received");
        Check(calls==1 && guest.RescueRoomEligible,"retry retains original stage decision");

        void Enter(long now,uint layout)
        {
            host.ConfirmLayout(layout);
            guest.ConfirmLayout(layout);
            guest.Pump(now);
            WaitFor(host,now+10,()=>host.Playing,"host accepted layout");
            WaitFor(guest,now+20,()=>guest.Playing,"guest started play");
            guest.Publish(Frame((uint)now,(uint)now+30));
            WaitFor(host,now+40,()=>host.Tracks.ContainsKey(guest.LocalId),"guest entered rescued stage");
        }
        Enter(300,97);
        host.PullExit(400,handle:7);
        host.Pump(400);
        WaitFor(guest,410,()=>guest.StageNumber==3,"next stage loaded");
        Check(calls==2 && !host.RescueRoomEligible && !guest.RescueRoomEligible && guest.TravelExit==7 &&
            guest.CampaignOptions==options,"next stage can disable rescue without a route change");
        Enter(450,98);
        next = true;
        host.PullExit(550,handle:8);
        host.Pump(550);
        WaitFor(guest,560,()=>guest.StageNumber==4,"later stage loaded");
        Check(calls==3 && host.RescueRoomEligible && guest.RescueRoomEligible && guest.TravelExit==8,
            "later stage can enable rescue");
        Enter(600,99);
        next = false; // NPC freed after generation. A fresh process must still rebuild the same room.
        var ticket = guest.CaptureGuestTicket(build,0,4,"facility",123);
        Check(ticket != null && ticket.Stage==4 && ticket.Options==options,"ticket retains stage and route");
        host.Pump(4000);
        Check(host.Parked(guest.LocalId),"original rescuer parked");
        using var returning = Client();
        returning.BeginRejoin(ticket,4010);
        Check(!returning.RejoinConfirmed && !returning.RescueRoomEligible,"ticket alone does not grant rescue");
        returning.Pump(4010);
        WaitFor(host,4020,()=> { returning.Pump(4030); return returning.RejoinConfirmed; },"initial return proof");
        Check(returning.RescueRoomEligible && !returning.Playing && calls==3,"same room before rejoin generation");
        returning.CheckLoadedFacility(99,4040);
        returning.Pump(4040);
        WaitFor(host,4050,()=> { returning.Pump(4060); return returning.RejoinLayoutVerified; },"post-load return proof");
        Check(returning.RescueRoomEligible && calls==3,"gear mask does not replace stage eligibility");

        using var sender = new UdpClient(local);
        using var client = new PoseSession(session,hub,local,(IPEndPoint)sender.Client.LocalEndPoint) { CampaignEnabled=true };
        void Control(uint word,uint route,bool accept)
        {
            byte[] data = new byte[48];
            PosePacket.WriteHeader(data,session.ToByteArray(),hub,9,10);
            PosePacket.Write(data,32,word);
            PosePacket.Write(data,36,777);
            PosePacket.Write(data,44,route);
            long good = client.Accepted, bad = client.Rejected;
            sender.Send(data,data.Length,client.LocalEndpoint);
            WaitFor(client,10,()=>client.Accepted+client.Rejected>good+bad,"received travel control");
            Check(client.Accepted-good==(accept ? 1 : 0) && client.Rejected-bad==(accept ? 0 : 1),
                "strict stage decision on travel control");
        }
        Control(0x101,0x80000000u,false); // no rescue in sandbox
        Control(0x101,0xc0000000u,false); // mixed shuffle and sandbox
        Control(1,0x80000001u,false); // sandbox with route data
        Control(0x201,options,false); // reserved phase bit
        Control(0x101,options,true);
        Control(1,options,false); // changed decision on the same Load
        Control(0x104,options,false); // flagged Reject must not poison this stage
        Control(0x101,options,true);
        Check(client.RescueRoomEligible && !client.TravelFailed,"invalid controls preserve the frozen decision");
        Console.WriteLine("PASS rescue room stage capture, travel retries, advance, recovery and fresh guest generation");
    }
}
