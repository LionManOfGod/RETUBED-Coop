using System;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void ShotDevices()
    {
        ExtractedItem.Mount Part(uint item,byte parent=0) => new() { Item=item, Parent=parent };
        var direct = new ShotModifiers(.5f,90);
        var chain = new ShotModifiers(.5f,90,91);
        var mounted = new[] { Part(55), Part(90), Part(91,2) };
        Check(PoseSession.ContainsDeviceChain(mounted,direct) &&
            PoseSession.ContainsDeviceChain(mounted,chain) &&
            PoseSession.ContainsDeviceChain(new[] { Part(90),Part(90),Part(91,2) },chain),
            "follow one complete muzzle branch past unrelated sights and duplicate models");
        Check(!PoseSession.ContainsDeviceChain(mounted,new ShotModifiers(.5f,91,90)) &&
            !PoseSession.ContainsDeviceChain(mounted,new ShotModifiers(.5f,90,90)) &&
            !PoseSession.ContainsDeviceChain(new[] { Part(90),Part(91) },chain) &&
            !PoseSession.ContainsDeviceChain(Array.Empty<ExtractedItem.Mount>(),direct),
            "reversed, reused, sibling and missing devices cannot supply a chain");

        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        guest.Publish(Frame(1,10));
        PumpUntil(host,20,() => host.Tracks.ContainsKey(guest.LocalId),"device guest joined");
        host.StartCampaign(501,30);
        PumpUntil(guest,40,() => guest.CampaignSeed==501,"device campaign offered");
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        PumpUntil(host,60,() => host.Playing,"device layout accepted");
        PumpUntil(guest,70,() => guest.Playing,"device guest entered");
        var look = new Appearance { Height=1.7f };
        var p = Frame(2,80);
        var left = new HeldGun(77,p.Head,p.Head,1);
        var right = new HeldGun(77,p.Head,p.Head,2);
        ShotRequest Fire(uint time,uint token,ShotModifiers mods) =>
            new(guest.LocalId,1,time,77,25,p.Head,mods,token:token);
        void Hands(uint seq,uint stamp,bool swap)
        {
            guest.Publish(new PoseFrame(seq,stamp,p.Head,p.LeftHand,p.RightHand,swap ? right : left,swap ? left : right));
            PumpUntil(host,stamp+5,() => host.Tracks[guest.LocalId].Latest.Sequence==seq,"held pair arrived");
        }
        void Outfit(uint seq,uint stamp)
        {
            Hands(seq,stamp,false);
            guest.PublishLook(look,0);
            PumpUntil(host,stamp+10,() => host.Looks.TryGetValue(guest.LocalId,out var received) &&
                received.Sequence[0]==look.Sequence[0],"updated device outfit arrived");
        }
        void Send(int side,ExtractedItem.Mount[] parts,uint? token=null) =>
            guest.PublishPersonal(look,Appearance.Capacity+side,token ?? (uint)(side+1),77,
                new ExtractedItem(444,null,new ExtractedItem.Weapon { Mounts=parts }));

        Outfit(2,80);
        var shot = Fire(120,1,chain);
        var other = Fire(120,2,chain);
        Check(host.OwnsShot(shot) && !host.AwaitingShotDevices(shot,false),"no snapshot preserves native firing");
        Send(0,Array.Empty<ExtractedItem.Mount>());
        Send(1,mounted);
        PumpUntil(host,95,() => host.AwaitingShotDevices(shot,false) &&
            !host.AwaitingShotDevices(other,true),"only the other same-model gun carries both devices");
        Check(host.OwnsShot(shot) && !host.AwaitingShotDevices(Fire(120,1,default),false) &&
            host.AwaitingShotDevices(Fire(230,1,direct),false) &&
            !host.AwaitingShotDevices(Fire(231,1,direct),false),"unmodified shot and 150 ms evidence limit");

        for (uint seq=3; seq<=5; ++seq)
        {
            uint stamp = 110+(seq-3)*30;
            Hands(seq,stamp,seq%2 == 1);
            var bare = Fire(stamp+5,1,chain);
            var fitted = Fire(stamp+5,2,chain);
            Check(host.OwnsShot(bare) && host.OwnsShot(fitted) &&
                host.AwaitingShotDevices(bare,false) && !host.AwaitingShotDevices(fitted,true),
                "fresh device evidence follows each token through repeated hand swaps");
        }
        Check(host.AwaitingShotDevices(Fire(230,1,chain),false) &&
            !host.AwaitingShotDevices(Fire(231,1,chain),false) &&
            host.AwaitingShotDevices(Fire(231,2,chain),true),
            "swapping hands cannot refresh stale bare or fitted evidence");

        Outfit(6,180);
        Check(host.AwaitingShotDevices(shot,true),"new outfit alone cannot clear a pending contradiction");
        Send(0,new[] { Part(90) });
        PumpUntil(host,195,() => !host.AwaitingShotDevices(Fire(120,1,direct),true),"first device confirmed");
        Check(host.AwaitingShotDevices(shot,true) && !host.AwaitingShotDevices(shot,false),
            "a pending chain still needs both devices, a later detach cannot disprove an earlier shot");
        Outfit(7,280);
        Send(0,mounted);
        PumpUntil(host,295,() => !host.AwaitingShotDevices(shot,true),"rapid attachment confirmed within shot window");
        Check(host.OwnsShot(shot),"updated device evidence preserves the held weapon");
        Outfit(8,380);
        Send(0,mounted);
        Send(1,mounted,1);
        var duplicate = Fire(400,1,chain);
        PumpUntil(host,395,() => host.AwaitingShotDevices(duplicate,false),
            "duplicate current hand tokens require unambiguous evidence");
        Check(host.AwaitingShotDevices(duplicate,true),"duplicate token cannot release a pending claim");
        Console.WriteLine("PASS personal muzzle device branches, same-model isolation, hand swaps and rapid attachment timing");
    }
}
