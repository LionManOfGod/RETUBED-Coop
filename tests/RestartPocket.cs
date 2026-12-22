using RetubedCoop;

static partial class Program
{
    static void RestartPocket()
    {
        const Side slot = Side.FirstPocket;
        const long resumed = 10000;
        PoseFrame Pose(uint seq, byte capacity = 0, Grip right = default)
        {
            var head = new TrackedPose(0,1.7f,0,0,0,0,1);
            var hand = new TrackedPose(.2f,1.2f,.2f,0,0,0,1);
            Holster[] pockets = null;
            if (capacity != 0)
            {
                pockets = new Holster[Holster.Count];
                pockets[0] = new Holster(capacity,hand);
            }
            return new PoseFrame(seq,seq*30,head,hand,hand,rightGrip:right,pockets:pockets);
        }

        RemoteTrack Before()
        {
            var track = new RemoteTrack();
            Check(track.Accept(Pose(10,3),100),"native pocket before restart");
            return track;
        }

        RemoteTrack Restart(bool authenticated = false)
        {
            var track = Before();
            track.RestartingGuest = true;
            Check(!track.Accept(Pose(9),resumed-500) && !track.HoldRestartPocket(slot,resumed-500),
                "out of order restart pose cannot start pocket grace");
            if (authenticated) track.RestartReceipt = new byte[32];
            Check(track.Accept(Pose(11),resumed),"accept bare guest restart pose");
            // PoseSession acknowledges the first accepted pose before the scene updates.
            track.RestartingGuest = false;
            track.RestartUntil = resumed + 15000;
            Check(track.HoldRestartPocket(slot,resumed),"hold missing native pocket on restart");
            return track;
        }

        var ordinary = Before();
        Check(ordinary.Accept(Pose(11),resumed) && !ordinary.HoldRestartPocket(slot,resumed),
            "ordinary loss of a pocket has no restart grace");
        var waiting = Restart();
        foreach (var other in new[] {Side.Left,Side.Right,Side.LeftHip,Side.RightHip})
            Check(!waiting.HoldRestartPocket(other,resumed),"restart pocket grace excludes " + other);
        Check(waiting.Accept(Pose(12),resumed+900) && waiting.HoldRestartPocket(slot,resumed+1499) &&
            !waiting.HoldRestartPocket(slot,resumed+1500),"bare frames cannot extend restart pocket grace");

        // The confirmed route can keep delivering bare anchors every 50ms while
        // the signed health reply is delayed on the way back to the guest.
        RemoteTrack AwaitReply(int through)
        {
            var track = Restart(authenticated:true);
            for (int delay=50; delay<=through; delay+=50)
            {
                long now = resumed + delay;
                Check(track.Accept(Pose(track.Latest.Sequence+1),now) && track.HoldRestartPocket(slot,now),
                    "authenticated bare retry must preserve the native pocket");
            }
            return track;
        }

        var delayed = AwaitReply(1600);
        var lease = new ItemLease(7);
        lease.Resume(1,slot,100);
        var tracks = new System.Collections.Generic.Dictionary<ulong,RemoteTrack> { [1] = delayed };
        var draw = Pose(delayed.Latest.Sequence+1,3,new Grip(lease.Id,lease.Epoch));
        Check(delayed.Accept(draw,resumed+1650) && !delayed.HoldRestartPocket(slot,resumed+1650),
            "first real mount allows immediate withdrawal after delayed confirmation");
        lease.Resolve(tracks,resumed+1650,draw.Hip(slot),_=>true,(_,_)=>true);
        Check(lease.Owner == 1 && lease.Hand == Side.Right && lease.Epoch == 1 &&
            lease.ConfirmedHolder(tracks,resumed+1650) == 1,"draw original pocket item once on fresh grip");

        // The first live outfit can arrive ahead of its matching mounted pose.
        // Appearance data alone cannot resolve a physical pocket anchor.
        var reordered = AwaitReply(1600);
        var mounted = Pose(reordered.Latest.Sequence+1,3).WithMovement(PoseFrame.MovementSample);
        var look = new Appearance { Height=1.7f };
        var outfit = new byte[Appearance.MaxSnapshot];
        int length = look.Encode(outfit,System.Guid.NewGuid().ToByteArray(),1,1,0,mounted.TimeMilliseconds);
        reordered.OutfitReceived(outfit,length);
        Check(reordered.Latest.Slot(slot).Capacity == 0 && reordered.HoldRestartPocket(slot,resumed+1625),
            "early outfit cannot release the still missing native pocket");
        Check(reordered.Accept(mounted,resumed+1650) && !reordered.HoldRestartPocket(slot,resumed+1650),
            "matching native mount ends the reordered outfit hold");
        Check(reordered.Accept(Pose(mounted.Sequence+1),resumed+1700) &&
            !reordered.HoldRestartPocket(slot,resumed+1700),"bare pose cannot revive a resolved pocket");

        var interrupted = AwaitReply(1600);
        interrupted.OutfitReceived(outfit,length);
        interrupted.RestartingGuest = true;
        Check(interrupted.Accept(Pose(mounted.Sequence),resumed+5700) &&
            interrupted.HoldRestartPocket(slot,resumed+5700) &&
            !interrupted.HoldRestartPocket(slot+1,resumed+5700),
            "a second crash before the first mounted pose preserves only unresolved leases");

        var timeout = AwaitReply(14950);
        Check(timeout.HoldRestartPocket(slot,resumed+14999) && !timeout.HoldRestartPocket(slot,resumed+15000) &&
            timeout.Accept(Pose(timeout.Latest.Sequence+1),resumed+15000) &&
            !timeout.HoldRestartPocket(slot,resumed+15000),"bare retries cannot extend the signed restart deadline");
        var moving = AwaitReply(1600);
        Check(moving.Accept(Pose(moving.Latest.Sequence+1).WithMovement(PoseFrame.MovementSample),resumed+1650) &&
            !moving.HoldRestartPocket(slot,resumed+1650),"ordinary movement ends prolonged handshake hold");
        Check(moving.Accept(Pose(moving.Latest.Sequence+1),resumed+1700) &&
            !moving.HoldRestartPocket(slot,resumed+1700),"bare pose cannot resume grace after live movement");

        // The replacement process dies during the anchor handshake. Its last
        // accepted pose has no mounts, but the original lease is still parked.
        var twice = Restart();
        Check(twice.Accept(Pose(12),resumed+50),"second bare anchor before another crash");
        const long again = resumed + 5000;
        Check(twice.Expired(again) && !twice.HoldRestartPocket(slot,again),
            "first pocket window expired before the second restart");
        twice.RestartingGuest = true;
        Check(twice.Accept(Pose(13),again),"second process accepted after bare anchor");
        twice.RestartingGuest = false;
        twice.RestartUntil = again + 15000;
        Check(twice.HoldRestartPocket(slot,again) &&
            !twice.HoldRestartPocket(Side.FirstPocket + 1,again),
            "second restart remembers only the original available pocket");
        Check(twice.Accept(Pose(14,3),again+100) && !twice.HoldRestartPocket(slot,again+100),
            "second restart hands the lease back to the restored belt");

        foreach (byte prior in new byte[] {0,Holster.Occupied})
        {
            var missing = new RemoteTrack();
            Check(missing.Accept(Pose(10,prior),100),"prior unavailable native pocket");
            missing.RestartingGuest = true;
            Check(missing.Accept(Pose(11),resumed) && !missing.HoldRestartPocket(slot,resumed),
                "an absent or occupied old slot cannot gain restart grace");
        }

        foreach (byte capacity in new byte[] {3,Holster.Occupied})
        {
            var track = Restart();
            Check(!track.Accept(Pose(10,capacity),resumed+10) && track.HoldRestartPocket(slot,resumed+10),
                "rejected stale pocket pose cannot cancel grace");
            Check(track.Accept(Pose(12,capacity),resumed+20) && !track.HoldRestartPocket(slot,resumed+20),
                "real or occupied pocket ends grace");
            Check(track.Accept(Pose(13),resumed+30) && !track.HoldRestartPocket(slot,resumed+30),
                "subsequent missing pocket cannot restart grace");
        }
    }
}
