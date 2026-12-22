using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RestartAppearance()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var viewer = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(long now)
        {
            Thread.Sleep(12);
            host.Pump(now);
            Thread.Sleep(12);
            guest.Pump(now+1);
            viewer.Pump(now+1);
        }
        viewer.Publish(Frame(1,10));
        guest.Publish(Frame(1,10));
        Pump(20);
        host.StartCampaign(18,30);
        Pump(40);
        foreach (var peer in new[] {host,guest,viewer}) peer.ConfirmLayout(73);
        guest.Pump(50);
        viewer.Pump(50);
        Pump(60);
        viewer.Publish(Frame(2,70));
        Pump(80);
        var pose = Frame(2,90);
        var id = guest.LocalId;
        HeldGun Gun(uint token) => new HeldGun(77,pose.Head,pose.Head,token:token);
        var outfit = new Appearance { Height=1.65f };
        outfit.Worn[0] = 91;
        outfit.WearTokens[0] = 6;
        guest.Publish(new PoseFrame(2,90,pose.Head,pose.LeftHand,pose.RightHand,Gun(7)));
        guest.PublishLook(outfit,0);
        guest.PublishPersonal(outfit,Appearance.Capacity,7,77,
            new ExtractedItem(-10,null,new ExtractedItem.Weapon { Chamber=25 }));
        Pump(100);
        var visible = viewer.Looks[id];
        Check(visible.Worn[0] == 91 && viewer.Tracks[id].Latest.LeftGun.Token == 7,"initial observer outfit");
        host.DropWearable = (_,_,_,_,_) => true;
        host.SpawnPersonal = (_,_,_) => true;
        int removed = 0;
        guest.RemoveWearable = (_,_) => removed++;
        for (uint t=2000;t<=30000;t+=2000)
        {
            viewer.Publish(Frame(t,t));
            Pump(t);
        }
        Pump(30100);
        uint mask = 1u | (1u << (Appearance.PhysicalSlots+Appearance.Capacity));
        Check(visible.RemovedGear == mask && visible.Worn[0] == 0,"parked hat and pistol hidden");
        guest.Publish(Frame(3,30200));
        Pump(30200);
        Check(removed == 2,"guest acknowledged both transfers");

        // Keep an unseen outfit and hand update in flight until after the
        // accepted pose. Both are still within the normal packet age window.
        const uint room = 12u ^ 0x43414D50u;
        var stale = new byte[Appearance.MaxSize];
        int size = outfit.Encode(stale,key.ToByteArray(),room,id,0,30200);
        var hand = new byte[Appearance.HandSize+32];
        for (int i=0;i<=Appearance.Fingers;i++) outfit.Hands[0][i] = EnemySnapshot.Identity;
        outfit.HeldItems[0] = 92;
        outfit.HeldOffsets[0] = EnemySnapshot.Identity;
        int handSize = outfit.Encode(hand,key.ToByteArray(),room,id,1,30200);
        // The pocket layout needs two pages. Verify the late pair would
        // otherwise assemble, even with the tail arriving first.
        outfit.Count = 1;
        outfit.Items[0] = 77;
        outfit.Mounts[0] = new TrackedPose(-.2f,-.5f,0,0,0,0,1);
        outfit.Scale[0] = 1;
        outfit.FittingCount = Appearance.MaxFittings;
        for (int i=0;i<outfit.FittingCount;i++)
            outfit.Fittings[i] = new Appearance.Fitting {
                Parent=0, ParentId=77, Item=(uint)(100+i), Pose=EnemySnapshot.Identity
            };
        var page = new byte[Appearance.MaxSnapshot];
        int full = outfit.Encode(page,key.ToByteArray(),room,id,0,30200);
        Check(full > Appearance.MaxSize,"return fixture requires paged outfit");
        var tail = new byte[Appearance.Prefix+full-Appearance.MaxSize];
        Array.Copy(page,tail,Appearance.Prefix);
        Array.Copy(page,Appearance.MaxSize,tail,Appearance.Prefix,full-Appearance.MaxSize);
        page[3] = Appearance.First;
        tail[3] = Appearance.Last;
        var control = new Appearance();
        Check(control.ReceivePage(tail,tail.Length,30200,out int complete) && complete == 0 &&
            control.ReceivePage(page,Appearance.MaxSize,30200,out complete) && complete == full &&
            control.Items[0] == 77 && control.FittingCount == Appearance.MaxFittings,
            "old pocket and fittings are valid when delivered out of order");
        guest.Publish(new PoseFrame(4,30300,pose.Head,pose.LeftHand,pose.RightHand,Gun(7),Gun(8),
            movement:PoseFrame.MovementSample));
        Pump(30300);
        var raw = host.Tracks[id].Latest;
        var observed = viewer.Tracks[id].Latest;
        Check(raw.LeftGun.Token == 7 && host.VisibleGun(id,raw.LeftGun).Item == 0 &&
            host.VisibleGun(id,raw.RightGun).Token == 8 && host.VisibleGun(viewer.LocalId,raw.LeftGun).Token == 7,
            "host hides only the transferred owner and instance without changing tracking");
        Check(observed.Sequence == 4 && observed.LeftGun.Item == 0 && observed.LeftGun.Token == 0 &&
            observed.RightGun.Token == 8 && observed.Movement == PoseFrame.MovementSample,
            "relay preserves identical replacement and movement");
        var sender = (Socket)typeof(PoseSession).GetField("socket",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(guest);
        sender.SendTo(stale,size,SocketFlags.None,host.LocalEndpoint);
        sender.SendTo(hand,handSize,SocketFlags.None,host.LocalEndpoint);
        Pump(30350);
        foreach (var look in new[] { host.Looks[id], visible })
            Check(look.Sequence[0] == 1 && !look.Seen[1] && look.RemovedGear == mask,
                "late pre-return appearance cannot clear the mask or restore old hands");
        long rejected = host.Rejected;
        sender.SendTo(tail,host.LocalEndpoint);
        sender.SendTo(page,Appearance.MaxSize,SocketFlags.None,host.LocalEndpoint);
        Pump(30375);
        Check(host.Rejected == rejected+2,"both pre-return outfit pages rejected before staging");
        foreach (var look in new[] { host.Looks[id], visible })
            Check(look.Sequence[0] == 1 && look.Count == 0 && look.FittingCount == 0 && look.RemovedGear == mask,
                "late pages cannot restore an old pocket or its fittings");

        outfit.WearTokens[0] = 9;
        outfit.Mounts[0] = new TrackedPose(.3f,-.4f,0,0,0,0,1);
        outfit.Fittings[Appearance.MaxFittings-1].Item = 181;
        guest.Publish(new PoseFrame(5,30400,pose.Head,pose.LeftHand,pose.RightHand,Gun(8),Gun(7)));
        guest.PublishLook(outfit,0);
        Pump(30400);
        observed = viewer.Tracks[id].Latest;
        Check(visible.Worn[0] == 91 && visible.WearTokens[0] == 9 && visible.RemovedGear == 0 &&
            observed.LeftGun.Token == 8 && observed.RightGun.Item == 0,
            "same-model replacements survive hand swaps and an updated outfit");
        foreach (var look in new[] { host.Looks[id], visible })
            Check(look.Sequence[0] == outfit.Sequence[0] && look.Count == 1 && look.Items[0] == 77 &&
                look.Mounts[0].Equals(outfit.Mounts[0]) && look.FittingCount == Appearance.MaxFittings &&
                look.Fittings[Appearance.MaxFittings-1].Item == 181,
                "fresh paged outfit replaces the stale mount and tail fitting");

        // Filtering one hand must preserve the variable-length equipment
        // and grip reference at the end of the observer's pose packet.
        TrackedPose Point(float x,float y) => new TrackedPose(x,y,-2,0,0,0,1);
        var pockets = new Holster[Holster.Count];
        pockets[0] = new Holster(2,Point(-.1f,1));
        pockets[Holster.Count-1] = new Holster(Holster.Occupied,Point(.4f,1.2f));
        var moving = new PoseFrame(6,30500,Point(.2f,1.7f),Point(-.2f,1.4f),Point(.5f,1.5f),
            leftGun:Gun(7),rightGrip:new Grip(14,3,188),leftSlot:new Holster(1,Point(-.2f,.9f)),
            rightSlot:new Holster(3,Point(.3f,.9f)),pockets:pockets,
            rightReference:new TrackedPose(.02f,.03f,.01f,0,0,0,1),movement:PoseFrame.MovementSample|3);
        guest.Publish(moving);
        Pump(30500);
        raw = host.Tracks[id].Latest;
        observed = viewer.Tracks[id].Latest;
        Check(raw.LeftGun.Token == 7 && host.VisibleGun(id,raw.LeftGun).Item == 0 && observed.LeftGun.Item == 0,
            "retired gun stays hidden while moving");
        foreach (var frame in new[] { raw, observed })
        {
            Check(frame.Sequence == moving.Sequence && frame.TimeMilliseconds == moving.TimeMilliseconds &&
                frame.Head.Equals(moving.Head) && frame.LeftHand.Equals(moving.LeftHand) &&
                frame.RightHand.Equals(moving.RightHand) && frame.Movement == moving.Movement &&
                frame.LeftSlot.Equals(moving.LeftSlot) && frame.RightSlot.Equals(moving.RightSlot) &&
                frame.RightGrip.Equals(moving.RightGrip) && frame.RightReference.Equals(moving.RightReference) &&
                frame.Pockets?.Length == Holster.Count,"preserve moving pose, hips, grip and controller offset");
            for (int i=0;i<Holster.Count;i++)
                Check(frame.Pockets[i].Equals(pockets[i]),"preserve sparse pocket "+i);
        }
        Console.WriteLine("PASS late outfit pages rejected, fresh fittings and moving sparse equipment preserved");
        Console.WriteLine("PASS delayed return outfit rejected and retired pistol hidden on host and observer");
    }
}
