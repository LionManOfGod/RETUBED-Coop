using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using RetubedCoop;

static partial class Program
{
    static void SecondDrop()
    {
        const uint build = 95, hub = build ^ 0x434F4F50u;
        var key = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,hub,bind) { CampaignEnabled=true };
        using var owner = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var viewer = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var fresh = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        ulong id = owner.LocalId;
        host.SetProfile(Guid.NewGuid());
        owner.SetProfile(profile);
        fresh.SetProfile(profile);
        viewer.SetProfile(Guid.NewGuid());
        foreach (var guest in new[] { owner,viewer })
        {
            guest.Publish(Frame(1,10));
            guest.Pump(10);
        }
        PumpUntil(host,20,()=>host.Tracks.Count==2 && host.ProfilesReady,"second-drop party admitted");
        host.StartCampaign(123,30);
        host.ConfirmLayout(90);
        foreach (var guest in new[] { owner,viewer })
        {
            PumpUntil(guest,40,()=>guest.CampaignSeed==123,"second-drop campaign offered");
            guest.ConfirmLayout(90);
            guest.Pump(50);
        }
        PumpUntil(host,60,()=>host.Playing,"second-drop campaign started");
        foreach (var guest in new[] { owner,viewer }) PumpUntil(guest,70,()=>guest.Playing,"second-drop party live");

        // Keep the third peer and its host connection live across both outages.
        void Observe(long now)
        {
            viewer.Publish(Frame((uint)now,(uint)now));
            PumpUntil(host,now,()=>host.Tracks.TryGetValue(viewer.LocalId,out var peer) &&
                peer.Latest.Sequence==now,"third player present");
            host.Publish(Frame((uint)now,(uint)now));
            PumpUntil(viewer,now,()=>viewer.Tracks.TryGetValue(host.LocalId,out var live) &&
                live.Latest.Sequence==now,"host remains visible");
        }
        var field = typeof(PoseSession).GetField("socket",BindingFlags.NonPublic | BindingFlags.Instance);
        var sender = (Socket)field.GetValue(host);
        var receiver = (Socket)field.GetValue(viewer);
        byte[] pendingRepair=null;
        byte[] Capture(byte kind,uint expectedSequence=3)
        {
            var bytes = new byte[Appearance.MaxSize];
            for (int i=0;i<64 && receiver.Poll(1000000,SelectMode.SelectRead);i++)
            {
                int length = receiver.Receive(bytes);
                if (length<40 || PosePacket.Read(bytes,32)!=expectedSequence) continue;
                if (kind==50 && bytes[3]==27)
                {
                    pendingRepair = new byte[length];
                    Array.Copy(bytes,pendingRepair,length);
                }
                if (bytes[3]!=kind) continue;
                Array.Resize(ref bytes,length);
                return bytes;
            }
            throw new Exception("Missing host datagram " + kind);
        }
        void Deliver(byte[] data,long now)
        {
            long count = viewer.Accepted + viewer.Rejected;
            sender.SendTo(data,viewer.LocalEndpoint);
            PumpUntil(viewer,now,()=>viewer.Accepted+viewer.Rejected>count,"observer processed delayed packet");
        }

        Observe(80);
        var pose = Frame(2,100);
        owner.Publish(pose);
        PumpUntil(host,100,()=>host.Tracks.TryGetValue(id,out var player) && player.Latest.Sequence==2,
            "original guest pose");
        PumpUntil(viewer,100,()=>viewer.Tracks.ContainsKey(id),"observer sees guest");
        var look = new Appearance { Height=1.7f };
        look.Worn[0]=42;
        look.WearTokens[0]=5;
        look.Worn[3]=43;
        look.WearTokens[3]=6;
        owner.PublishLook(look,0);
        PumpUntil(host,110,()=>host.Looks.ContainsKey(id),"initial host outfit");
        PumpUntil(viewer,110,()=>viewer.Looks.ContainsKey(id),"observer received first outfit");
        var visible = viewer.Looks[id];
        var actor = viewer.Tracks[id];
        // The observer sees sequence 1, then misses both later relays.
        look.WearSeeds[0]=41;
        owner.PublishLook(look,0);
        PumpUntil(host,140,()=>host.Looks[id].Sequence[0]==2,"intermediate host outfit");
        var intermediate=Capture(27,2);
        look.WearSeeds[0]=57;
        owner.PublishLook(look,0);
        PumpUntil(host,170,()=>host.Looks[id].Sequence[0]==3,"final host outfit");
        var final=Capture(27);
        var original = host.Tracks[id];
        var ticket = owner.CaptureGuestTicket(build,0,0,"level",124);
        owner.Dispose();
        int hats=0, belts=0;
        bool allowHat=false;
        host.DropWearable = (player,slot,content,seed,_) =>
        {
            Check(player==id,"drop for the correct guest");
            if (slot==0)
            {
                Check(content==42 && seed==57,"dropping the final hat");
                if (!allowHat) return false;
                hats++;
                return true;
            }
            Check(slot==3 && content==43,"only the matching belt");
            belts++;
            return true;
        };
        for (int t=2000;t<=30000;t+=2000) Observe(t);
        Observe(30099);
        Check(host.Parked(id) && viewer.Parked(id) && visible.Sequence[0]==1 &&
            hats==0 && belts==0,"first 29999 ms retain the complete outfit");
        host.Pump(30100);
        var partial = Capture(50);
        Check(PosePacket.Read(partial,36)==8 && belts==1 && hats==0,"first deadline releases only belt");
        Deliver(partial,30101);
        Check(visible.Worn[3]==0 && visible.Worn[0]==42 && actor.MissingOutfit==3,
            "first partial receipt waits for the missing outfit");

        // Authenticate a new process before the first 500 ms outfit replay.
        // Lose it again before any new outfit or live gameplay input.
        bool restored=false;
        fresh.RestorePosition = (p,_)=>restored=p.Equals(pose.Head);
        fresh.BeginRejoin(ticket,30110);
        fresh.Pump(30110);
        PumpUntil(host,30120,()=>{ fresh.Pump(30130); return fresh.RejoinConfirmed; },"restart confirmed");
        fresh.CheckLoadedFacility(90,30140);
        fresh.Pump(30140);
        PumpUntil(host,30150,()=>{ fresh.Pump(30160); return fresh.RejoinLayoutVerified; },"restart layout");
        fresh.TrackRejoin(30210,pose.Head,pose.LeftHand,pose.RightHand);
        PumpUntil(host,30220,()=>{ fresh.Pump(30230); return host.RouteChanges==1; },"new endpoint authenticated");
        fresh.TrackRejoin(30310,pose.Head,pose.LeftHand,pose.RightHand);
        PumpUntil(host,30320,()=>{ fresh.Pump(30330); return restored; },"teleport restored");
        PumpUntil(host,30340,()=>original.ResumedThrough==fresh.RejoinSequence,"acknowledged frozen anchor");
        fresh.TrackRejoin(30410,pose.Head,pose.LeftHand,pose.RightHand);
        PumpUntil(host,30420,()=>host.Tracks.ContainsKey(id),"second endpoint entered");
        PumpUntil(viewer,30430,()=>viewer.Tracks.ContainsKey(id),"third player sees returned pose");
        Check(!fresh.Playing && actor.MissingOutfit==null && visible.Sequence[0]==1 &&
            host.Tracks[id].ReceivedAt==30420,"lost signed confirmation before refreshed outfit");
        Deliver(final,30431);
        Check(visible.Sequence[0]==1 && actor.MissingOutfit==null && !viewer.Parked(id),
            "a pre-return outfit cannot overwrite an active observer");
        fresh.Dispose();
        allowHat=true;
        Observe(32000);
        Observe(34000);
        Check(viewer.Parked(id) && host.Parked(id),"second loss before a new outfit");
        Deliver(final,34001);
        Check(actor.MissingOutfit==null && visible.Sequence[0]==1,
            "the old receipt alone cannot authorize a parked repair after a return");

        // Synthetic negative only. Keep the legitimate earlier layout and
        // the original host's two real transfer notices intact.
        var stale=(byte[])partial.Clone();
        PosePacket.Write(stale,32,2u);
        Deliver(stale,34002);
        Deliver(intermediate,34003);
        Check(actor.MissingOutfit==null && visible.Sequence[0]==1 && visible.WearSeeds[0]==0 &&
            visible.RemovedGear==8 && visible.Worn[0]==42 && visible.Worn[3]==0,
            "reparking cannot erase the missing sequence floor and authorize an older layout");
        for (int t=36000;t<=60000;t+=2000) Observe(t);
        Observe(60419);
        Check(host.Parked(id) && viewer.Parked(id) && belts==1 && hats==0,"second grace remains intact at 29999 ms");
        host.Pump(60420);
        var expanded=Capture(50);
        Check(PosePacket.Read(expanded,36)==9 && host.Looks[id].RemovedGear==9 && belts==1 && hats==1,
            "second deadline releases only the previously declined hat");
        Deliver(expanded,60421);
        Check(visible.Worn[0]==0 && visible.Worn[3]==0 && actor.MissingOutfit==3,
            "both fixed slots hidden before repair");

        // The same sequence now has a larger mask. Replay an unchanged copy
        // of the earlier notice between the real repeated notice and outfit.
        host.Pump(60920);
        var repeated=Capture(50);
        var repair=pendingRepair ?? Capture(27);
        Check(PosePacket.Read(repeated,36)==9,"real repeated notice still contains both removals");
        Deliver(repeated,60921);
        Deliver(partial,60922);
        Deliver(repair,60923);
        Check(visible.Sequence[0]==3 && visible.WearSeeds[0]==57 && actor.MissingOutfit==null &&
            visible.RemovedGear==host.Looks[id].RemovedGear && visible.Worn[0]==0 && visible.Worn[3]==0 &&
            viewer.Parked(id) && host.Parked(id) && hats==1 && belts==1,
            "a delayed partial receipt must not resurrect the second transfer during parked outfit repair");
        Console.WriteLine("PASS missing outfit floor survives an immediate second loss without authorizing a stale repair");
        Console.WriteLine("PASS observer keeps both drops after two exact deadlines and reordered same-outfit receipts");
    }
}
