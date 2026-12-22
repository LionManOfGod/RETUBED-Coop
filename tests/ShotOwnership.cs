using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void FrozenGunIdentity()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.StartCampaign(501,30);
        Pump(guest,40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Pump(host,60);
        Pump(guest,70);
        var pose = Frame(2,80);
        HeldGun Gun(uint token) => new HeldGun(77,pose.Head,pose.Head,token);
        guest.Publish(new PoseFrame(2,80,pose.Head,pose.LeftHand,pose.RightHand,Gun(1),Gun(2)));
        var look = new Appearance { Height=1.7f };
        guest.PublishLook(look,0);
        for (int side=0; side<2; side++)
            guest.PublishPersonal(look,Appearance.Capacity+side,(uint)(1+side),77,
                new ExtractedItem(100+side,null,new ExtractedItem.Weapon { Chamber=25 }));
        Pump(host,90);
        Check(host.Rejected==0 && host.Tracks[guest.LocalId].Latest.LeftGun.Token==1,
            "both held pistols registered before the swap");
        // The final pose beats the next outfit. The left pistol is a different
        // copy of the same model, and the right pistol has never moved.
        guest.Publish(new PoseFrame(3,120,pose.Head,pose.LeftHand,pose.RightHand,Gun(3),Gun(2)));
        Pump(host,130);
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
        Pump(host,30130);
        Pump(host,31130);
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
        void Pump(long time) { Thread.Sleep(15); host.Pump(time); }
        void Hold(uint seq, HeldGun left, HeldGun right)
        {
            guest.Publish(new PoseFrame(seq,seq*50,near,near,far,left,right));
            Pump(seq*50+5);
        }
        bool Owns(uint token, TrackedPose muzzle, uint weapon=77) =>
            host.OwnsShot(new ShotRequest(guest.LocalId,2,host.Tracks[guest.LocalId].Latest.TimeMilliseconds,
                weapon,25,muzzle,token:token));

        Hold(1,default,default);
        ShotRequest early = default;
        host.ShotReceived += shot => early=shot;
        Check(guest.RequestShot(77,25,near,70,token:1),"send draw before its pose");
        Pump(75);
        Check(early.Token==1 && !host.OwnsShot(early),"request alone cannot prove ownership");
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
        Hold(6,default,new HeldGun(77,near,near));
        Check(!Owns(0,near) && !Owns(2,near),"unidentified visual cannot authorize a shot");
        var track = host.Tracks[guest.LocalId];
        track.ObserveLife(new HealthSnapshot(1,0,Life.Down,30000));
        Check(!host.AwaitingDraw(early,track),"down cancels pending draw");
        track.ObserveLife(new HealthSnapshot(2,1));
        Hold(7,first,default);
        Check(!Owns(1,near) && host.OwnsShot(new ShotRequest(guest.LocalId,3,350,77,25,near,
            token:1,healthRevision:2)),"only a fresh shot observing revival can fire");
        Console.WriteLine("PASS personal shot instance, reordered draw, hand swap and same-model replacement");
    }
}
