using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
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
        uint next = 0x15; // Canned, Pocket and Hoarding
        using var host = new PoseSession(session,hub,local) {
            CampaignEnabled=true, CaptureRoomEligibility=()=> { calls++; return next; }
        };
        host.SetProfile(Guid.NewGuid());
        PoseSession Client()
        {
            var peer = new PoseSession(session,hub,local,host.LocalEndpoint) {
                CampaignEnabled=true, CaptureRoomEligibility=()=>throw new Exception("guest sampled local rescue flag")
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
        next = 0x0a; // Starter and Fashion
        WaitFor(guest,40,()=>guest.CampaignSeed.HasValue,"restored stage load");
        Check(calls==1 && host.RescueRoomEligible && guest.RescueRoomEligible && guest.RecoveryKey==recovery &&
            host.RoomEligibility==0x15 && guest.RoomEligibility==0x15 && !guest.StarterRoomEligible &&
            guest.StageNumber==2 && guest.CampaignOptions==options,"restored eligibility before generation");
        long accepted = guest.Accepted;
        host.Pump(240);
        WaitFor(guest,250,()=>guest.Accepted>accepted,"retransmitted load received");
        Check(calls==1 && guest.RoomEligibility==0x15 && guest.RescueRoomEligible,"retry retains original stage decision");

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
        int reports = 0;
        bool? last = null;
        void Observe(byte[] bytes,int offset,int count,bool? freed)
        {
            Check(count==1 && bytes[offset]==0,"closed door independent of NPC state");
            last = freed;
            reports++;
        }
        void Snapshot(PoseSession peer,long at,bool? freed)
        {
            int before = reports;
            host.PublishDoors(new byte[1],rescueFreed:freed);
            WaitFor(peer,at,()=>reports>before,"received door snapshot");
            Check(reports==before+1 && last==freed,"exact nullable NPC state");
        }
        guest.DoorsReceived += Observe;
        Enter(300,97);
        Snapshot(guest,350,null);
        Snapshot(guest,360,false);
        Snapshot(guest,370,true);
        Snapshot(guest,380,true);
        host.PullExit(400,handle:7);
        host.Pump(400);
        WaitFor(guest,410,()=>guest.StageNumber==3,"next stage loaded");
        Check(calls==2 && !host.RescueRoomEligible && !guest.RescueRoomEligible && guest.TravelExit==7 &&
            guest.StarterRoomEligible && guest.RoomEligibility==0x0a && host.RoomEligibility==0x0a &&
            guest.CampaignOptions==options,"next stage can disable rescue without a route change");
        Enter(450,98);
        Snapshot(guest,500,null);
        next = 0x1f;
        host.PullExit(550,handle:8);
        host.Pump(550);
        WaitFor(guest,560,()=>guest.StageNumber==4,"later stage loaded");
        Check(calls==3 && host.RescueRoomEligible && guest.RescueRoomEligible && guest.TravelExit==8 &&
            host.RoomEligibility==0x1f && guest.RoomEligibility==0x1f && guest.StarterRoomEligible,
            "later stage can enable rescue");
        Enter(600,99);
        Snapshot(guest,650,false);
        Snapshot(guest,660,true);
        var anchor = host.Tracks[guest.LocalId];
        var pose = anchor.Latest;
        next = 0; // NPC freed after generation. A fresh process must still rebuild the same room.
        var ticket = guest.CaptureGuestTicket(build,0,4,"facility",123);
        Check(ticket != null && ticket.Stage==4 && ticket.Options==options,"ticket retains stage and route");
        host.Pump(4000);
        Check(host.Parked(guest.LocalId),"original rescuer parked");
        using var returning = Client();
        int beforeReturn = reports, restores = 0;
        returning.DoorsReceived += Observe;
        returning.RestorePosition = (_,_)=>restores++;
        returning.BeginRejoin(ticket,4010);
        Check(!returning.RejoinConfirmed && returning.RoomEligibility==0,"ticket alone does not grant rescue");
        returning.Pump(4010);
        WaitFor(host,4020,()=> { returning.Pump(4030); return returning.RejoinConfirmed; },"initial return proof");
        Check(returning.RoomEligibility==0x1f && returning.RescueRoomEligible && returning.StarterRoomEligible && !returning.Playing && calls==3,"same room before rejoin generation");
        returning.CheckLoadedFacility(99,4040);
        returning.Pump(4040);
        WaitFor(host,4050,()=> { returning.Pump(4060); return returning.RejoinLayoutVerified; },"post-load return proof");
        Check(returning.RoomEligibility==0x1f && returning.RescueRoomEligible && returning.StarterRoomEligible && calls==3,"gear mask does not replace stage eligibility");

        void Track(long now) => returning.TrackRejoin(now,pose.Head,pose.LeftHand,pose.RightHand);
        Track(4100);
        WaitFor(host,4110,()=> { returning.Pump(4120); return host.RouteChanges==1; },"new rescue route");
        Track(4200);
        WaitFor(host,4210,()=>anchor.NextResume!=0,"anchor offered");
        WaitFor(returning,4220,()=>restores==1,"original position restored");
        WaitFor(host,4230,()=>anchor.ResumedThrough==returning.RejoinSequence,"resume receipt");
        Track(4300);
        WaitFor(host,4310,()=>host.Tracks.ContainsKey(ticket.Player),"guest active after rejoin");
        long rejected = returning.Rejected;
        host.PublishDoors(new byte[1],rescueFreed:true);
        WaitFor(returning,4315,()=>returning.Rejected>rejected,"pre-confirmation snapshot rejected");
        Check(!returning.Playing && reports==beforeReturn,"rejoin still waiting for health");
        Check(host.PublishHealth(ticket.Player,new HealthSnapshot(1,90)),"confirm rejoining guest");
        WaitFor(returning,4320,()=>returning.Playing,"rejoin complete");
        Check(reports==beforeReturn,"door snapshot cannot activate a rejoining guest");
        Snapshot(returning,4400,true); // The first confirmed update still reports release behind a closed door.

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
        Control(0x1001,0x80000000u,false); // merchant-only sandbox
        Control(0x81,options,false); // invalid low phase bit
        Control(0x2001,options,false); // first unknown eligibility bit
        Control(0x80001f01,options,false); // highest unknown plus all valid bits
        Check(!client.CampaignSeed.HasValue && client.RoomEligibility==0,"invalid load leaves room unset");
        Control(0x1f01,options,true);
        Control(1,options,false); // changed decision on the same Load
        for (int bit=0;bit<5;bit++)
            Control(0x1f01u ^ (1u << (8+bit)),options,false); // each frozen flag is independent
        Control(0x1002,options,false);
        Control(0x203,options,false);
        Control(0x104,options,false); // flagged Reject must not poison this stage
        Control(0x1f01,options,true);
        Check(client.RoomEligibility==0x1f && client.RescueRoomEligible && client.StarterRoomEligible &&
            !client.TravelFailed,"invalid controls preserve the frozen decision");
        // Raw frames exercise replay and validation independently of the producer.
        void VerifyDoorWire(PoseSession receiver,bool eligible)
        {
            const uint room = hub ^ 0x43414D50u;
            receiver.ConfirmLayout(88);
            var play = new byte[48];
            PosePacket.WriteHeader(play,session.ToByteArray(),hub,9,10);
            PosePacket.Write(play,32,3);
            PosePacket.Write(play,36,777);
            PosePacket.Write(play,40,88);
            PosePacket.Write(play,44,receiver.CampaignOptions);
            sender.Send(play,play.Length,receiver.LocalEndpoint);
            WaitFor(receiver,20,()=>receiver.Playing,"test door route ready");
            int doors = 0, coins = 0;
            bool? state = null;
            receiver.DoorsReceived += (bytes,offset,count,value) =>
            {
                Check(count==PoseSession.MaxDoors && bytes[offset+count-1]==3,"last door intact");
                doors++;
                state = value;
            };
            receiver.CoinLocksReceived += (bytes,offset,count) =>
            {
                Check(count==PoseSession.MaxCoinLocks && PosePacket.Read(bytes,offset+4*(count-1))==0x80000032u,
                    "last coin lock intact");
                coins++;
            };
            void Frame10(uint seq,uint bits,bool accept,uint address=room,byte end=3,int trim=0)
            {
                var data = new byte[40+PoseSession.MaxDoors+4*PoseSession.MaxCoinLocks];
                PosePacket.WriteHeader(data,session.ToByteArray(),address,10,10);
                PosePacket.Write(data,32,seq);
                PosePacket.Write(data,36,bits | (uint)(PoseSession.MaxDoors | (PoseSession.MaxCoinLocks<<16)));
                data[40+PoseSession.MaxDoors-1] = end;
                PosePacket.Write(data,data.Length-4,0x80000032u);
                int callbacks = doors;
                long good = receiver.Accepted, bad = receiver.Rejected;
                sender.Send(data,data.Length-trim,receiver.LocalEndpoint);
                WaitFor(receiver,30,()=>receiver.Accepted+receiver.Rejected>good+bad,"door frame received");
                Check(receiver.Accepted-good==(accept ? 1 : 0) && receiver.Rejected-bad==(accept ? 0 : 1) &&
                    doors==callbacks+(accept ? 1 : 0) && coins==doors,"no callbacks on rejected door frames");
            }
            Frame10(1,0,true);
            Check(state==null,"room roll unknown");
            Frame10(2,0x100,eligible);
            if (!eligible)
            {
                Frame10(3,0x300,false);
                Check(state==null,"ineligible scene rejects rescue state");
                return;
            }
            Check(state==false,"confirmed trapped actor");
            Frame10(5,0x200,false);
            Frame10(5,0x400,false);
            Frame10(5,0x301,false); // 201 doors
            Frame10(5,0x300,false,address:hub);
            Frame10(5,0x300,false,end:4);
            Frame10(5,0x300,false,trim:4);
            Check(state==false,"malformed release does not replace trapped actor");
            Frame10(5,0x300,true); // skipped first release, same sequence as rejected datagrams
            Frame10(4,0x100,false);
            Frame10(5,0,false);
            Check(state==true,"delayed trapped state cannot revert release");
        }
        VerifyDoorWire(client,true);
        foreach (uint route in new[]{options,0x80000000u})
        {
            using var other = new PoseSession(session,hub,local,(IPEndPoint)sender.Client.LocalEndPoint) { CampaignEnabled=true };
            var load = new byte[48];
            PosePacket.WriteHeader(load,session.ToByteArray(),hub,9,10);
            PosePacket.Write(load,32,1);
            PosePacket.Write(load,36,777);
            PosePacket.Write(load,44,route);
            sender.Send(load,load.Length,other.LocalEndpoint);
            WaitFor(other,10,()=>other.CampaignSeed.HasValue,"ineligible load");
            VerifyDoorWire(other,false);
        }
        // A synthetic host answers the real guest nonce with its own registered test key.
        // A valid proof must not allow a reserved room bit to reach generation.
        using var responder = new UdpClient(local);
        var endpoint = (IPEndPoint)responder.Client.LocalEndPoint;
        using var reader = new PoseSession(session,hub,local,endpoint) { CampaignEnabled=true };
        reader.SetProfile(profile);
        var sample = new GuestTicket {
            Session=session, Profile=profile, Player=11, Leader=10, Build=build, Seed=777, Stage=2,
            Room=456, Layout=321, Options=options, Host=endpoint.Address.ToString(), Port=endpoint.Port,
            RouteKey=new byte[32]
        };
        RandomNumberGenerator.Fill(sample.RouteKey);
        reader.BeginRejoin(sample,10);
        reader.Pump(10);
        responder.Client.ReceiveTimeout = 1000;
        IPEndPoint senderAddress = null;
        var response = responder.Receive(ref senderAddress);
        Check(response.Length==140 && response[3]==52 && PosePacket.Read(response,104)==0 &&
            senderAddress.Equals(reader.LocalEndpoint),"initial room eligibility probe");
        response[3] = 53;
        PosePacket.Write(response,48,25);
        PosePacket.Write(response,52,260);
        void Reply(uint value,bool accept)
        {
            PosePacket.Write(response,104,value);
            var payload = new byte[148];
            Buffer.BlockCopy(response,0,payload,0,108);
            profile.ToByteArray().CopyTo(payload,108);
            PosePacket.Write(payload,124,(uint)sample.Leader);
            PosePacket.Write(payload,128,(uint)(sample.Leader>>32));
            PosePacket.Write(payload,132,sample.Layout);
            PosePacket.Write(payload,136,(uint)sample.Stage);
            PosePacket.Write(payload,140,(uint)sample.Seed);
            PosePacket.Write(payload,144,sample.Options);
            using var mac = new HMACSHA256(sample.RouteKey);
            mac.ComputeHash(payload).CopyTo(response,108);
            long good = reader.Accepted, bad = reader.Rejected;
            responder.Send(response,response.Length,reader.LocalEndpoint);
            WaitFor(reader,20,()=>reader.Accepted+reader.Rejected>good+bad,"received room reply");
            Check(reader.Accepted-good==(accept ? 1 : 0) && reader.Rejected-bad==(accept ? 0 : 1) &&
                reader.RejoinConfirmed==accept && reader.RoomEligibility==(accept ? value : 0u) &&
                reader.AnchorSequence==(accept ? 25u : 0u) && !reader.TravelFailed,
                "strict room eligibility on initial cold reply");
        }
        Reply(0x20,false);
        Reply(0x8000001f,false);
        Reply(0x12,true);
        Check(reader.StarterRoomEligible && !reader.RescueRoomEligible,"merchant-only cold reply");
        Console.WriteLine("PASS stage eligibility across five trapped NPCs, retries and signed cold replies");
        Console.WriteLine("PASS rescue door state, malformed frames, locked-room capacity and cold return");
        Console.WriteLine("PASS rescue room stage capture, travel retries, advance, recovery and fresh guest generation");
    }
}
