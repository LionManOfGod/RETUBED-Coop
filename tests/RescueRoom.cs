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
        // Each actor can be absent, trapped, released or leaving. Verify all
        // 4^5 legal combinations and reject every non-nested set of masks.
        int combinations = 0;
        for (uint k=0;k<32;k++)
        for (uint f=0;f<32;f++)
        for (uint l=0;l<32;l++)
        {
            var value = new CaptiveSnapshot(k,f,l);
            bool valid = (k & f)==f && (f & l)==l;
            Check(value.Valid(31)==valid,"departure requires a released and known captive");
            if (!valid) continue;
            combinations++;
            Check(value.Valid(k) && (value.Bits & 0x00ff80ffu)==0 &&
                ((value.Bits>>10)&31u)==l,"leaving mask uses only bits 10 through 14");
            var decoded = CaptiveSnapshot.FromCounts(value.Bits | 0x00c800c8u);
            Check(decoded.Known==k && decoded.Freed==f && decoded.Leaving==l,
                "captive states round trip independently of both counts");
        }
        Check(combinations==1024 && new CaptiveSnapshot(31,31).Leaving==0,
            "five independent actors and backwards-compatible constructor");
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
        CaptiveSnapshot last = default;
        uint lastWord = 0, lastDoorSequence = 0;
        void Observe(byte[] bytes,int offset,int count,CaptiveSnapshot captives)
        {
            Check(count==1 && bytes[offset]==0,"closed door independent of NPC state");
            lastWord = PosePacket.Read(bytes,36);
            lastDoorSequence = PosePacket.Read(bytes,32);
            last = captives;
            reports++;
        }
        void Snapshot(PoseSession peer,long at,uint known,uint freed,bool? canned,uint bits,uint leaving=0)
        {
            int before = reports;
            host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(known,freed,leaving));
            WaitFor(peer,at,()=>reports>before,"received door snapshot");
            Check(reports==before+1 && last.Known==known && last.Freed==freed && last.Leaving==leaving && last.Canned==canned &&
                lastWord==bits,"exact captive masks and nullable Canned state");
        }
        guest.DoorsReceived += Observe;
        Enter(300,97);
        Snapshot(guest,350,0,0,null,0);
        Snapshot(guest,360,1,0,false,0x100);
        Snapshot(guest,370,1,1,true,0x300);
        Snapshot(guest,380,1,1,true,0x700,1);
        Snapshot(guest,390,0x15,0x11,true,0x8a004700,0x11); // Hoarding and Canned, Pocket still trapped
        host.PullExit(400,handle:7);
        host.Pump(400);
        WaitFor(guest,410,()=>guest.StageNumber==3,"next stage loaded");
        Check(calls==2 && !host.RescueRoomEligible && !guest.RescueRoomEligible && guest.TravelExit==7 &&
            guest.StarterRoomEligible && guest.RoomEligibility==0x0a && host.RoomEligibility==0x0a &&
            guest.CampaignOptions==options,"next stage can disable rescue without a route change");
        Enter(450,98);
        Snapshot(guest,500,0,0,null,0);
        uint priorSequence = lastDoorSequence;
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(1,1)); // Canned ineligible
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(4,0)); // Pocket ineligible
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(2,8)); // different known actor
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x20,0)); // out of range
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x0a,0x80000000));
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x0a,8,2)); // Starter trapped
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x0a,8,0x20));
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x0a,8,0x80000000));
        Snapshot(guest,510,0x0a,8,null,0x45002000,8);
        Check(lastDoorSequence==priorSequence+1,"invalid producer masks never consume a sequence");
        Snapshot(guest,520,0x0a,0x0a,null,0x55002800,0x0a);
        next = 0x1f;
        host.PullExit(550,handle:8);
        host.Pump(550);
        WaitFor(guest,560,()=>guest.StageNumber==4,"later stage loaded");
        Check(calls==3 && host.RescueRoomEligible && guest.RescueRoomEligible && guest.TravelExit==8 &&
            host.RoomEligibility==0x1f && guest.RoomEligibility==0x1f && guest.StarterRoomEligible,
            "later stage can enable rescue");
        Enter(600,99);
        Snapshot(guest,650,0x0d,0,false,0x06000100);
        Snapshot(guest,660,0x0d,5,true,0x26000300); // Canned and Pocket freed, Fashion trapped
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
        host.PublishDoors(new byte[1],captives:new CaptiveSnapshot(0x0d,5,4));
        WaitFor(returning,4315,()=>returning.Rejected>rejected,"pre-confirmation snapshot rejected");
        Check(!returning.Playing && reports==beforeReturn,"rejoin still waiting for health");
        Check(host.PublishHealth(ticket.Player,new HealthSnapshot(1,90)),"confirm rejoining guest");
        WaitFor(returning,4320,()=>returning.Playing,"rejoin complete");
        Check(reports==beforeReturn,"door snapshot cannot activate a rejoining guest");
        // The first accepted snapshot must distinguish a released merchant behind a closed
        // door from the other trapped merchant, even though Canned is already free.
        Snapshot(returning,4400,0x0d,5,true,0x26001300,4);
        Snapshot(returning,4410,0x0d,5,true,0x26001300,4);
        Snapshot(returning,4420,0x0d,0x0d,true,0x66001700,5);
        returning.DoorsReceived -= Observe;
        int boundaryReports = 0, boundaryLocks = 0;
        returning.DoorsReceived += (bytes,offset,count,captives) =>
        {
            Check(PosePacket.Read(bytes,36)==0xffa07f00u && count==PoseSession.MaxDoors && offset==44 &&
                bytes[offset+count-1]==3 && captives.Known==31 && captives.Freed==31 && captives.Leaving==31 && captives.Canned==true,
                "all five departure bits fit with the last native door");
            boundaryReports++;
        };
        returning.CoinLocksReceived += (bytes,offset,count) =>
        {
            Check(offset==44+PoseSession.MaxDoors && count==PoseSession.MaxCoinLocks && PosePacket.Read(bytes,offset)==25 &&
                PosePacket.Read(bytes,offset+4*(PoseSession.MaxCoinLocks-1))==0x80000032u,"last native coin lock is intact");
            boundaryLocks++;
        };
        var doorFlags = new byte[PoseSession.MaxDoors];
        doorFlags[PoseSession.MaxDoors-1] = 3;
        var payments = new uint[PoseSession.MaxCoinLocks];
        payments[0] = 25;
        payments[PoseSession.MaxCoinLocks-1] = 0x80000032u;
        host.PublishDoors(doorFlags,payments,new CaptiveSnapshot(31,31,31));
        WaitFor(returning,4430,()=>boundaryReports>0,"maximum type 10 received");
        Check(boundaryReports==1 && boundaryLocks==1,"maximum snapshot delivered once");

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
        void VerifyDoorWire(PoseSession receiver,uint eligible)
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
            CaptiveSnapshot state = default;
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
                var data = new byte[44+PoseSession.MaxDoors+4*PoseSession.MaxCoinLocks];
                PosePacket.WriteHeader(data,session.ToByteArray(),address,10,10);
                PosePacket.Write(data,32,seq);
                PosePacket.Write(data,36,bits | (uint)(PoseSession.MaxCoinLocks<<16));
                PosePacket.Write(data,40,(uint)PoseSession.MaxDoors);
                data[44+PoseSession.MaxDoors-1] = end;
                PosePacket.Write(data,data.Length-4,0x80000032u);
                int callbacks = doors;
                long good = receiver.Accepted, bad = receiver.Rejected;
                sender.Send(data,data.Length-trim,receiver.LocalEndpoint);
                WaitFor(receiver,30,()=>receiver.Accepted+receiver.Rejected>good+bad,"door frame received");
                Check(receiver.Accepted-good==(accept ? 1 : 0) && receiver.Rejected-bad==(accept ? 0 : 1) &&
                    doors==callbacks+(accept ? 1 : 0) && coins==doors,"no callbacks on rejected door frames");
            }
            Frame10(1,0,true);
            Check(state.Known==0 && state.Freed==0 && state.Leaving==0 && state.Canned==null,"room roll unknown");
            Frame10(2,0x100,(eligible & 1)!=0);
            if ((eligible & 1)==0)
            {
                Frame10(3,0x300,false);
                Frame10(3,0x700,false); // complete Canned departure in an ineligible stage
                Frame10(3,0x01000000,false); // Starter ineligible
                Frame10(3,0x88000000,false); // Hoarding ineligible
                Check(state.Known==0 && state.Freed==0 && state.Leaving==0 && state.Canned==null,"ineligible identities rejected");
                if (eligible==0)
                {
                    Frame10(3,0x66000000,false);
                    Frame10(3,0x66003000,false); // no merchant state on a sandbox or empty route
                    Frame10(3,0,true);
                    return;
                }
                Frame10(3,0x06000000,true);
                Check(state.Known==12 && state.Freed==0 && state.Leaving==0 && state.Canned==null,"both Offices actors trapped");
                Frame10(4,0x24000000,false); // Fashion known cannot release Pocket
                Frame10(4,0x46001000,false); // Pocket cannot leave on Fashion's release
                Frame10(4,0x46000000,true);
                Check(state.Known==12 && state.Freed==8 && state.Canned==null,"Fashion released first");
                Frame10(4,0x26000000,false);
                Frame10(2,0x06000000,false);
                Check(state.Freed==8,"stale and duplicate masks do not replace Fashion");
                Frame10(5,0x46002000,true);
                Check(state.Leaving==8 && state.Freed==8,"only Fashion leaves");
                Frame10(5,0x46000000,false); // delayed duplicate without departure
                Frame10(4,0x06000000,false);
                Check(state.Leaving==8,"stale snapshots cannot undo a departure");
                Frame10(6,0x66002000,true);
                Check(state.Known==12 && state.Freed==12 && state.Leaving==8 && state.Canned==null,"Pocket free but still present");
                return;
            }
            Check(state.Canned==false,"confirmed trapped actor");
            Frame10(5,0x200,false);
            for (int bit=10;bit<=14;bit++) Frame10(5,0x0f000100u | (1u<<bit),false); // known but trapped
            Frame10(5,0xff00ff00,false); // bit 15 remains reserved even with all actors leaving
            Frame10(5,0x80000000,false); // Hoarding freed without known
            Frame10(5,0x10000200,false); // neither Canned nor Starter known
            Frame10(5,0x301,false); // a reserved bit
            Frame10(5,0x10300,false); // one coin lock too many
            Frame10(5,0x300,false,address:hub);
            Frame10(5,0x300,false,end:4);
            Frame10(5,0x300,false,trim:4);
            Check(state.Canned==false,"malformed release does not replace trapped actor");
            Frame10(5,0x300,true); // skipped first release, same sequence as rejected datagrams
            Frame10(4,0x100,false);
            Frame10(5,0,false);
            Check(state.Canned==true,"delayed trapped state cannot revert release");
            Frame10(6,0x700,false,address:hub);
            Frame10(6,0x700,true);
            Check(state.Leaving==1 && state.Canned==true,"Canned departure independent of merchant bits");
            Frame10(7,0xff007f01,false); // a reserved bit and all leaving
            Frame10(7,0xff017f00,false); // 201 locks and all leaving
            Frame10(7,0xff007f00,true);
            Check(state.Known==31 && state.Freed==31 && state.Leaving==31 && state.Canned==true,"maximum raw type 10 masks");
        }
        VerifyDoorWire(client,0x1f);
        foreach (var (route,mask) in new[]{(options,0u),(0x80000000u,0u),(options,0x0cu),(1u,0x0cu),(1u,0x1fu)})
        {
            using var other = new PoseSession(session,hub,local,(IPEndPoint)sender.Client.LocalEndPoint) { CampaignEnabled=true };
            var load = new byte[48];
            PosePacket.WriteHeader(load,session.ToByteArray(),hub,9,10);
            PosePacket.Write(load,32,1u | (mask<<8));
            PosePacket.Write(load,36,777);
            PosePacket.Write(load,44,route);
            sender.Send(load,load.Length,other.LocalEndpoint);
            WaitFor(other,10,()=>other.CampaignSeed.HasValue,"independent door route loaded");
            VerifyDoorWire(other,mask);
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
        Console.WriteLine("PASS independent merchant releases, Canned state and maximum type 10 cold return");
        Console.WriteLine("PASS rescue door state, malformed frames, locked-room capacity and cold return");
        Console.WriteLine("PASS rescue room stage capture, travel retries, advance, recovery and fresh guest generation");
    }
}
