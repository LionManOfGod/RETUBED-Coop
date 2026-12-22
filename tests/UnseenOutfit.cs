using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using RetubedCoop;

static partial class Program
{
    // An observer that missed every complete outfit still receives the relay
    // for the owner's pose. Exercise the parked receiver, not a native drop.
    static void UnseenOutfit()
    {
        const uint lobby = 12, room = lobby ^ 0x43414D50u;
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,lobby,bind) { CampaignEnabled=true };
        using var owner = new PoseSession(key,lobby,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var viewer = new PoseSession(key,lobby,bind,host.LocalEndpoint) { CampaignEnabled=true };
        ulong id = owner.LocalId;
        viewer.Publish(Frame(1,10));
        owner.Publish(Frame(1,10));
        PumpUntil(host,20,()=>host.Tracks.Count==2,"admit observer before outfit loss");
        host.StartCampaign(18,30);
        host.ConfirmLayout(73);
        foreach (var peer in new[]{owner,viewer})
        {
            PumpUntil(peer,40,()=>peer.CampaignSeed==18,"offer observer campaign");
            peer.ConfirmLayout(73);
            peer.Pump(50);
        }
        PumpUntil(host,60,()=>host.Playing,"start observer campaign");
        foreach (var peer in new[]{owner,viewer}) PumpUntil(peer,70,()=>peer.Playing,"observer peers ready");
        viewer.Publish(Frame(2,80));
        PumpUntil(host,80,()=>host.Tracks.ContainsKey(viewer.LocalId),"observer route present");
        owner.Publish(Frame(2,90));
        PumpUntil(host,90,()=>host.Tracks.ContainsKey(id),"host saw guest");
        PumpUntil(viewer,91,()=>viewer.Tracks.ContainsKey(id),"observer saw only relayed pose");
        var track = viewer.Tracks[id];
        viewer.Pump(3200);
        Check(viewer.Parked(id) && !viewer.Looks.ContainsKey(id),"no outfit arrived before parking");
        var socket = (Socket)typeof(PoseSession).GetField("socket",BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(host);
        long now=3201;
        void Deliver(byte[] bytes,bool expected)
        {
            long accepted=viewer.Accepted, rejected=viewer.Rejected;
            socket.SendTo(bytes,viewer.LocalEndpoint);
            PumpUntil(viewer,now,()=>viewer.Accepted+viewer.Rejected>accepted+rejected,"parked packet processed");
            Check(viewer.Accepted-accepted==(expected ? 1 : 0) && viewer.Rejected-rejected==(expected ? 0 : 1),
                "unexpected parked packet result " + bytes[3]);
        }
        void Notice(uint seq,uint mask,bool expected=true)
        {
            var bytes = new byte[40];
            PosePacket.WriteHeader(bytes,key.ToByteArray(),room,50,id);
            PosePacket.Write(bytes,32,seq);
            PosePacket.Write(bytes,36,mask);
            Deliver(bytes,expected);
        }
        var gear = new Appearance { Height=1.7f, Count=2 };
        gear.Worn[0]=91;
        gear.WearTokens[0]=7;
        for (int i=0;i<2;i++)
        {
            gear.Items[i]=(uint)(75+i);
            gear.Scale[i]=1;
            gear.Mounts[i]=new TrackedPose(.2f,-.5f,0,0,0,0,1);
        }
        byte[] Outfit(uint seq,uint stamp=90)
        {
            var bytes = new byte[Appearance.MaxSnapshot];
            gear.Sequence[0]=unchecked(seq-1);
            int length=gear.Encode(bytes,key.ToByteArray(),room,id,0,stamp);
            Array.Resize(ref bytes,length);
            return bytes;
        }
        var first=Outfit(uint.MaxValue);
        Deliver(first,false);
        Notice(uint.MaxValue,0,false);
        Check(!viewer.Looks.ContainsKey(id),"no look allocated without a valid notice");
        Notice(uint.MaxValue,1);
        Deliver(first,true);
        var look=viewer.Looks[id];
        Check(look.Seen[0] && look.Sequence[0]==uint.MaxValue && look.RemovedGear==1 && look.Worn[0]==0,
            "missed first complete outfit recovered with the original removal");

        // Sequence zero is newer after wrap. Never apply packed bits from
        // either a stale completed outfit or a superseded pending notice.
        const uint pocket=1u<<Appearance.PhysicalSlots;
        Notice(0,pocket);
        Notice(uint.MaxValue,2,false);
        Check(look.RemovedGear==1,"older completed mask cannot modify newer recovery");
        // One return pose, no fresh outfit, then another outage before repair.
        var pose=new PosePacket(id,Frame(3,3201));
        var packet=new byte[pose.Length];
        Check(pose.Encode(packet,key.ToByteArray(),room),"encode short-lived owner return");
        Deliver(packet,true);
        Check(!viewer.Parked(id) && track.MissingOutfit==null,"live pose cancels pending repair");
        now=6400;
        viewer.Pump(now);
        Check(viewer.Parked(id),"owner parked again without another outfit");
        Deliver(Outfit(0),false);
        Notice(uint.MaxValue,2,false);
        Notice(0,pocket<<1);
        Deliver(Outfit(0),true);
        Check(look.RemovedGear==(pocket | (pocket<<1)) && look.Sequence[0]==0,
            "same sequence accumulates removals across two outages");
        Notice(1,pocket<<1);
        Notice(0,pocket,false);
        Deliver(Outfit(0),false);
        gear.WearTokens[0]=8;
        gear.FittingCount=Appearance.MaxFittings;
        for (int i=0;i<gear.FittingCount;i++)
            gear.Fittings[i]=new Appearance.Fitting { Parent=0, ParentId=gear.Items[0], Item=81, Pose=gear.Mounts[0] };
        var final=Outfit(1);
        var head=new byte[Appearance.MaxSize];
        var tail=new byte[Appearance.Prefix+final.Length-Appearance.MaxSize];
        Array.Copy(final,head,head.Length);
        Array.Copy(final,tail,Appearance.Prefix);
        Array.Copy(final,head.Length,tail,Appearance.Prefix,final.Length-head.Length);
        head[3]=Appearance.First;
        tail[3]=Appearance.Last;
        Deliver(tail,true);
        Check(look.Sequence[0]==0 && look.RemovedGear==(pocket | (pocket<<1)),"incomplete repair leaves outfit intact");
        Deliver(head,true);
        Notice(0,pocket,false);
        Check(look.Sequence[0]==1 && look.Worn[0]==91 && look.WearTokens[0]==8 && look.RemovedGear==(pocket<<1) &&
            look.FittingCount==Appearance.MaxFittings && viewer.Parked(id) && track.ReceivedAt==3201,
            "different layout keeps only current pocket removals and its replacement hat");
        // The last relayed pose was stamped 3201. The host could accept an
        // outfit 150 ms ahead when the matching pose datagram was lost.
        gear.FittingCount=0;
        var oldFull=Outfit(2,3351);
        gear.FittingCount=Appearance.MaxFittings;
        var oldPaged=Outfit(3,3351);
        void Pages(byte[] outfit)
        {
            Array.Copy(outfit,head,head.Length);
            Array.Copy(outfit,tail,Appearance.Prefix);
            Array.Copy(outfit,head.Length,tail,Appearance.Prefix,outfit.Length-head.Length);
            head[3]=Appearance.First;
            tail[3]=Appearance.Last;
        }
        Notice(3,1);
        Pages(oldPaged);
        Deliver(tail,true);
        var resumed=new PosePacket(id,Frame(4,3351));
        var live=new byte[resumed.Length];
        Check(resumed.Encode(live,key.ToByteArray(),room),"short restart with matching sender timestamp");
        now=6401;
        Deliver(live,true);
        Check(!viewer.Parked(id) && track.MissingOutfit==null && track.LastWearNotice==3 &&
            !track.PredatesResume(3351) && look.Sequence[0]==1 && look.Worn[0]==0,
            "resumed pose cancels repair but preserves the transfer floor");
        Deliver(head,false);
        Deliver(oldFull,false);
        Check(look.Sequence[0]==1 && look.Worn[0]==0 && look.RemovedGear==(1u | (pocket<<1)),
            "delayed page and unseen full outfit cannot undo a transfer at the resume stamp");

        // Hand counters are independent. A real newer paged replacement can
        // still arrive before the sender's next pose.
        var hand=new byte[Appearance.HandSize];
        for (int i=0;i<=Appearance.Fingers;i++) gear.Hands[0][i]=gear.Mounts[0];
        Check(gear.Encode(hand,key.ToByteArray(),room,id,1,3351)==hand.Length,"hand packet");
        Deliver(hand,true);
        gear.WearTokens[0]=9;
        Pages(Outfit(4,3352));
        Deliver(head,true);
        Check(look.Sequence[0]==1 && look.Worn[0]==0,"fresh first page keeps the masked look");
        Deliver(tail,true);
        Check(look.Sequence[1]==1 && look.Sequence[0]==4 && look.RemovedGear==0 &&
            look.WearTokens[0]==9 && look.Worn[0]==91,"newer complete live replacement clears old mask");
        Console.WriteLine("PASS active observer rejects pre-return pages and full outfits at the resume stamp");
        Console.WriteLine("PASS missed first outfit, pending mask rollover, stale notice and paged replacement");
    }
}
