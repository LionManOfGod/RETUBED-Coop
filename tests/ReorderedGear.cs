using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ReorderedGear()
    {
        var key = Guid.NewGuid();
        var owner = Guid.NewGuid();
        const uint build = 95, hub = build ^ 0x434F4F50u;
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,hub,bind) { CampaignEnabled=true };
        using var first = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var buyer = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var fresh = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        host.SetProfile(Guid.NewGuid());
        first.SetProfile(owner);
        fresh.SetProfile(owner);
        buyer.SetProfile(Guid.NewGuid());
        foreach (var guest in new[] {first,buyer})
        {
            guest.Publish(Frame(1,10));
            guest.Pump(10);
        }
        Pump(host,20);
        host.StartCampaign(123,30);
        host.ConfirmLayout(90);
        foreach (var guest in new[] {first,buyer})
        {
            Pump(guest,40);
            guest.ConfirmLayout(90);
            guest.Pump(50);
        }
        Pump(host,60);
        Pump(first,70);
        Pump(buyer,70);
        var pose = Frame(2,80);
        // Enter the observer first so the host forwards the owner's initial pose.
        buyer.Publish(pose);
        Pump(host,85);
        first.Publish(pose);
        var look = new Appearance { Height=1.7f,Count=2 };
        for (int i=0;i<2;i++)
        {
            look.Items[i]=77;
            look.Scale[i]=1;
            look.Mounts[i]=new TrackedPose(.1f,-.4f,0,0,0,0,1);
        }
        var gun = new ExtractedItem(-10,new[] {(23u,false),(24u,true)},new ExtractedItem.Weapon {
            Chamber=25,Magazine=26,MagazineSeed=-11,Mounts=new[] {new ExtractedItem.Mount {Item=27,Seed=-12}}
        });
        // Force the personal records ahead of the outfit they belong to.
        var ahead = new Appearance();
        ahead.Sequence[0]=1;
        first.PublishPersonal(ahead,0,5,77,gun);
        first.PublishPersonal(ahead,0,6,77,new ExtractedItem(-999));
        first.PublishPersonal(ahead,1,7,78,gun);
        Pump(host,90);
        Check(!host.Looks.ContainsKey(first.LocalId),"early gear cannot create an outfit");
        first.PublishLook(look,0);
        Pump(host,100);
        Pump(buyer,110);
        Check(buyer.Looks.ContainsKey(first.LocalId),"third player sees the original outfit");
        var ticket = first.CaptureGuestTicket(build,0,0,"level",124);
        first.Dispose();
        int drops=0;
        ItemLease lease = null;
        TrackedPose pickup = default;
        host.DropWearable = (_,_,_,_,_) => false;
        host.SpawnPersonal = (content,item,point) =>
        {
            Check(content==77 && item.Seed==-10 && item.Gun.MagazineSeed==-11 &&
                item.Rounds[1].Fired && item.Gun.Mounts[0].Seed==-12,"preserve the matched gun only");
            pickup = new TrackedPose(point.X,point.Y-.25f,point.Z,0,0,0,1);
            lease = new ItemLease(7);
            drops++;
            return true;
        };
        for (uint t=2000;t<=30000;t+=2000)
        {
            buyer.Publish(Frame(t,t));
            Pump(host,t);
            Pump(buyer,t+1);
        }
        Pump(host,30089);
        Check(drops==0 && host.Parked(ticket.Player),"before the 30 second deadline");
        Pump(host,30090);
        Pump(buyer,30091);
        Check(drops==1 && buyer.Looks[ticket.Player].RemovedGear==(1u<<Appearance.PhysicalSlots),
            "exact deadline drops one gun and clears the observer pocket");
        buyer.Publish(new PoseFrame(30100,30100,pose.Head,pose.LeftHand,pickup,rightGrip:new Grip(7,1,255)));
        Pump(host,30110);
        lease.Resolve(host.Tracks,30110,pickup,_=>true,(_,_)=>true);
        Check(lease.Owner==buyer.LocalId,"third player picks up gun");
        int cleared=0, restored=0;
        fresh.RemoveWearable = token => { Check(token==5,"only dropped gun token"); cleared++; };
        fresh.RestorePosition = (_,_) => restored++;
        fresh.BeginRejoin(ticket,30200);
        fresh.Pump(30200);
        Pump(host,30210);
        Pump(fresh,30220);
        fresh.CheckLoadedFacility(90,30230);
        fresh.Pump(30230);
        Pump(host,30240);
        Pump(fresh,30250);
        for (int t=30400;t<=31000 && host.Parked(ticket.Player);t+=200)
        {
            fresh.TrackRejoin(t,pose.Head,pose.LeftHand,pose.RightHand);
            Pump(host,t+10);
            Pump(fresh,t+20);
            Pump(host,t+30);
        }
        Check(host.PublishHealth(ticket.Player,new HealthSnapshot(3,73)),"return accepted");
        Pump(fresh,31100);
        var retained = fresh.TakeRetained();
        Check(retained != null && retained.All(x=>x==null) && restored==1 && cleared>0 && drops==1,
            "restart cannot restore a second weapon");
        ItemState seen = default;
        fresh.ItemReceived += (state,_) => seen=state;
        Check(host.PublishItem(new ItemState(7,77,lease.Epoch,1,lease.Owner,lease.Hand,pickup,
            ChamberState.Live,muzzle:pickup,magazine:26,rounds:2,magazinePose:pickup)),"publish new owner");
        Pump(fresh,31110);
        Check(seen.Owner==buyer.LocalId && seen.Id==7 && seen.Magazine==26,"returning guest sees new owner");

        // Give both hands a live pose within reach. The returning guest still
        // has a cached grip and a personal snapshot of the transferred gun.
        var oldGrip = new Grip(seen.Id,lease.Epoch,255);
        buyer.Publish(new PoseFrame(31120,31120,pose.Head,pose.LeftHand,pickup,rightGrip:oldGrip));
        fresh.Publish(new PoseFrame(fresh.RejoinSequence+1,fresh.PacketTime(31120),
            pose.Head,pose.LeftHand,pickup,rightGrip:oldGrip));
        fresh.RestoreAppearanceCounters((parts,_) => Array.Copy(parts,look.Sequence,3));
        fresh.PublishLook(look,0);
        Pump(host,31130);
        Check(host.Tracks[ticket.Player].Latest.RightGrip.Id == seen.Id &&
            host.Looks[ticket.Player].Sequence[0] == 2,"resumed grip and outfit reached host");
        void Resolve(long now) => lease.Resolve(host.Tracks,now,pickup,_=>true,(_,_)=>true);
        Resolve(31130);
        Check(lease.Owner==buyer.LocalId,"returning guest cannot displace the holder");
        long rejected = host.Rejected;
        fresh.PublishPersonal(look,0,5,77,gun);
        Pump(host,31140);
        Check(host.Rejected==rejected+1,"current outfit cannot re-register a transferred token");

        buyer.Publish(new PoseFrame(31150,31150,pose.Head,pose.LeftHand,pickup));
        Pump(host,31160);
        Resolve(31160);
        Resolve(31161);
        Check(lease.Owner==0 && lease.Epoch!=oldGrip.Epoch,
            "held trigger with old grip cannot claim the newly released gun");
        buyer.Publish(new PoseFrame(31170,31170,pose.Head,pose.LeftHand,pickup,rightGrip:new Grip(7,lease.Epoch)));
        Pump(host,31180);
        Resolve(31180);
        Check(lease.Owner==buyer.LocalId,"new epoch still allows legitimate pickup");
        Console.WriteLine("PASS reordered holster, deadline pickup, guest restart and stale grip and gear rejection");
    }
}
