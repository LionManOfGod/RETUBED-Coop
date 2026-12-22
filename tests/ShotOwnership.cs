using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Allow loopback delivery to finish without advancing the simulated game clock.
    static void PumpUntil(PoseSession peer,long now,Func<bool> received,string expectation)
    {
        Check(SpinWait.SpinUntil(() => { peer.Pump(now); return received(); },1000),expectation);
    }

    static void FrozenGunIdentity()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        guest.Publish(Frame(1,10));
        PumpUntil(host,20,() => host.Tracks.ContainsKey(guest.LocalId),"guest arrived before campaign");
        host.StartCampaign(501,30);
        PumpUntil(guest,40,() => guest.CampaignSeed==501,"campaign offered");
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        PumpUntil(host,60,() => host.Playing,"host accepted guest layout");
        PumpUntil(guest,70,() => guest.Playing,"guest entered campaign");
        var pose = Frame(2,80);
        HeldGun Gun(uint token) => new HeldGun(77,pose.Head,pose.Head,token);
        guest.Publish(new PoseFrame(2,80,pose.Head,pose.LeftHand,pose.RightHand,Gun(1),Gun(2)));
        PumpUntil(host,90,() => host.Tracks.TryGetValue(guest.LocalId,out var active) &&
            active.Latest.Sequence==2,"held pistols arrived before the outfit");
        long accepted = host.Accepted, rejected = host.Rejected;
        var look = new Appearance { Height=1.7f };
        guest.PublishLook(look,0);
        for (int side=0; side<2; side++)
            guest.PublishPersonal(look,Appearance.Capacity+side,(uint)(1+side),77,
                new ExtractedItem(100+side,null,new ExtractedItem.Weapon { Chamber=25 }));
        PumpUntil(host,90,() => host.Accepted+host.Rejected>=accepted+rejected+3,"outfit and both hand records arrived");
        Check(host.Rejected==rejected && host.Tracks[guest.LocalId].Latest.LeftGun.Token==1,
            "both held pistols registered before the swap");
        guest.Publish(new PoseFrame(3,80,pose.Head,pose.LeftHand,pose.RightHand,Gun(3),Gun(2)));
        PumpUntil(host,100,() => host.Tracks[guest.LocalId].Latest.Sequence==3,"same-stamp swap arrived");
        var mismatch = new ShotRequest(guest.LocalId,1,95,77,25,pose.LeftHand,token:3);
        var track = host.Tracks[guest.LocalId];
        Check(track.Latest.LeftGun.Token==3 && !host.AwaitingDraw(mismatch,track),
            "muzzle movement cannot defer a contradictory hand record at the same pose stamp");
        // The final pose beats the next outfit. The left pistol is a different
        // copy of the same model, and the right pistol has never moved.
        guest.Publish(new PoseFrame(4,120,pose.Head,pose.LeftHand,pose.RightHand,Gun(3),Gun(2)));
        PumpUntil(host,130,() => host.Tracks[guest.LocalId].Latest.Sequence==4,"final swap arrived");
        Check(host.Tracks[guest.LocalId].EquipmentFrame.LeftGun.Token==3,"freeze the replacement gun");
        host.DropWearable = (_,_,_,_,_) => false;
        int dropped = 0;
        host.SpawnPersonal = (content,item,point) =>
        {
            Check(content==77 && item.Seed==101 && point.Equals(pose.RightHand),
                "do not drop an obsolete snapshot for the same model");
            dropped++;
            return true;
        };
        host.Pump(30130);
        host.Pump(31130);
        Check(dropped==1 && host.Looks[guest.LocalId].RemovedGear==(1u << (Appearance.PhysicalSlots+Appearance.Capacity+1)),
            "only the unchanged pistol gets a drop receipt");
        Console.WriteLine("PASS frozen same-model replacement drops only the matching instance");
    }

    static void ShotOwnership()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var guest = new PoseSession(key,1,bind,host.LocalEndpoint);
        var pose = Frame(1,50);
        var near = pose.Head;
        var far = new TrackedPose(near.X+1,near.Y,near.Z,0,0,0,1);
        var first = new HeldGun(77,near,near,token:1);
        var second = new HeldGun(77,far,far,token:2);
        void Hold(uint seq, HeldGun left, HeldGun right)
        {
            guest.Publish(new PoseFrame(seq,seq*50,near,near,far,left,right));
            PumpUntil(host,seq*50+5,() => host.Tracks.TryGetValue(guest.LocalId,out var t) &&
                t.Latest.Sequence==seq,"held pose "+seq);
        }
        bool Owns(uint token, TrackedPose muzzle, uint weapon=77) =>
            host.OwnsShot(new ShotRequest(guest.LocalId,2,host.Tracks[guest.LocalId].Latest.TimeMilliseconds,
                weapon,25,muzzle,token:token));

        Check(!new PoseFrame(1,50,near,near,far,first,first).IsValid &&
            !new HeldGun(77,near,near,token:1025).ValidFor(near),
            "an instance cannot occupy two hands or exceed the per-player token limit");
        Hold(1,default,default);
        ShotRequest early = default, swing = default;
        host.ShotReceived += shot =>
        {
            if (shot.Sequence==1) early=shot;
            if (shot.Sequence==2) swing=shot;
        };
        Check(guest.RequestShot(77,25,near,70,token:1),"send draw before its pose");
        PumpUntil(host,75,() => early.Sequence==1,"early shot arrived");
        Check(early.Token==1 && !host.OwnsShot(early) && host.AwaitingDraw(early,host.Tracks[guest.LocalId]),
            "request alone must wait for the draw");
        Hold(2,first,default);
        Check(host.OwnsShot(early),"draw pose confirms earlier request");
        Check(!Owns(2,near) && !Owns(0,near) && !Owns(1,near,78),"match both model and nonzero instance");
        Hold(3,first,second);
        Check(Owns(1,near) && Owns(2,far) && !Owns(2,near) && !Owns(1,far),
            "same-model guns must match their own muzzles");
        Hold(4,second,first);
        Check(Owns(1,near) && Owns(2,far),"identity follows either hand");
        Hold(5,default,new HeldGun(77,near,near,token:2));
        Check(!Owns(1,near) && Owns(2,near),"same-model replacement at the same muzzle");
        var track = host.Tracks[guest.LocalId];
        Check(guest.RequestShot(77,25,far,275,token:2),"send a moving muzzle ahead of its pose");
        PumpUntil(host,280,() => swing.Sequence==2,"moving shot arrived");
        Check(swing.Token==2 && !host.OwnsShot(swing) && host.AwaitingDraw(swing,track),
            "moving muzzle waits without authorizing a projectile");
        Check(!host.AwaitingDraw(new ShotRequest(guest.LocalId,3,250,77,25,far,token:2),track) &&
            !host.AwaitingDraw(new ShotRequest(guest.LocalId,3,275,78,25,far,token:2),track),
            "same-stamp mismatch and wrong model cannot wait for a swing");
        Hold(6,default,second);
        Check(host.OwnsShot(swing) && !host.AwaitingDraw(swing,track),"later pose confirms the moving muzzle");
        guest.Publish(new PoseFrame(7,350,near,near,far,rightGun:second,rightGrip:new Grip(7,1)));
        PumpUntil(host,355,() => track.Latest.Sequence==7,"shared grip arrived");
        var shared = new ShotRequest(guest.LocalId,3,375,77,25,near,token:2);
        Check(track.Latest.RightGrip.Id==7 && !host.OwnsShot(shared) && !host.AwaitingDraw(shared,track),
            "a shared grip cannot wait for a personal shot");
        Hold(8,default,new HeldGun(77,near,near));
        Check(!Owns(0,near) && !Owns(2,near),"unidentified visual cannot authorize a shot");
        var pending = new ShotRequest(guest.LocalId,4,425,77,25,near,token:1);
        Check(host.AwaitingDraw(pending,track),"fresh draw waits while standing");
        track.ObserveLife(new HealthSnapshot(1,0,Life.Down,30000));
        Check(!host.AwaitingDraw(pending,track),"down cancels pending draw");
        track.ObserveLife(new HealthSnapshot(2,1));
        Hold(9,first,default);
        Check(!Owns(1,near) && host.OwnsShot(new ShotRequest(guest.LocalId,3,450,77,25,near,
            token:1,healthRevision:2)),"only a fresh shot observing revival can fire");
        Console.WriteLine("PASS personal shot instance, reordered draw, hand swap and same-model replacement");
    }
}
