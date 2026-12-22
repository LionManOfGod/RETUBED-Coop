using System;
using System.Linq;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void EarlyReturn()
    {
        const uint build=97, hub=build^0x434F4F50u, token=91;
        var key=Guid.NewGuid();
        var profile=Guid.NewGuid();
        var bind=new IPEndPoint(IPAddress.Loopback,0);
        using var host=new PoseSession(key,hub,bind) { CampaignEnabled=true };
        using var first=new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var fresh=new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var buyer=new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        host.SetProfile(Guid.NewGuid());
        first.SetProfile(profile);
        fresh.SetProfile(profile);
        buyer.SetProfile(Guid.NewGuid());
        var guests=new[] {first,buyer};
        foreach (var guest in guests)
        {
            guest.Publish(Frame(1,10));
            guest.Pump(10);
        }
        PumpUntil(host,20,()=>host.Tracks.Count==2 && host.ProfilesReady,"both guests admitted");
        host.StartCampaign(123,30);
        host.ConfirmLayout(90);
        foreach (var guest in guests)
        {
            PumpUntil(guest,40,()=>guest.CampaignSeed==123,"campaign offered");
            guest.ConfirmLayout(90);
            guest.Pump(50);
        }
        PumpUntil(host,60,()=>host.Playing,"campaign started");
        foreach (var guest in guests) PumpUntil(guest,70,()=>guest.Playing,"guest entered");

        var id=first.LocalId;
        var head=new TrackedPose(0,1.7f,0,0,0,0,1);
        var left=new TrackedPose(-.2f,1.4f,.4f,0,0,0,1);
        var right=new TrackedPose(.2f,1.4f,.4f,0,0,0,1);
        var gun=new HeldGun(77,right,right,token:token);
        var look=new Appearance { Height=1.7f };
        int hand=Appearance.Capacity+1;
        var original=new ExtractedItem(-10,new[] {(31u,false),(24u,true)},new ExtractedItem.Weapon {
            Chamber=25,Magazine=26,MagazineSeed=-11,
            Mounts=new[] {new ExtractedItem.Mount {Item=27,Seed=-12}}
        });
        bool Loaded(ExtractedItem item) => item?.Seed==-10 && item.Gun?.Chamber==25 && !item.Gun.Fired &&
            item.Gun.Magazine==26 && item.Gun.MagazineSeed==-11 && item.Rounds.SequenceEqual(original.Rounds) &&
            item.Gun.Mounts.SequenceEqual(original.Gun.Mounts);
        int drops=0,cleared=0,restores=0;
        ItemLease lease=null;
        host.DropWearable=(_,_,_,_,_)=>false;
        host.SpawnPersonal=(content,item,point)=>{
            Check(content==77 && point.Equals(right) && Loaded(item) && drops==0,"one intact right-hand pistol");
            lease=new ItemLease(7);
            drops++;
            return true;
        };
        foreach (var guest in new[] {first,fresh})
        {
            guest.RestorePosition=(position,height)=>{
                Check(position.Equals(head) && height==look.Height,"restore original anchor");
                restores++;
            };
            guest.RemoveWearable=(removed,sequence)=>{
                Check(drops==1 && removed==token && sequence==look.Sequence[0],"only final outfit and pistol removed");
                cleared++;
            };
        }

        long lastBuyer=0;
        void Observe(long now,Grip grip=default)
        {
            buyer.Publish(new PoseFrame((uint)now,(uint)now,head,left,right,rightGrip:grip));
            PumpUntil(host,now,()=>host.Tracks.TryGetValue(buyer.LocalId,out var track) &&
                track.Latest.Sequence==now,"observer remains live");
            buyer.Pump(now);
            lastBuyer=now;
        }
        ShotRequest Fire(uint stamp) => new(id,1,stamp,77,25,right,new ShotModifiers(.5f,27),token:token);
        var belt=new Holster[Holster.Count];
        belt[0]=new Holster(3,left);
        void Hold(PoseSession guest,uint sequence,long now,ExtractedItem item)
        {
            uint stamp=guest.PacketTime(now);
            guest.Publish(new PoseFrame(sequence,stamp,head,left,right,rightGun:gun,pockets:belt));
            PumpUntil(host,now,()=>host.Tracks.TryGetValue(id,out var track) &&
                track.Latest.Sequence==sequence,"same owner active after tracking");
            guest.PublishLook(look,0);
            guest.PublishPersonal(look,hand,token,77,item);
            PumpUntil(host,now,()=>host.OwnsShot(Fire(stamp)) && !host.AwaitingShotDevices(Fire(stamp),true) &&
                host.Looks[id].Sequence[0]==look.Sequence[0],"same token and mounted weapon on new live pose");
        }
        Observe(75);
        Hold(first,2,80,original);
        var anchor=host.Tracks[id];
        long Park()
        {
            long deadline=anchor.ReceivedAt+30000;
            while (lastBuyer+2000<deadline-1000) Observe(lastBuyer+2000);
            Observe(deadline-1000);
            Check(host.Parked(id) && host.HoldEquipment(id,deadline-1) && drops==0 && cleared==0,
                "full new grace after every successful recovery");
            return deadline;
        }
        void Resume(PoseSession guest,long now,int expected)
        {
            uint request=anchor.Latest.Sequence+1;
            guest.Publish(new PoseFrame(request,guest.PacketTime(now),head,left,right));
            PumpUntil(host,now,()=>anchor.NextResume!=0,"offer live anchor");
            PumpUntil(guest,now+10,()=>restores==expected,"live teleport once");
            PumpUntil(host,now+20,()=>anchor.ResumedThrough==request,"receipt acknowledged");
        }

        // Keep the original process and socket. Only a post-teleport frame
        // before the deadline can reset the clock for the next absence.
        long firstDeadline=Park();
        Resume(first,firstDeadline-150,1);
        Hold(first,4,firstDeadline-1,original);
        host.Pump(firstDeadline);
        Check(!host.Parked(id) && drops==0 && cleared==0,"live owner beats first deadline by 1 ms");

        // A second loss uses a fresh authenticated route so the recovered
        // assembly must come from the host's retained pages.
        var sharedPocket=new ItemLease(22);
        sharedPocket.Resume(id,Side.FirstPocket,anchor.ReceivedAt);
        uint storedEpoch=sharedPocket.Epoch;
        var ticket=first.CaptureGuestTicket(build,0,0,"level",124);
        first.Dispose();
        long t=Park()-1000;
        fresh.BeginRejoin(ticket,t);
        fresh.Pump(t);
        PumpUntil(host,t+10,()=>{ fresh.Pump(t+20); return fresh.RejoinConfirmed; },"restart confirmed");
        fresh.CheckLoadedFacility(90,t+30);
        fresh.Pump(t+30);
        PumpUntil(host,t+40,()=>{ fresh.Pump(t+50); return fresh.RejoinLayoutVerified; },"retained pages verified");
        fresh.TrackRejoin(t+100,head,left,right);
        PumpUntil(host,t+110,()=>{ fresh.Pump(t+120); return host.RouteChanges==1; },"new route authenticated");
        fresh.TrackRejoin(t+200,head,left,right);
        PumpUntil(host,t+210,()=>anchor.NextResume!=0,"restart anchor offered");
        PumpUntil(fresh,t+220,()=>restores==2,"second teleport");
        PumpUntil(host,t+230,()=>anchor.ResumedThrough==fresh.RejoinSequence,"restart receipt acknowledged");
        fresh.TrackRejoin(t+300,head,left,right);
        PumpUntil(host,t+310,()=>host.Tracks.ContainsKey(id),"restart pose accepted");
        // Delay the signed confirmation while the guest can only send bare poses.
        // This crosses both the original deadline and the short mount rebuild window.
        for (int retry=1; retry<=16; retry++)
        {
            long at=t+300+100*retry;
            fresh.TrackRejoin(at,head,left,right);
            PumpUntil(host,at+10,()=>anchor.Latest.Sequence==fresh.RejoinSequence,"bare restart retry");
            if (!anchor.HoldRestartPocket(sharedPocket.Hand,at+10))
                sharedPocket.Resolve(host.Tracks,at+10,left,_=>true,(_,_)=>true);
            Check(sharedPocket.Owner==id && sharedPocket.Epoch==storedEpoch && sharedPocket.Stored,
                "signed restart awaiting confirmation retains the original native pocket");
        }
        t+=1600;
        Observe(t+310);
        Check(host.PublishHealth(id,new HealthSnapshot(3,73)),"confirm guest restart");
        PumpUntil(fresh,t+320,()=>fresh.Playing,"restart completed");
        var retained=fresh.TakeRetained();
        var kept=retained[Appearance.PhysicalSlots+hand];
        Check(fresh.LocalId==id && fresh.TakeRetained()==null && retained.Count(x=>x!=null)==1 &&
            kept?.Token==token && kept.Content==77 && Loaded(kept.Snapshot) && drops==0 && cleared==0,
            "one retained loaded gun and no world copy after both early returns");
        fresh.RestoreAppearanceCounters((parts,_)=>Array.Copy(parts,look.Sequence,3));
        Hold(fresh,fresh.RejoinSequence+1,t+400,kept.Snapshot);

        Check(!anchor.HoldRestartPocket(sharedPocket.Hand,t+400),"native slot report ends the hold");
        sharedPocket.Resolve(host.Tracks,t+400,left,_=>true,(_,_)=>true);
        Check(sharedPocket.Owner==id && sharedPocket.Epoch==storedEpoch && sharedPocket.Stored,
            "original pocket survives delayed confirmation and live outfit");
        Console.WriteLine("PASS shared belt across 1600 ms of bare restart retries and fresh native mount");
        long expiry=Park();
        host.Pump(expiry-1);
        Check(drops==0,"no early transfer");
        host.Pump(expiry);
        Check(drops==1,"one transfer at exactly 30 seconds");
        Observe(expiry+1,new Grip(lease.Id,lease.Epoch,255));
        lease.Resolve(host.Tracks,expiry+1,right,_=>true,(_,_)=>true);
        Check(lease.Owner==buyer.LocalId,"observer picked up the only weapon");
        Resume(fresh,expiry+10,3);
        uint next=anchor.Latest.Sequence+2, stamp=fresh.PacketTime(expiry+40);
        fresh.Publish(new PoseFrame(next,stamp,head,left,right,rightGun:gun));
        PumpUntil(host,expiry+40,()=>anchor.Latest.Sequence==next,"stale hand returned");
        fresh.PublishLook(look,0);
        PumpUntil(host,expiry+50,()=>host.Looks[id].Sequence[0]==look.Sequence[0],"new outfit received");
        long rejected=host.Rejected;
        fresh.PublishPersonal(look,hand,token,77,kept.Snapshot);
        PumpUntil(host,expiry+60,()=>host.Rejected>rejected,"transferred token cannot register again");
        Check(cleared==1 && anchor.Latest.RightGun.Token==token && !host.OwnsShot(Fire(stamp)) &&
            lease.Owner==buyer.LocalId,"late owner loses the original and cannot fire it");
        host.Pump(expiry+31000);
        Check(drops==1,"another disconnect cannot mint a second weapon");
        Console.WriteLine("PASS two early returns, loaded token retention, deadline pickup and duplicate refusal");
    }
}
