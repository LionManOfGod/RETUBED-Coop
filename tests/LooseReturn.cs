using System;
using System.Linq;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void LooseReturn()
    {
        foreach (string change in new[] { "none", "token", "content", "primer", "grab", "capacity", "pending" })
            LooseReturnCase(change);
        Console.WriteLine("PASS loose hand pickup survives repeat restart, waits for quick grab, rejects stale gear and drops once");
        Console.WriteLine("PASS loose pickup survives full inventory and conflicting hand claim when space returns");
        Console.WriteLine("PASS late pending hand record preserves direct placement and loose approval");
    }

    static void LooseReturnCase(string change)
    {
        const uint build=117, hub=build^0x434F4F50u, token=19, content=77;
        var key=Guid.NewGuid();
        var profile=Guid.NewGuid();
        var bind=new IPEndPoint(IPAddress.Loopback,0);
        using var host=new PoseSession(key,hub,bind) { CampaignEnabled=true };
        host.SetProfile(Guid.NewGuid());
        PoseSession Client()
        {
            var peer=new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
            peer.SetProfile(profile);
            return peer;
        }
        // Allocate all endpoints while the original socket is still bound.
        using var first=Client();
        using var second=Client();
        using var third=Client();
        using var fourth=Client();
        var id=first.LocalId;
        first.Publish(Frame(1,10));
        first.Pump(10);
        PumpUntil(host,20,()=>host.Tracks.ContainsKey(id) && host.ProfilesReady,"loose guest admitted");
        host.StartCampaign(123,30);
        PumpUntil(first,40,()=>first.CampaignSeed==123,"loose campaign offered");
        host.ConfirmLayout(90);
        first.ConfirmLayout(90);
        first.Pump(50);
        PumpUntil(host,60,()=>host.Playing,"loose campaign started");
        PumpUntil(first,70,()=>first.Playing,"loose guest entered");

        var pose=Frame(2,80);
        var outfit=new Appearance { Height=1.7f };
        ExtractedItem Pistol(bool spent) => new(-10,new[] { (31u,spent),(24u,true) },
            new ExtractedItem.Weapon { Chamber=25,Magazine=26,MagazineSeed=-11,
                Mounts=new[] {new ExtractedItem.Mount { Item=27,Seed=-12 }} });
        var original=Pistol(false);
        bool Same(ExtractedItem item)
        {
            var a=new byte[ExtractedItem.Maximum];
            var b=new byte[ExtractedItem.Maximum];
            return item!=null && item.Write(a)==original.Write(b) && a.SequenceEqual(b);
        }
        int drops=0, cleared=0, restarts=0;
        host.DropWearable=(_,_,_,_,_)=>false;
        host.SpawnPersonal=(model,item,_)=>{
            Check(change=="none" && model==content && Same(item) && ++drops==1,"one exact eligible world copy");
            return true;
        };
        first.Publish(new PoseFrame(2,80,pose.Head,pose.LeftHand,pose.RightHand,
            rightGun:new HeldGun(content,pose.Head,pose.Head,token:token)));
        PumpUntil(host,80,()=>host.Tracks.TryGetValue(id,out var track) && track.Latest.RightGun.Token==token,
            "original hand token arrived");
        first.PublishLook(outfit,0);
        PumpUntil(host,81,()=>host.Looks.TryGetValue(id,out var look) && look.Sequence[0]==outfit.Sequence[0],
            "original outfit received");
        long accepted=host.Accepted;
        first.PublishPersonal(outfit,Appearance.Capacity+1,token,content,original);
        PumpUntil(host,82,()=>host.Accepted>accepted,"original hand record received");

        RetainedGear[] Restart(PoseSession old,PoseSession fresh,long t)
        {
            var ticket=old.CaptureGuestTicket(build,0,0,"level",124);
            old.Dispose();
            host.Pump(t);
            Check(host.Parked(id),"previous process parked");
            bool restored=false;
            fresh.RestorePosition=(_,_)=>{ Check(!restored,"one restart anchor"); restored=true; };
            fresh.RemoveWearable=(removed,seq)=>{
                Check(drops==1 && removed==token && seq==outfit.Sequence[0] && ++cleared==1,"single final receipt");
            };
            fresh.BeginRejoin(ticket,t);
            fresh.Pump(t);
            PumpUntil(host,t+10,()=>{ fresh.Pump(t+20); return fresh.RejoinConfirmed; },"loose restart probe");
            fresh.CheckLoadedFacility(90,t+30);
            fresh.Pump(t+30);
            PumpUntil(host,t+40,()=>{ fresh.Pump(t+50); return fresh.RejoinLayoutVerified; },"loose restart pages");
            int route=++restarts;
            fresh.TrackRejoin(t+100,pose.Head,pose.LeftHand,pose.RightHand);
            PumpUntil(host,t+110,()=>{ fresh.Pump(t+120); return host.RouteChanges==route; },"authenticate fresh route");
            fresh.TrackRejoin(t+200,pose.Head,pose.LeftHand,pose.RightHand);
            PumpUntil(host,t+210,()=>{ fresh.Pump(t+220); return restored; },"restore loose guest anchor");
            long before=host.Accepted;
            PumpUntil(host,t+230,()=>host.Accepted>before,"host accepted restart acknowledgment");
            fresh.TrackRejoin(t+300,pose.Head,pose.LeftHand,pose.RightHand);
            PumpUntil(host,t+310,()=>host.Tracks.ContainsKey(id),"post-teleport sample activated the same player");
            Check(host.PublishHealth(id,new HealthSnapshot((uint)route+2,73)),"confirm loose restart");
            PumpUntil(fresh,t+320,()=>fresh.Playing,"signed restart confirmation");
            var gear=fresh.TakeRetained();
            Check(gear!=null && fresh.LocalId==id && fresh.TakeRetained()==null,"one loadout per restart");
            fresh.RestoreAppearanceCounters((parts,_)=>Array.Copy(parts,outfit.Sequence,3));
            return gear;
        }
        void ReportLoose(PoseSession guest,long now,RetainedGear prior,string alteration)
        {
            Check(prior?.Token==token && prior.Content==content && prior.Carrier==-1 && !prior.Grid &&
                Same(prior.Snapshot),"exact private pickup with no carrier or grid");
            uint model=alteration=="content" ? content+1 : content;
            uint sequence=guest.RejoinSequence+1, stamp=guest.PacketTime(now);
            guest.Publish(new PoseFrame(sequence,stamp,pose.Head,pose.LeftHand,pose.RightHand)
                .WithMovement(PoseFrame.MovementSample));
            PumpUntil(host,now,()=>host.Tracks[id].Latest.Sequence==sequence,"fresh empty hands supersede frozen pose");
            outfit.Count=outfit.LooseCount=1;
            outfit.Items[0]=model;
            outfit.Scale[0]=1;
            outfit.Mounts[0]=EnemySnapshot.Identity;
            guest.PublishLook(outfit,0);
            PumpUntil(host,now+1,()=>host.Looks[id].Sequence[0]==outfit.Sequence[0],"fresh loose outfit received");
            long before=host.Accepted+host.Rejected;
            guest.PublishPersonal(outfit,0,alteration=="token" ? token+1 : token,model,
                alteration=="primer" ? Pistol(true) : prior.Snapshot);
            PumpUntil(host,now+2,()=>host.Accepted+host.Rejected>before,"loose record processed");
            var seen=host.Looks[id];
            Check(seen.LooseCount==1 && seen.VisibleCount==0 && seen.GridCount==0 &&
                seen.HeldItems.All(x=>x==0) && seen.PocketMasks.All(x=>x==0) &&
                !host.OwnsShot(new ShotRequest(id,1,stamp,content,25,pose.Head,token:token)),
                "loose record is not visible equipment or a firing hand");
            if (alteration=="grab")
            {
                var gun=new HeldGun(content,pose.Head,pose.Head,token:token);
                var shot=new ShotRequest(id,1,stamp+33,content,25,pose.Head,new ShotModifiers(.5f,27),token:token);
                var track=host.Tracks[id];
                // Tracking runs faster than gear publication. The pending first
                // shot must survive another pose while the new outfit is in flight.
                for (uint i=1;i<=2;i++)
                {
                    guest.Publish(new PoseFrame(sequence+i,stamp+33*i,pose.Head,pose.LeftHand,pose.RightHand,rightGun:gun));
                    PumpUntil(host,now+33*i,()=>track.Latest.Sequence==sequence+i,"rapid pickup pose");
                    Check(!host.OwnsShot(shot) && host.AwaitingDraw(shot,track) && host.VisibleGun(id,gun).Item==0,
                        "matching pickup waits without showing or firing an unconfirmed loose gun");
                }
                outfit.Count=outfit.LooseCount=0;
                guest.PublishLook(outfit,0);
                PumpUntil(host,now+100,()=>seen.Sequence[0]==outfit.Sequence[0],"new pickup outfit");
                guest.PublishPersonal(outfit,Appearance.Capacity+1,token,content,prior.Snapshot);
                PumpUntil(host,now+101,()=>host.OwnsShot(shot) && !host.AwaitingShotDevices(shot,true),
                    "matching hand record confirms the pending first shot and its attachment");
                Check(host.VisibleGun(id,gun).Token==token,"confirmed pickup becomes visible");

                // A fresh sequence with the original bytes cannot turn a
                // deliberately released pistol back into an untouched pickup.
                guest.Publish(new PoseFrame(sequence+3,stamp+200,pose.Head,pose.LeftHand,pose.RightHand));
                PumpUntil(host,now+200,()=>track.Latest.Sequence==sequence+3,"release the confirmed pickup");
                outfit.Count=outfit.LooseCount=1;
                guest.PublishLook(outfit,0);
                PumpUntil(host,now+201,()=>seen.Sequence[0]==outfit.Sequence[0],"post-release outfit");
                long rejected=host.Rejected;
                guest.PublishPersonal(outfit,0,token,content,prior.Snapshot);
                PumpUntil(host,now+202,()=>host.Rejected>rejected,"released loose approval cannot be reused");
                Check(!host.OwnsShot(shot),"released pickup cannot fire");
                return;
            }
            if (alteration!="none") return;
            // A delayed hand visual must not supersede the newer proven
            // placement simply because its pose clock advanced.
            var stale=new HeldGun(content,pose.Head,pose.Head,token:token);
            guest.Publish(new PoseFrame(sequence+1,stamp+3,pose.Head,pose.LeftHand,pose.RightHand,rightGun:stale));
            PumpUntil(host,now+3,()=>host.Tracks[id].Latest.Sequence==sequence+1,"stale hand reached host");
            Check(host.Tracks[id].Latest.RightGun.Token==token && host.VisibleGun(id,stale).Item==0 &&
                !host.OwnsShot(new ShotRequest(id,1,stamp+3,content,25,pose.Head,token:token)),
                "a matching stale muzzle neither shows nor fires the loose pistol");
            guest.Publish(new PoseFrame(sequence+2,stamp+4,pose.Head,pose.LeftHand,pose.RightHand));
            PumpUntil(host,now+4,()=>host.Tracks[id].Latest.Sequence==sequence+2,"empty hand before second loss");
        }

        var hand=Restart(first,second,4000);
        Check(hand.Count(x=>x!=null)==1 && drops==0,"one held original before loose publication");
        var pickup=hand[Appearance.PhysicalSlots+Appearance.Capacity+1];
        bool fill=change=="capacity" || change=="pending";
        ReportLoose(second,4400,pickup,fill ? "none" : change);
        if (fill)
        {
            var track=host.Tracks[id];
            var seen=host.Looks[id];
            uint next=track.Latest.Sequence+1;
            second.Publish(new PoseFrame(next,second.PacketTime(4500),pose.Head,pose.LeftHand,pose.RightHand));
            PumpUntil(host,4500,()=>track.Latest.Sequence==next,"full inventory pose");
            outfit.Count=Appearance.Capacity;
            outfit.LooseCount=0;
            for (int i=0;i<outfit.Count;i++)
            {
                outfit.Items[i]=90;
                outfit.Mounts[i]=EnemySnapshot.Identity;
                outfit.Scale[i]=1;
            }
            second.PublishLook(outfit,0);
            PumpUntil(host,4501,()=>seen.Sequence[0]==outfit.Sequence[0],"all slots occupied");
            Check(seen.VisibleCount==Appearance.Capacity && seen.LooseCount==0,
                "ordinary items temporarily take every slot");

            if (change=="pending")
            {
                // An empty hand leaves the old claim pending. A second pose
                // at the same equipment stamp confirms a different instance
                // directly, before the separately paced hand visual arrives.
                int slot=Appearance.Capacity+1;
                uint stamp=second.PacketTime(4500);
                var originalGun=new HeldGun(content,pose.Head,pose.Head,token:token);
                var otherGun=new HeldGun(content,pose.Head,pose.Head,token:token+1);
                var otherShot=new ShotRequest(id,1,stamp,content,25,pose.Head,new ShotModifiers(.5f,27),token:token+1);
                long received=host.Accepted;
                second.PublishPersonal(outfit,slot,token,content,pickup.Snapshot);
                PumpUntil(host,4502,()=>host.Accepted>received,"old claim waits for hand evidence");
                second.Publish(new PoseFrame(next+1,stamp,pose.Head,pose.LeftHand,pose.RightHand,rightGun:otherGun));
                PumpUntil(host,4503,()=>track.Latest.Sequence==next+1,"replacement gun in the same hand");
                second.PublishPersonal(outfit,slot,token+1,content,Pistol(true));
                PumpUntil(host,4504,()=>host.OwnsShot(otherShot) && !host.AwaitingShotDevices(otherShot,true),
                    "direct record already confirms replacement token and mount");

                second.Publish(new PoseFrame(next+2,stamp+33,pose.Head,pose.LeftHand,pose.RightHand,rightGun:originalGun));
                PumpUntil(host,4533,()=>track.Latest.Sequence==next+2,"late matching pose for pending token");
                for (int joint=0;joint<=Appearance.Fingers;joint++)
                    outfit.Hands[1][joint]=EnemySnapshot.Identity;
                second.PublishLook(outfit,2);
                PumpUntil(host,4534,()=>seen.Seen[2] && seen.Sequence[2]==outfit.Sequence[2],"recheck the pending slot");
                Check(host.VisibleGun(id,originalGun).Item==0 && !host.AwaitingShotDevices(otherShot,true),
                    "superseded pending claim cannot retire the pickup or overwrite the confirmed gun");

                second.Publish(new PoseFrame(next+3,stamp+100,pose.Head,pose.LeftHand,pose.RightHand));
                PumpUntil(host,4600,()=>track.Latest.Sequence==next+3,"clear hand before reporting loose pickup");
                outfit.Count=outfit.LooseCount=1;
                outfit.Items[0]=content;
                second.PublishLook(outfit,0);
                PumpUntil(host,4601,()=>seen.Sequence[0]==outfit.Sequence[0],"space for previously suppressed pickup");
                received=host.Accepted;
                second.PublishPersonal(outfit,0,token,content,pickup.Snapshot);
                PumpUntil(host,4602,()=>host.Accepted>received,"original pickup remains eligible");
                var retained=Restart(second,third,8000);
                var exact=retained[Appearance.PhysicalSlots];
                Check(retained.Count(x=>x!=null)==1 && exact?.Token==token && Same(exact.Snapshot),
                    "the original private pickup survives the pending collision");
                return;
            }

            // Free exactly one slot. A different held model claims the same
            // token before the legitimate loose record reaches the host.
            int last=Appearance.Capacity-1;
            var wrong=new HeldGun(content+1,pose.Head,pose.Head,token:token);
            second.Publish(new PoseFrame(next+1,second.PacketTime(4600),pose.Head,pose.LeftHand,pose.RightHand,
                rightGun:wrong));
            PumpUntil(host,4600,()=>track.Latest.Sequence==next+1,"conflicting held model reached the host");
            outfit.Items[0]=outfit.Items[last]=content;
            outfit.LooseCount=1;
            second.PublishLook(outfit,0);
            PumpUntil(host,4601,()=>seen.Sequence[0]==outfit.Sequence[0],"one free slot reported as loose");
            Check(seen.VisibleCount==last && seen.LooseCount==1 && seen.GridCount==0,
                "returning loose slot never appears as ordinary gear");
            long rejected=host.Rejected;
            second.PublishPersonal(outfit,Appearance.Capacity+1,token,content+1,pickup.Snapshot);
            PumpUntil(host,4602,()=>host.Rejected>rejected,"different gun cannot promote an approved loose token");
            Check(host.VisibleGun(id,wrong).Item==0,"conflicting gun stays hidden");
            rejected=host.Rejected;
            second.PublishPersonal(outfit,0,token,content,new ExtractedItem(pickup.Seed));
            PumpUntil(host,4603,()=>host.Rejected>rejected,"ordinary loot cannot claim the loose gun's identity");
            long good=host.Accepted;
            second.PublishPersonal(outfit,last,token,content,pickup.Snapshot);
            PumpUntil(host,4604,()=>host.Accepted>good,"original pickup returns in the last free slot");
            second.Publish(new PoseFrame(next+2,second.PacketTime(4633),pose.Head,pose.LeftHand,pose.RightHand));
            PumpUntil(host,4633,()=>track.Latest.Sequence==next+2,"clear conflicting hand before restart");
            var recovered=Restart(second,third,8000);
            var restored=recovered[Appearance.PhysicalSlots+last];
            Check(recovered.Count(x=>x!=null)==1 && restored?.Token==token && restored.Content==content &&
                restored.Carrier==-1 && !restored.Grid && Same(restored.Snapshot) && drops==0 && cleared==0,
                "only the approved pickup survives temporary suppression and a false hand claim");
            return;
        }
        var loose=Restart(second,third,8000);
        if (change!="none")
        {
            Check(loose.All(x=>x==null) && drops==0 && cleared==0,"unverified loose "+change+" cannot be restored");
            return;
        }
        Check(loose.Count(x=>x!=null)==1 && drops==0,"second loss retains exactly one loose pickup");
        ReportLoose(third,8400,loose[Appearance.PhysicalSlots],"none");
        long deadline=host.Tracks[id].ReceivedAt+30000;
        host.Pump(deadline-1);
        Check(host.Parked(id) && drops==0,"loose item stays private for the full new grace");
        host.Pump(deadline);
        Check(drops==1,"untouched loose pickup transfers at deadline");
        var after=Restart(third,fourth,deadline+100);
        Check(after.All(x=>x==null) && drops==1 && cleared==1,"world pickup excluded on later restart");
    }
}
