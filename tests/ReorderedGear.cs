using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ReorderedGear()
    {
        ReorderedGear(false);
        ReorderedGear(true);
    }

    static void ReorderedGear(bool paged)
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
        fresh.RemoveWearable = (token,sequence) => { Check(token==5 && sequence==1,"dropped gun token and exact outfit sequence"); cleared++; };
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
            pose.Head,pose.LeftHand,pickup,leftGun:new HeldGun(77,pose.Head,pose.Head,token:5),rightGrip:oldGrip));
        fresh.RestoreAppearanceCounters((parts,_) => Array.Copy(parts,look.Sequence,3));
        fresh.PublishLook(look,0);
        Pump(host,31130);
        Check(host.Tracks[ticket.Player].Latest.RightGrip.Id == seen.Id &&
            host.Looks[ticket.Player].Sequence[0] == 2,"resumed grip and outfit reached host");
        void Resolve(long now) => lease.Resolve(host.Tracks,now,pickup,_=>true,(_,_)=>true);
        Resolve(31130);
        Check(lease.Owner==buyer.LocalId,"returning guest cannot displace the holder");
        // Replay an unseen pre-transfer request on the now valid guest route.
        // Its timestamp is still inside the ordinary shot reordering window.
        var shooter = host.Tracks[ticket.Player];
        Check(shooter.Latest.LeftGun.Token==5 && !host.OwnsShot(new ShotRequest(ticket.Player,1,
            shooter.Latest.TimeMilliseconds,77,25,pose.Head,token:5)),
            "a fresh pose and request cannot reclaim the dropped gun after restart");
        Check(shooter.Latest.TimeMilliseconds-pose.TimeMilliseconds<=750 && shooter.Shots.Newest==0,
            "old request is otherwise fresh and unseen");
        int shots=0;
        host.ShotReceived += shot => {
            Check(shot.Player==ticket.Player && shot.Weapon==79 && shot.Token==8 && host.OwnsShot(shot),
                "only the new personal gun may fire");
            shots++;
        };
        var delayed = new byte[ShotRequest.Size];
        new ShotRequest(ticket.Player,1,pose.TimeMilliseconds,77,25,pickup)
            .Encode(delayed,key.ToByteArray(),ticket.Room);
        var sender = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(fresh);
        sender.SendTo(delayed,host.LocalEndpoint);
        Pump(host,31135);
        Check(shots==0 && shooter.Shots.Newest==0 && lease.Owner==buyer.LocalId,
            "stale fire cannot spend the resumed sequence or fire the transferred weapon");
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
        // A second weapon is private when the owner loses the connection
        // again. Lose the first confirmation after the host accepts the
        // restart, then hold the connection down until the new deadline.
        var other = new ExtractedItem(-20,null,new ExtractedItem.Weapon { Chamber=25 });
        var handGun = new HeldGun(79,pose.Head,pose.Head,token:8);
        fresh.Publish(new PoseFrame(fresh.RejoinSequence+2,fresh.PacketTime(31200),
            pose.Head,pose.LeftHand,pickup,leftGun:handGun));
        look.Count = 1;
        fresh.PublishLook(look,0);
        fresh.PublishPersonal(look,Appearance.Capacity,8,79,other);
        Check(fresh.RequestShot(79,25,pose.Head,31200,token:8),"fresh shot after equipment transfer");
        Pump(host,31210);
        Check(shots==1 && shooter.Shots.Newest==1,"first real post-return shot keeps its sequence");
        Pump(buyer,31220);
        Check(buyer.Looks[ticket.Player].Sequence[0]==3,"observer keeps newest relayed outfit in a burst");
        // Lose only the final outfit relay. The observer saw the gun pose,
        // but its pocket zero still refers to a different item.
        look.Items[0] = 80;
        look.Count = 2;
        // Reusing the old pistol token as a wearable cannot restore its
        // effects, even if the observer needs the cached parked outfit.
        look.Worn[3] = 93;
        look.WearTokens[3] = 5;
        look.PocketMasks[3] = 2;
        if (paged)
        {
            look.FittingCount = Appearance.MaxFittings;
            for (int i=0;i<look.FittingCount;i++)
                look.Fittings[i] = new Appearance.Fitting { Parent=1, ParentId=77, Item=81, Pose=look.Mounts[1] };
        }
        fresh.PublishLook(look,0);
        fresh.PublishPersonal(look,0,9,80,new ExtractedItem(-21,new[] {(23u,false)}));
        fresh.PublishPersonal(look,Appearance.Capacity,8,79,other);
        Pump(host,31250);
        var receiver = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(buyer);
        var lost = new byte[Appearance.MaxSize];
        Check(receiver.Poll(1000000,System.Net.Sockets.SelectMode.SelectRead) &&
            receiver.Receive(lost) >= Appearance.Header && lost[3]==(paged ? Appearance.First : 27) && PosePacket.Read(lost,32)==4 &&
            host.Looks[ticket.Player].Sequence[0]==4,"only observer missed the final outfit");
        var secondTicket = fresh.CaptureGuestTicket(build,0,0,"level",124);
        fresh.Dispose();
        void Hold(uint t)
        {
            buyer.Publish(new PoseFrame(t,t,pose.Head,pose.LeftHand,pickup,rightGrip:new Grip(7,lease.Epoch)));
            Pump(host,t);
            Resolve(t);
            Pump(buyer,t+1);
            Check(lease.Owner==buyer.LocalId,"third player retains the original gun");
        }
        Hold(33000);
        Hold(35000);
        using var retry = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
        retry.SetProfile(owner);
        retry.RestorePosition = (_,_) => restored++;
        retry.BeginRejoin(secondTicket,35100);
        retry.Pump(35100);
        Pump(host,35110);
        Pump(retry,35120);
        retry.CheckLoadedFacility(90,35130);
        retry.Pump(35130);
        Pump(host,35140);
        Pump(retry,35150);
        Check(retry.RejoinLayoutVerified,"second loaded probe succeeded");
        for (int t=35200;t<=36000 && host.Parked(ticket.Player);t+=200)
        {
            retry.TrackRejoin(t,pose.Head,pose.LeftHand,pose.RightHand);
            Pump(host,t+10);
            Pump(retry,t+20);
            Pump(host,t+30);
        }
        Check(!host.Parked(ticket.Player) && !retry.Playing && restored==2,
            "host accepted second anchor before guest received confirmation");
        uint deadline = (uint)host.Tracks[ticket.Player].ReceivedAt+PoseSession.EquipmentGraceMs;
        Check(host.Tracks[ticket.Player].EquipmentFrame.LeftGun.Item==79,
            "neutral restart tracking retains the prior hand snapshot");
        retry.Dispose();
        int magazines = 0;
        host.SpawnPersonal = (content,item,_) =>
        {
            if (content==80 && item.Seed==-21) { magazines++; return true; }
            Check(content==79 && item.Seed==-20 && item.Gun.Chamber==25,"only the new held gun can drop");
            drops++;
            return true;
        };
        for (uint t=37000;t<deadline-1;t+=2000) Hold(t);
        Hold(deadline-1);
        Check(drops==1 && host.Parked(ticket.Player),"fresh grace period belongs to the second loss");
        Hold(deadline);
        uint handMask = 1u << (Appearance.PhysicalSlots+Appearance.Capacity);
        var frozen = buyer.Looks[ticket.Player];
        Check(drops==2 && magazines==1 &&
            host.Looks[ticket.Player].RemovedGear==(handMask | (1u << Appearance.PhysicalSlots)) &&
            frozen.Sequence[0]==3 && frozen.Items[0]==77 && frozen.RemovedGear==handMask,
            "lost outfit relay clears the dropped hand gun once without applying a different pocket layout");
        Hold(deadline+500);
        Hold(deadline+2500);
        Hold(deadline+4500);
        Hold(deadline+5500);
        Check(frozen.Sequence[0]==4 && frozen.RemovedGear==host.Looks[ticket.Player].RemovedGear &&
            frozen.Worn[3]==0 && host.Looks[ticket.Player].Worn[3]==0 && frozen.PocketMasks[3]==2 &&
            frozen.Items[0]==80 && frozen.Items[1]==77 && frozen.FittingCount==look.FittingCount &&
            drops==2 && magazines==1 && buyer.Parked(ticket.Player) && host.Parked(ticket.Player),
            "final outfit repairs the pocket map without spawning again or reviving the connection");
        Console.WriteLine($"PASS parked outfit repair with missed {(paged ? "first page" : "single packet")}");
        Console.WriteLine("PASS interrupted second restart drops new hand gun once while third player keeps original");
        Console.WriteLine("PASS reordered holster, deadline pickup, guest restart and stale grip and gear rejection");
    }
}
