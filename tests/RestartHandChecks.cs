using System;
using System.Collections.Generic;
using RetubedCoop;

static partial class Program
{
    static void RestartHandChecks()
    {
        const long anchor = 5000, live = anchor + 1600;
        var head = new TrackedPose(0,1.7f,0,0,0,0,1);
        var left = new TrackedPose(-.2f,1.4f,.4f,0,0,0,1);
        var right = new TrackedPose(.2f,1.4f,.4f,0,0,0,1);
        var a = new Grip(7,1);
        var b = new Grip(8,3);
        PoseFrame Pose(uint seq, Grip l=default, Grip r=default, HeldGun gun=default) =>
            new PoseFrame(seq,seq*33,head,left,right,leftGun:gun,leftGrip:l,rightGrip:r);
        PoseFrame Empty(uint seq) => Pose(seq).WithMovement(PoseFrame.MovementSample);
        bool Left(RemoteTrack t,long now) => t.HoldRestartHand(Side.Left,a.Id,a.Epoch,now);
        bool Right(RemoteTrack t,long now) => t.HoldRestartHand(Side.Right,b.Id,b.Epoch,now);

        RemoteTrack Restart()
        {
            var track = new RemoteTrack();
            Check(track.Accept(Pose(1,a,b),100),"two independent original grips");
            track.RestartingGuest = true;
            track.RestartReceipt = new byte[32];
            Check(track.Accept(Pose(2),anchor),"bare authenticated anchor");
            track.RestartingGuest = false;
            track.RestartUntil = anchor+15000;
            Check(Left(track,anchor) && Right(track,anchor),"matching hand, ID and epoch required");
            return track;
        }

        var bare = Restart();
        Check(!bare.HoldRestartHand(Side.Left,a.Id,a.Epoch+1,anchor) &&
            !bare.HoldRestartHand(Side.Left,b.Id,a.Epoch,anchor) &&
            !bare.HoldRestartHand(Side.Right,a.Id,a.Epoch,anchor) &&
            !bare.HoldRestartHand(Side.LeftHip,a.Id,a.Epoch,anchor) &&
            !bare.HoldRestartHand(Side.FirstPocket,a.Id,a.Epoch,anchor),
            "no cross-side, stale epoch, other item or stored reservation");
        Check(!bare.Accept(Pose(1,a,b),anchor+1) && Left(bare,anchor+1),"replay cannot confirm a grip");
        for (uint i=1; i<150; i++)
            Check(bare.Accept(Pose(i+2),anchor+100*i) && Right(bare,anchor+100*i),"bare retry until signed deadline");
        Check(Left(bare,anchor+14999) && !Left(bare,anchor+15000) &&
            bare.Accept(Empty(152),anchor+15001) && !Right(bare,anchor+15001),
            "late live input cannot renew expired anchor protection");

        var last = Restart();
        for (uint i=1; i<150; i++)
            Check(last.Accept(Pose(i+2),anchor+100*i),"bare before last-millisecond live sample");
        Check(last.Accept(Empty(152),anchor+14999) && Left(last,anchor+14999) &&
            !Left(last,anchor+15000) && !Right(last,anchor+15000),
            "first live sample cannot extend the signed confirmation deadline");

        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var rescue = Restart();
            Check(rescue.Accept(Pose(3).GrabBody(42,side),live) &&
                Left(rescue,live)==(side==Side.Right) && Right(rescue,live)==(side==Side.Left) &&
                rescue.Accept(Empty(4),live+1) &&
                Left(rescue,live+1)==(side==Side.Right) && Right(rescue,live+1)==(side==Side.Left),
                "rescue permanently cancels only the rescuing hand reservation");
        }

        var matching = Restart();
        Check(matching.Accept(Pose(3),live-50) && matching.Accept(Empty(4),live) &&
            matching.Accept(Pose(5,a),live+100) && !Left(matching,live+100) && Right(matching,live+100),
            "first valid left grip confirms only its own lease");
        Check(matching.Accept(Empty(6),live+120) && !Left(matching,live+120) &&
            matching.Accept(Pose(7,default,b),live+749) && !Right(matching,live+749),
            "ordinary release after confirmation cannot restart the hold");

        foreach (var conflict in new[] { Pose(3,new Grip(9,1)), Pose(3,new Grip(a.Id,a.Epoch+1)),
            Pose(3,gun:new HeldGun(77,left,left,token:91)) })
        {
            var track = Restart();
            Check(track.Accept(conflict,live) && !Left(track,live) && Right(track,live) &&
                track.Accept(Empty(4),live+10) && !Left(track,live+10),
                "conflicting grip or private gun ends only the affected hand");
        }
        var down = Restart();
        down.ObserveLife(new HealthSnapshot(1,0,Life.Down,30000));
        Check(!Left(down,anchor+1) && !Right(down,anchor+1),"downed owner loses held authorization");
        down.ObserveLife(new HealthSnapshot(2,1));
        Check(!Left(down,anchor+2) && !Right(down,anchor+2),"revival cannot restore old hand grace");
        var ordinary = new RemoteTrack();
        Check(ordinary.Accept(Pose(1,a),100) && ordinary.Accept(Pose(2),anchor) && !Left(ordinary,anchor),
            "ordinary empty hand gets no restart hold");

        var owner = Restart();
        var other = new RemoteTrack();
        var tracks = new Dictionary<ulong,RemoteTrack> { [1]=owner, [2]=other };
        var lease = new ItemLease(a.Id);
        lease.Resume(1,Side.Left,100);
        void Drive(long now)
        {
            if (lease.Owner!=0 && tracks[lease.Owner].HoldRestartHand(lease.Hand,lease.Id,lease.Epoch,now)) return;
            lease.Resolve(tracks,now,left,_=>true,(_,_)=>true);
        }
        Check(owner.Accept(Empty(3),live) && owner.Accept(Empty(4),live+500) && owner.Accept(Empty(5),live+749) &&
            other.Accept(Pose(1,a),live+749),"empty live frames and a competing grip");
        Drive(live+749);
        Check(Left(owner,live+749) && lease.Owner==1 && lease.Epoch==a.Epoch &&
            lease.ConfirmedHolder(tracks,live+749)==0,"reserved hand cannot authorize a transaction");
        Drive(live+750);
        Drive(live+751);
        Check(!Left(owner,live+750) && lease.Owner==0 && lease.Epoch==a.Epoch+1,
            "exact 750 ms expiry invalidates any competing old grip");
        Check(other.Accept(Pose(2,new Grip(a.Id,lease.Epoch)),live+752),"new epoch grip");
        Drive(live+752);
        Check(lease.Owner==2 && lease.ConfirmedHolder(tracks,live+752)==2,"fresh takeover after release");
        // Match production Resolve with a real available slot and a support point.
        // A late grip may arrive in Pump before the first Drive at the cutoff.
        var hip = ItemLease.Hip(head,Side.LeftHip);
        PoseFrame Hip(uint seq) => new PoseFrame(seq,seq*33,head,hip,right,
            leftSlot:new Holster(3,hip),movement:PoseFrame.MovementSample);
        ItemLease Waiting(RemoteTrack track)
        {
            tracks.Clear();
            tracks[1] = track;
            var item = new ItemLease(a.Id);
            item.Resume(1,Side.Left,100);
            Check(track.Accept(Empty(3),live),"first empty live hand");
            return item;
        }
        void Resolve(ItemLease item,long now) =>
            item.Resolve(tracks,now,hip,_=>true,(_,_)=>true,(_,_)=>true,1,right);
        foreach (var mode in new[] { "same", "store", "swap", "conflict", "private", "rescue" })
        {
            var returning = Restart();
            var item = Waiting(returning);
            var before = mode == "store" ? Hip(4) : mode == "swap" ? Pose(4,default,a) :
                mode == "conflict" ? Pose(4,new Grip(99,1)) :
                mode == "private" ? Pose(4,gun:new HeldGun(77,left,left,token:91)) :
                mode == "rescue" ? Pose(4).GrabBody(42,Side.Left) : Empty(4);
            Check(returning.Accept(before,live+740),"pre-deadline hand " + mode);
            bool conflicting = mode == "conflict" || mode == "private" || mode == "rescue";
            long tick = live + (conflicting ? 749 : 750);
            if (mode == "same" || conflicting)
                Check(returning.Accept(Pose(5,a),tick),"matching grip after cancellation " + mode);
            Check(!Left(returning,tick) && item.ConfirmedHolder(tracks,tick)==0 &&
                !SharedGunInput.Confirmed(item,tracks,tick),"no pre-Drive control " + mode);
            Resolve(item,tick);
            Check(item.Owner==0 && item.Hand==Side.None && item.Epoch==a.Epoch+1,
                "unconfirmed restart cannot retain, store or switch " + mode);
        }
        foreach (bool store in new[] { false,true })
        {
            var returning = Restart();
            var item = Waiting(returning);
            Check(returning.Accept(Pose(4,a),live+749) && item.ConfirmedHolder(tracks,live+750)==1,
                "timely same-hand confirmation survives delayed Drive");
            Resolve(item,live+750);
            Check(item.Owner==1 && item.Hand==Side.Left && item.Epoch==a.Epoch,
                "timely same-hand confirmation preserves original epoch");
            Check(returning.Accept(store ? Hip(5) : Pose(5,default,a),live+751),
                "ordinary hand movement after confirmation");
            Resolve(item,live+751);
            Check(item.Owner==1 && item.Hand==(store ? Side.LeftHip : Side.Right) &&
                item.Epoch==(store ? a.Epoch+1 : a.Epoch),"ordinary storage and support swap remain available");
        }
        // A failed request for an item that was actually loose cannot deny a later legitimate pickup.
        var loosePeer = Restart();
        tracks.Clear();
        tracks[1] = loosePeer;
        var loose = new ItemLease(a.Id);
        Check(loosePeer.Accept(Empty(3),live) && loosePeer.Accept(Pose(4,a),live+750),
            "late grip on an independently loose item");
        loose.Resolve(tracks,live+750,left,_=>true,(_,_)=>true);
        Check(loose.ConfirmedHolder(tracks,live+750)==1,"fresh loose pickup uses ordinary reach checks");
        Console.WriteLine("PASS hand-specific restart confirmation, conflicts and timed takeover");
    }
}
