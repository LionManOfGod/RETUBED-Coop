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

        // Model the native lookup: socket 3 is this barrel's attachment mount.
        // A device under a sight, or mounted elsewhere, is outside that path.
        bool? Muzzle(ShotRequest request,ExtractedItem.Mount part)
        {
            Check(request.Weapon==77 && request.Barrel==0 && part.Parent==0,"probe only direct firearm sockets");
            if (part.Socket!=3) return false;
            return part.Item==90 ? true : (bool?)null;
        }
        var suppressor = new ExtractedItem.Mount { Item=90, Socket=3 };
        var otherParts = new[] { Part(55), new ExtractedItem.Mount { Item=90, Parent=1, Socket=3 }, Part(90) };
        Outfit(9,480);
        var omitted = Fire(500,1,default);
        Check(!host.AwaitingShotDevices(omitted,false,Muzzle),"no current hand evidence preserves native shots");
        Send(0,new[] { Part(55),suppressor });
        Send(1,otherParts);
        PumpUntil(host,495,() => host.AwaitingShotDevices(omitted,false,Muzzle) &&
            !host.AwaitingShotDevices(Fire(500,2,default),true,Muzzle),"only a direct barrel device contradicts a bare shot");
        Check(host.OwnsShot(omitted) && !host.AwaitingShotDevices(Fire(500,1,direct),false,Muzzle) &&
            host.AwaitingShotDevices(Fire(630,1,default),false,Muzzle) &&
            !host.AwaitingShotDevices(Fire(631,1,default),false,Muzzle),"honest fitted claim and bare evidence age");
        Hands(10,520,true);
        Check(host.OwnsShot(omitted) && host.AwaitingShotDevices(omitted,true,Muzzle),
            "moving the fitted gun across hands does not prove a detach");
        Outfit(11,580);
        Check(host.AwaitingShotDevices(omitted,true,Muzzle),"a partial replacement outfit cannot release a bare claim");
        Send(0,new[] { new ExtractedItem.Mount { Item=99, Socket=3 } });
        PumpUntil(host,595,() => !host.AwaitingShotDevices(Fire(600,1,new ShotModifiers(.5f,99)),true),
            "unknown accessory record arrived");
        Check(host.AwaitingShotDevices(omitted,true,Muzzle) &&
            !host.AwaitingShotDevices(Fire(600,1,default),false,Muzzle),"unknown accessory cannot prove or disprove a bare claim");
        Outfit(12,680);
        Send(0,otherParts);
        PumpUntil(host,695,() => !host.AwaitingShotDevices(omitted,true,Muzzle),
            "same pistol after a real detach releases the original shot");
        Check(host.OwnsShot(omitted) && host.AwaitingShotDevices(Fire(429,1,default),true,Muzzle),
            "late bare snapshots cannot release expired shots");
        Console.WriteLine("PASS omitted direct muzzle, ordinary supports, incomplete evidence and confirmed detach");
    }
}
