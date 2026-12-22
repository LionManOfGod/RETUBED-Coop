using System;
using System.Collections.Generic;
using RetubedCoop;

static partial class Program
{
    static void SharedGunControls()
    {
        var track = new RemoteTrack();
        var tracks = new Dictionary<ulong,RemoteTrack> { [2]=track };
        var gun = new ItemLease(7);
        var spare = new ItemLease(8);
        var latch = new TriggerLatch();
        var head = new TrackedPose(0,1.6f,0,0,0,0,1);
        var hand = new TrackedPose(0,1.1f,.4f,0,0,0,1);
        var far = new TrackedPose(0,1.1f,2,0,0,0,1);
        var held = new HeldGun(77,hand,hand,9);
        uint time = 100;
        gun.Resume(2,Side.Right,time);
        spare.Resume(2,Side.Left,time);
        long previous = time;
        float Input(Grip main,HeldGun right=default,bool distant=false,Grip other=default,
            HeldGun left=default,bool primary=true,bool sliding=false)
        {
            time += 20;
            var pose = new PoseFrame(time,time,head,hand,distant ? far : hand,left,right,other,main);
            Check(track.Accept(pose,time),"shared control pose accepted");
            gun.Resolve(tracks,time,hand,_=>true,(_,_)=>true);
            Check(gun.Owner == 2 && gun.Hand == Side.Right,"resumed gun remains reserved");
            SharedGunInput.ResetAfterGap(latch,previous,track.ReceivedAt);
            previous = track.ReceivedAt;
            return SharedGunInput.Pressure(latch,main,0,SharedGunInput.Confirmed(gun,tracks,time),primary,sliding);
        }

        var release = new Grip(7,1);
        var press = release.WithTrigger(255);
        Check(Input(new Grip(8,1)) == 0 && Input(new Grip(8,1,255)) == 0 &&
            !SharedGunInput.Confirmed(gun,tracks,time),"unrelated grip cannot fire during resume");
        Check(Input(release,held) == 0 && !SharedGunInput.Confirmed(gun,tracks,time) &&
            Input(press,held) == 0,"overlapping private gun cannot drive a resumed lease");
        Check(Input(new Grip(7,2)) == 0 && !SharedGunInput.Confirmed(gun,tracks,time) &&
            Input(release,distant:true) == 0 && !SharedGunInput.Confirmed(gun,tracks,time),
            "wrong epoch and distant release do not prime the trigger");
        Check(Input(press) == 0 && SharedGunInput.Confirmed(gun,tracks,time) &&
            Input(release) == 0 && Input(press) == 1,"matching grip needs its own release before firing");
        Check(Input(press,primary:false) == 0 && Input(press) == 0 &&
            Input(release) == 0 && Input(press,sliding:true) == 0 && Input(press) == 0,
            "support and slide inputs reset the trigger");
        var feed = new Grip(8,1);
        Input(release,other:feed,left:held);
        Check(SharedGunInput.Confirmed(gun,tracks,time) && !SharedGunInput.Confirmed(spare,tracks,time),
            "conflicting offhand cannot install an accessory or magazine");
        Input(release,other:feed);
        Check(SharedGunInput.Confirmed(spare,tracks,time+150) && SharedGunInput.Confirmed(gun,tracks,time+150) &&
            !SharedGunInput.Confirmed(spare,tracks,time+151) && !SharedGunInput.Confirmed(gun,tracks,time+151),
            "matching main and spare controls require fresh hands");
        // Input advances another 20 ms. Skip the stale Drive entirely, as
        // happens when the host resumes after a pause with fresh poses queued.
        time += 130;
        Check(Input(press)==1,"an uninterrupted 150 ms sample interval preserves the release");
        time += 131;
        Check(Input(press)==0 && Input(press)==0 && Input(release)==0 && Input(press)==1,
            "a fresh packet after a 151 ms gap needs a new release before firing");
        Check(Input(release)==0,"prime the original hand before an interrupted restart");
        time += 4000;
        track.RestartReceipt = new byte[32];
        track.RestartingGuest = true;
        Check(track.Accept(new PoseFrame(time,time,head,hand,hand),time),"bare restart anchor");
        track.RestartingGuest = false;
        track.RestartUntil = time+15000;
        Check(track.HoldRestartHand(Side.Right,gun.Id,gun.Epoch,time),"original grip reserved");
        Check(Input(press)==0 && SharedGunInput.Confirmed(gun,tracks,time) && Input(press)==0 &&
            Input(release)==0 && Input(press)==1,
            "same-side matching restart cannot inherit pre-loss trigger release even without a parked Drive");
        Console.WriteLine("PASS resumed gun grip, trigger reset, reach and conflicting offhand controls");
    }
}
