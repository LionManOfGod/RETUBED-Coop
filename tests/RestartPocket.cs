using RetubedCoop;

static partial class Program
{
    static void RestartPocket()
    {
        const Side slot = Side.FirstPocket;
        const long resumed = 10000;
        PoseFrame Pose(uint seq, byte capacity = 0)
        {
            var head = new TrackedPose(0,1.7f,0,0,0,0,1);
            var hand = new TrackedPose(.2f,1.2f,.2f,0,0,0,1);
            Holster[] pockets = null;
            if (capacity != 0)
            {
                pockets = new Holster[Holster.Count];
                pockets[0] = new Holster(capacity,hand);
            }
            return new PoseFrame(seq,seq*30,head,hand,hand,pockets:pockets);
        }

        RemoteTrack Before()
        {
            var track = new RemoteTrack();
            Check(track.Accept(Pose(10,3),100),"native pocket before restart");
            return track;
        }

        RemoteTrack Restart()
        {
            var track = Before();
            track.RestartingGuest = true;
            Check(!track.Accept(Pose(9),resumed-500) && !track.HoldRestartPocket(slot,resumed-500),
                "out of order restart pose cannot start pocket grace");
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
