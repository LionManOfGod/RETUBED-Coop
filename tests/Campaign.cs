using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void HandTransfer()
    {
        var head = new TrackedPose(0,1.6f,0,0,0,0,1);
        var point = new TrackedPose(0,1,.4f,0,0,0,1);
        var far = new TrackedPose(.17f,1,.4f,0,0,0,1);
        var grip = new Grip(7,1,255);
        ItemLease Move(TrackedPose support, uint epoch = 1, int age = 0, bool clear = true, bool keep = false)
        {
            var lease = new ItemLease(7);
            var owner = new RemoteTrack();
            var rival = new RemoteTrack();
            var tracks = new System.Collections.Generic.Dictionary<ulong, RemoteTrack> { [1] = owner, [2] = rival };
            var first = new PoseFrame(1,1,head,point,point,rightGrip:grip);
            owner.Accept(first,1);
            lease.Resolve(tracks,1,point,_=>true,(_,_)=>true);
            rival.Accept(first,10);
            owner.Accept(new PoseFrame(2,10,head,point,point,leftGrip:new Grip(7,epoch,255),
                rightGrip:keep ? grip : default),10);
            lease.Resolve(tracks,10+age,point,_=>true,(_,_)=>clear,(_,_)=>true,support:support);
            return lease;
        }
        var moved = Move(point);
        Check(moved.Owner == 1 && moved.Hand == Side.Left && moved.Epoch == 1, "continuous owner through switch");
        Check(Move(point,keep:true).Hand == Side.Right, "primary must release");
        Check(Move(default).Owner == 0 && Move(far).Owner == 0 && Move(point,epoch:2).Owner == 0 &&
            Move(point,age:151).Owner == 0 && Move(point,clear:false).Owner == 0, "invalid transfers rejected");
        var latch = new TriggerLatch();
        latch.Read(0,0);
        latch.Reset();
        Check(latch.Read(255,0) == 0 && latch.Read(0,0) == 0 && latch.Read(255,0) == 1, "transfer trigger reset");
        Console.WriteLine("PASS shared pistol hand transfer, ownership, reach, visibility, freshness and trigger reset");
    }

    static void Belt()
    {
        var item = new ItemLease(7);
        var owner = new RemoteTrack();
        var rival = new RemoteTrack();
        var tracks = new System.Collections.Generic.Dictionary<ulong, RemoteTrack> { [1] = owner, [2] = rival };
        var head = new TrackedPose(1, 1.6f, 0, 0, 0, 0, 1);
        var hip = ItemLease.Hip(head, Side.RightHip);
        var other = ItemLease.Hip(head, Side.LeftHip);
        PoseFrame Pose(uint seq, uint epoch, bool far = false) =>
            new PoseFrame(seq, seq, head, other, far ? other : hip,
                rightGrip: epoch == 0 ? default : new Grip(7, epoch));
        void Step(uint seq, uint epoch, bool full = false, bool far = false)
        {
            owner.Accept(Pose(seq, epoch, far), seq);
            item.Resolve(tracks, seq, hip, _ => true, (_, _) => true, (_, _) => !full);
        }
        Step(1, 1);
        Step(2, 0);
        Check(item.Stored && item.Hand == Side.RightHip && item.Owner == 1 && item.Epoch == 2, "store at hip");
        rival.Accept(Pose(3, 2), 3);
        Step(3, 1);
        Step(4, 2, far: true);
        Check(item.Stored && item.Owner == 1, "stale, distant and rival draws rejected");
        var snapshot = new ItemState(7, 1, 2, 4, 1, item.Hand, hip);
        var key = Guid.NewGuid().ToByteArray();
        var packet = new byte[ItemState.Size];
        snapshot.Encode(packet, key, 4);
        Check(ItemState.Decode(packet, packet.Length, key, 4, out var belt) &&
            belt.Hand == Side.RightHip && belt.Owner == 1, "hip replication");
        Step(5, 2);
        Check(item.Hand == Side.Right && item.Owner == 1, "owner draw");
        Step(6, 0, full: true);
        Check(!item.Stored && item.Owner == 0 && item.Epoch == 3, "occupied hip drops item");
        Step(7, 3);
        Step(8, 0);
        Check(item.Stored, "second storage");
        item.Resolve(tracks, 360, hip, _ => true, (_, _) => true);
        Check(item.Owner == 0 && item.Epoch == 5, "tracking timeout clears slot");
        var resumed = new ItemLease(7);
        resumed.Resume(1, Side.Right, 100);
        owner.Accept(Pose(10, 0), 100);
        resumed.Resolve(tracks, 120, hip, _ => true, (_, _) => true);
        Check(resumed.Owner == 1 && resumed.Hand == Side.Right, "wait for guest to see new hand lease");
        owner.Accept(Pose(11, 1), 130);
        resumed.Resolve(tracks, 140, hip, _ => true, (_, _) => true);
        owner.Accept(Pose(12, 0), 150);
        resumed.Resolve(tracks, 160, hip, _ => true, (_, _) => true);
        Check(resumed.Owner == 0 && resumed.Epoch == 2, "release immediately after acknowledgement");
        resumed.Resume(1, Side.LeftHip, 200);
        owner.Accept(new PoseFrame(13, 13, head, other, hip, leftGrip: new Grip(7, 2)), 210);
        resumed.Resolve(tracks, 220, other, _ => true, (_, _) => true);
        Check(resumed.Owner == 1 && resumed.Hand == Side.Left, "draw from restored hip");
        resumed.Release();
        resumed.Resume(1, Side.Right, 230);
        owner.Accept(Pose(14, 0), 980);
        resumed.Resolve(tracks, 990, hip, _ => true, (_, _) => true);
        Check(resumed.Owner == 0, "unconfirmed hand returns to world");
        var mount = new TrackedPose(1.46f, 1.25f, .25f, 0, 1, 0, 0);
        var free = new Holster(2, mount);
        var busy = new Holster(Holster.Occupied, mount);
        PoseFrame Native(uint seq, Holster slot, uint claim = 0) =>
            new PoseFrame(seq, seq, head, other, mount, rightGrip: claim == 0 ? default : new Grip(9, claim),
                rightSlot: slot);
        var wire = new byte[PosePacket.Size];
        Check(new PosePacket(1, Native(15, free)).Encode(wire, key, 4) &&
            PosePacket.TryDecode(wire, wire.Length, key, 4, out var native) &&
            native.Frame.Hip(Side.RightHip).Equals(mount) && native.Frame.RightSlot.Capacity == 2,
            "native holster packet");
        wire[263] = 5;
        Check(!PosePacket.TryDecode(wire, wire.Length, key, 4, out _) &&
            !Native(15, new Holster(0, mount)).IsValid && !Native(15, new Holster(1, default)).IsValid &&
            !Native(15, new Holster(1, new TrackedPose(4,1,0,0,0,0,1))).IsValid, "reject bad anchors");
        var mounted = new ItemLease(9);
        void TrySlot(uint seq, Holster slot, uint claim = 0)
        {
            owner.Accept(Native(seq, slot, claim), seq + 1000);
            mounted.Resolve(tracks, seq + 1000, mount, _ => true, (_,_) => true, (_,_) => true);
        }
        TrySlot(15, busy, 1);
        TrySlot(16, busy);
        Check(mounted.Owner == 0 && mounted.Epoch == 2, "occupied native holster refuses release");
        TrySlot(17, free, 2);
        TrySlot(18, free);
        Check(mounted.Stored, "store at displaced native anchor");
        TrySlot(19, free, 3);
        Check(mounted.Hand == Side.Right, "draw at displaced native anchor");
        TrySlot(20, free);
        TrySlot(21, busy);
        Check(mounted.Owner == 0 && mounted.Epoch == 5, "local gear takes priority over shared lease");
        var gear = new Holster[Holster.Count];
        gear[0] = new Holster(1, mount);
        gear[8] = busy;
        var close = new TrackedPose(1.48f,1.25f,.25f,0,0,0,1);
        gear[9] = new Holster(3, new TrackedPose(1.53f,1.25f,.25f,0,0,0,1));
        gear[Holster.Count-1] = new Holster(2, close);
        PoseFrame Equipped(uint seq, uint claim = 0) => new PoseFrame(seq,seq,head,other,mount,
            rightGrip: claim == 0 ? default : new Grip(9,claim), pockets: gear);
        var extended = new PosePacket(1, Equipped(22,5));
        var buffer = new byte[PosePacket.Maximum];
        Check(extended.Encode(buffer,key,4) && extended.Length == PosePacket.Size + 116, "encode pockets");
        Check(
            PosePacket.TryDecode(buffer,extended.Length,key,4,out var decoded) &&
            decoded.Frame.Slot(Side.LastPocket).Anchor.Equals(close) &&
            decoded.Frame.Slot(Side.FirstPocket+8).Capacity == Holster.Occupied, "sparse mount packet");
        Check(!PosePacket.TryDecode(buffer,extended.Length-29,key,4,out _) &&
            !PosePacket.TryDecode(buffer,extended.Length+29,key,4,out _), "bad mount count");
        buffer[323] |= 128;
        Check(!PosePacket.TryDecode(buffer,extended.Length,key,4,out _), "bad mask");
        owner.Accept(decoded.Frame,1022);
        mounted.Resolve(tracks,1022,mount,_=>true,(_,_)=>true,(_,_)=>true,2);
        owner.Accept(Equipped(23),1023);
        mounted.Resolve(tracks,1023,mount,_=>true,(_,_)=>true,(_,_)=>true,2);
        Check(mounted.Hand == Side.LastPocket, "nearest free pocket large enough");
        owner.Accept(Pose(24,0),1024);
        mounted.Resolve(tracks,1024,mount,_=>true,(_,_)=>true,(_,_)=>true);
        Check(mounted.Owner == 0, "lost pocket drops item");
        Console.WriteLine("PASS sparse equipment mounts, sizes, nearest pocket and rig removal");
        Console.WriteLine("PASS native holster pose, occupancy, release and draw");
        Console.WriteLine("PASS resumed hand acknowledgement, release, hip draw and timeout");
        Console.WriteLine("PASS private hip storage, retrieval, contention, wire state and expiry");
    }

    static void CampaignRetries()
    {
        HandTransfer();
        Belt();
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var peer = new UdpClient(bind);
        using var impostor = new UdpClient(bind);
        peer.Client.ReceiveTimeout = 1500;
        var bytes = new byte[PosePacket.Size];
        new PosePacket(100, Frame(0, 0)).Encode(bytes, id.ToByteArray(), 20);
        peer.Send(bytes, bytes.Length, host.LocalEndpoint);
        Thread.Sleep(20);
        host.Pump(1);
        host.StartCampaign(25, 10);
        IPEndPoint endpoint = null;
        var lost = Next(peer, ref endpoint);
        Check(lost.Length == 48 && PosePacket.Read(lost, 32) == 1, "load offered");
        host.Pump(220);
        var offer = Next(peer, ref endpoint);
        Check(offer.AsSpan().SequenceEqual(lost), "lost load retried");
        host.ConfirmLayout(97);
        PosePacket.WriteHeader(offer, id.ToByteArray(), 20, 9, 100);
        PosePacket.Write(offer, 32, 2);
        PosePacket.Write(offer, 40, 97);
        impostor.Send(offer, offer.Length, host.LocalEndpoint);
        PosePacket.Write(offer, 36, 24);
        peer.Send(offer, offer.Length, host.LocalEndpoint);
        Thread.Sleep(20);
        host.Pump(230);
        Check(host.Rejected == 2 && !host.Playing, "wrong endpoint and stale seed");
        host.Pump(30229);
        Check(!host.Playing && !host.TravelFailed, "wait for a quiet loading guest");
        host.Pump(30450);
        Check(host.Playing && !host.TravelFailed && host.DroppedLoaders == 1, "host continues without a missing guest");
        using (var slowHost = new PoseSession(id, 21, bind) { CampaignEnabled = true })
        using (var slow = new PoseSession(id, 21, bind, slowHost.LocalEndpoint) { CampaignEnabled = true })
        {
            slow.Publish(Frame(0, 0));
            Thread.Sleep(20); slowHost.Pump(1); slowHost.StartCampaign(25, 10);
            Thread.Sleep(20); slow.Pump(20); slowHost.ConfirmLayout(97);
            for (long t = 5000; t <= 110000; t += 5000) { slow.Pump(t); Thread.Sleep(5); slowHost.Pump(t + 10); }
            Check(!slowHost.Playing && slowHost.DroppedLoaders == 0, "a slow guest who is still loading keeps their place");
            slow.ConfirmLayout(97); slow.Pump(111000); Thread.Sleep(20); slowHost.Pump(111010); Thread.Sleep(20); slow.Pump(111020);
            Check(slowHost.Playing && slow.Playing, "slow guest arrives");
            Check(slowHost.EndWipedRun(111100) && !slowHost.CanReopenHub(111200) && slowHost.CanReopenHub(141100),
                "a vanished guest cannot hold the Hub room closed");
        }
        using (var solo = new PoseSession(id, 22, bind) { CampaignEnabled = true })
        {
            solo.StartCampaign(25, 10); solo.ConfirmLayout(97); solo.Pump(300);
            Check(solo.Playing, "host starts alone");
            solo.PullExit(400, false, 1);
            Check(!solo.Playing && solo.StageNumber == 1, "host leaves alone");
            solo.ConfirmLayout(98); solo.Pump(700);
            Check(solo.Playing && solo.EndWipedRun(800) && solo.CanReopenHub(800), "host next level and return alone");
            using var stuck = new PoseSession(id, 23, bind) { CampaignEnabled = true };
            stuck.StartCampaign(25, 10); stuck.Pump(120011);
            Check(stuck.TravelFailed && !stuck.Playing, "load timeout");
        }
        Console.WriteLine("PASS campaign retries, wrong endpoint, stale seed and timeout");
    }

    static void SandboxBays()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var a = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var b = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var c = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        var peers = new[] { a, b, c };
        void PumpGuests(long now)
        {
            Thread.Sleep(20);
            foreach (var peer in peers) peer.Pump(now);
        }
        foreach (var peer in peers) peer.Publish(Frame(1, 10));
        Thread.Sleep(20);
        host.Pump(20);
        Check(!host.MoveToBay(3), "no bay in Hub");
        host.StartSandbox(4, 30);
        PumpGuests(40);
        host.ConfirmLayout(97);
        foreach (var peer in peers) peer.ConfirmLayout(97);
        PumpGuests(50);
        Thread.Sleep(20);
        host.Pump(60);
        PumpGuests(70);
        Check(!a.MoveToBay(1) && !host.MoveToBay(PoseSession.LastBay + 1) && host.MoveToBay(3), "host bay gate");
        host.Pump(80);
        PumpGuests(90);
        var slots = peers.Select(p => p.BaySlot).ToArray();
        Check(slots.OrderBy(x => x).SequenceEqual(new[] {1,2,3}) &&
            peers.All(p => p.Bay == 3 && p.BayRevision == 1), "three guest landing slots");
        foreach (var peer in peers) peer.Publish(Frame(2, 100));
        Thread.Sleep(20);
        host.Pump(350);
        var group = Enumerable.Range(1, PoseSession.TargetLimit).Select(i =>
            new RangeTarget { Id=(uint)i, Pose=Frame(2,100).Head, X=1, Y=1, Z=1 }).ToArray();
        Check(host.PublishTargets(group,group.Length), "maximum bullseye group");
        PumpGuests(360);
        Check(peers.All(p => p.TargetCount == group.Length && p.Targets[group.Length-1].Id == group.Length),
            "all guests see all pages");
        Check(peers.All(p => p.BayRevision == 1), "repeat does not move twice");
        host.MoveToBay(3);
        host.Pump(370);
        PumpGuests(380);
        Check(peers.All(p => p.BayRevision == 2 && p.Bay == 3 && p.TargetCount == 0), "same bay restart clears targets");
        host.MoveToBay(0);
        host.Pump(390);
        PumpGuests(400);
        Check(peers.All(p => p.BayRevision == 3 && p.Bay == 0) &&
            peers.Select(p => p.BaySlot).SequenceEqual(slots), "stable return positions");
        Console.WriteLine("PASS four-player range travel, guest gate, repeat, restart and lobby slots");
    }

    static void SandboxSpawns()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        guest.Publish(Frame(1, 10));
        Check(!guest.RequestSpawn(1, 77, 1, 10), "no Hub spawn");
        Thread.Sleep(20);
        host.Pump(20);
        host.StartSandbox(909, 30);
        Thread.Sleep(20);
        guest.Pump(40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Thread.Sleep(20);
        host.Pump(60);
        Thread.Sleep(20);
        guest.Pump(70);
        var score = new RangeScore { Phase = RangePhase.Practical, Revision = 2, Points = -5, Total = 3250,
            Time = 4.75f, Shots = 9, Missed = 2, AHits = 3, CHits = 2, DHits = 1, APercent = 60, CPercent = 32,
            DPercent = 8, APoints = 5, CPoints = 4, DPoints = 2, Penalties = 30, HitPoints = 25 };
        Check(!guest.PublishScore(score) && host.PublishScore(score), "only host can score");
        Thread.Sleep(20);
        guest.Pump(71);
        Check(!guest.LatestScore.HasValue, "no range route before first pose");
        guest.Publish(Frame(1, 71));
        Thread.Sleep(20);
        host.Pump(72);
        host.PublishScore(score);
        Thread.Sleep(20);
        guest.Pump(73);
        var received = guest.LatestScore;
        Check(received.HasValue && received.Value.Equals(score), "practical score roundtrip");
        score.Time = float.NaN;
        Check(!host.PublishScore(score), "reject malformed timer");
        score.Time = 42;
        score.Phase = RangePhase.Running;
        score.Revision = 1;
        host.PublishScore(score);
        Thread.Sleep(20);
        guest.Pump(74);
        Check(guest.LatestScore.Value.Equals(received.Value), "ignore stale revision");
        score.Revision = 3;
        host.PublishScore(score);
        score.Time = 41;
        host.PublishScore(score);
        Thread.Sleep(20);
        guest.Pump(76);
        Check(guest.LatestScore.Value.Time == 41, "timer update");
        var targets = new RangeTarget[PoseSession.TargetLimit];
        for (int i=0; i<targets.Length; i++)
            targets[i] = new RangeTarget { Id=(uint)i+1, Kind=(uint)i%3, Pose=Frame(1,71).Head, X=1,Y=2,Z=.5f };
        Check(!guest.PublishTargets(targets,25) && host.PublishTargets(targets,25), "only leader supplies targets");
        Thread.Sleep(20);
        guest.Pump(77);
        Check(guest.TargetCount == 25 && guest.Targets[24].Id == 25 && guest.Targets[1].Kind == 1 &&
            guest.Targets[24].Z == .5f, "multi-page bullseyes");
        targets[0].X = float.NaN;
        Check(!host.PublishTargets(targets,1) && host.PublishTargets(targets,0), "invalid scale and clear");
        Thread.Sleep(20);
        guest.Pump(78);
        Check(guest.TargetCount == 0, "bullseye reset");
        targets[0].X = 1;
        targets[0].Kind = 4;
        targets[0].Y = 16;
        Check(!host.PublishTargets(targets,1), "unsupported hand panel page");
        targets[0].Y = 5;
        targets[0].Z = 1.01f;
        Check(!host.PublishTargets(targets,1), "invalid hand panel progress");
        targets[0].Z = .625f;
        targets[1].Kind = 8 + 1 + 4 + 64;
        targets[2].Kind = 7;
        targets[3].Kind = RangeTarget.Hidden;
        targets[4].Kind = RangeTarget.Spinner;
        targets[5].Kind = RangeTarget.Plate;
        targets[6].Kind = RangeTarget.BrokenPlate;
        Check(host.PublishTargets(targets,7), "practical paper, steel and spinner");
        targets[1].Kind = 8 + 3;
        Check(!host.PublishTargets(targets,4), "invalid third zone hit");
        Thread.Sleep(20);
        guest.Pump(79);
        Check(guest.TargetCount == 7 && guest.Targets[3].Kind == RangeTarget.Hidden && guest.Targets[0].Kind == 4 &&
            guest.Targets[0].Y == 5 && guest.Targets[0].Z == .625f &&
            guest.Targets[4].Kind == RangeTarget.Spinner && guest.Targets[5].Kind == RangeTarget.Plate &&
            guest.Targets[6].Kind == RangeTarget.BrokenPlate &&
            guest.Targets[1].Kind == 77 && guest.Targets[2].Kind == 7, "practical target state");
        Console.WriteLine("PASS host-only range results, detailed scores, stale revision, invalid time and timer updates");
        int calls = 0;
        host.SpawnRequested = (owner, pose, device, content, count) =>
        {
            calls++;
            return owner == guest.LocalId && device == 1 && content == 77 && count == 8;
        };
        guest.Publish(Frame(2, 80));
        Check(!guest.RequestSpawn(1, 77, 9, 81) && !guest.RequestSpawn(0, 77, 1, 81) &&
            guest.RequestSpawn(1, 77, 8, 81) && !guest.RequestSpawn(1, 77, 8, 82), "allowed spawn sizes and pending limit");
        guest.Pump(182);
        Thread.Sleep(20);
        host.Pump(190);
        Thread.Sleep(20);
        guest.Pump(200);
        Check(calls == 1 && guest.SpawnAccepted == true, "retry spawned only once");
        guest.Publish(Frame(3, 300));
        Check(guest.RequestSpawn(2, 77, 1, 301), "request other device");
        Thread.Sleep(20);
        host.Pump(310);
        Check(calls == 1, "host rate limit");
        guest.Pump(405);
        Thread.Sleep(20);
        host.Pump(410);
        Thread.Sleep(20);
        guest.Pump(420);
        Check(calls == 2 && guest.SpawnAccepted == false, "device rejected");
        Check(guest.RequestSpawn(1, 77, 8, 800), "request while tracking stale");
        Thread.Sleep(20);
        host.Pump(820);
        guest.Pump(1700);
        Check(calls == 2 && guest.SpawnAccepted == false, "stale pose and timeout");
        Console.WriteLine("PASS sandbox spawn retries, limits, rejection and tracking timeout");
    }

    static void AdvanceAfterLostPlay()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new UdpClient(bind);
        using var guest = new PoseSession(id, 20, bind, (IPEndPoint)host.Client.LocalEndPoint) { CampaignEnabled = true };
        const uint facility = 20 ^ 0x43414D50;
        const uint rescueLoad = 0x101; // Load with rescue eligibility enabled for stage one.
        void Send(uint room, uint phase, uint value, ulong sender = 100)
        {
            var bytes = new byte[48];
            PosePacket.WriteHeader(bytes, id.ToByteArray(), room, 9, sender);
            PosePacket.Write(bytes, 32, phase);
            PosePacket.Write(bytes, 36, 123);
            PosePacket.Write(bytes, 40, value);
            host.Send(bytes, bytes.Length, guest.LocalEndpoint);
        }
        Send(20, 1, 0);
        Send(facility, rescueLoad, 3);
        Thread.Sleep(20);
        guest.Pump(10);
        Check(guest.CampaignSeed == 123 && guest.StageNumber == 0 && !guest.RescueRoomEligible, "no advance before layout confirmation");
        guest.ConfirmLayout(77);
        guest.Pump(20);
        Send(facility, rescueLoad, 3, 101);
        Send(facility, rescueLoad, 0);
        Send(facility, 3, 77);
        Thread.Sleep(20);
        guest.Pump(30);
        Check(!guest.Playing && guest.StageNumber == 0 && !guest.RescueRoomEligible, "reject wrong leader, empty exit and wrong-room Play");
        // The host got Ready but its final Play never arrived. Only the next Load reaches us.
        Send(facility, rescueLoad, 3);
        Send(facility, rescueLoad, 3);
        Send(facility, 1, 3); // A conflicting retry cannot revert the new decision.
        Send(20, 3, 77);
        Thread.Sleep(20);
        guest.Pump(40);
        Check(!guest.Playing && guest.StageNumber == 1 && guest.TravelExit == 3 && guest.RescueRoomEligible,
            "missed Play advances exactly once with the next rescue decision");
        guest.ConfirmLayout(78);
        Send(facility, 3, 78);
        Thread.Sleep(20);
        guest.Pump(50);
        Check(guest.Playing && guest.RescueRoomEligible, "resumed next facility after lost Play");
        Console.WriteLine("PASS campaign advance after lost Play and late control packets");
    }

    static void RecoveryTravel()
    {
        var sizes = new[] { 3,1,2,4 };
        var choices = new[] { 2,0,1,3 };
        uint route = CampaignRoute.Pack(1,3,true,sizes,choices);
        Check((route & 1)==1 && CampaignRoute.Index(route,3)==1 &&
            CampaignRoute.Unpack(route,3,sizes).SequenceEqual(choices),"host route survives local unlock differences");
        for (uint raw=0;raw<144;raw++)
        {
            int index = CampaignRoute.Index(raw,3);
            var selected = CampaignRoute.Unpack(raw,3,sizes);
            Check(CampaignRoute.Pack(index,3,(raw & 1)!=0,sizes,selected)==raw,"unique stage combination");
            uint marked = CampaignRoute.Pack(index,3,(raw & 1)!=0,sizes,selected,shuffled:true);
            Check(marked==(raw | CampaignRoute.Shuffled) && CampaignRoute.Index(marked,3)==index &&
                CampaignRoute.Unpack(marked,3,sizes).SequenceEqual(selected),"Shuffle preserves native selections");
        }
        foreach (uint invalidRoute in new[] {144u,144u | CampaignRoute.Shuffled,0x80000000u,0xc0000000u,uint.MaxValue})
        {
            bool rejected = false;
            try { CampaignRoute.Unpack(invalidRoute,3,sizes); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected,"unknown route or sandbox flag refused");
        }
        const int limit = 1 << 29;
        uint largest = CampaignRoute.Pack(0,1,true,new[] {limit},new[] {limit-1},true);
        Check(largest==0x7fffffffu && CampaignRoute.Unpack(largest,1,new[] {limit})[0]==limit-1,
            "largest route leaves sandbox bit clear");
        foreach (int count in new[] {1,2})
        {
            bool overflow = false;
            try { CampaignRoute.Pack(0,count,false,new[] {limit+1},new[] {limit/count}); }
            catch (OverflowException) { overflow = true; }
            Check(overflow,"neither stage nor catalog may overwrite Shuffle bit");
        }
        Console.WriteLine("PASS campaign variants, Shuffle, weather, catalog index, invalid route and overflow");
        route |= CampaignRoute.Shuffled;
        var key = Guid.NewGuid();
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(room,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(room,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        guest.Publish(Frame(1,10));
        Thread.Sleep(20);
        host.Pump(20);
        foreach (var invalid in new[]{(key,0),(Guid.Empty,2),(key,65536)})
        {
            bool refused = false;
            try { host.StartCampaign(501,30,1,invalid.Item1,invalid.Item2); }
            catch (ArgumentException) { refused=true; }
            Check(refused && host.StageNumber==0 && !host.CampaignSeed.HasValue,"invalid stage recovery");
        }
        host.StartCampaign(501,30,route,key,3);
        host.Pump(240);
        Thread.Sleep(20);
        guest.Pump(250);
        Check(guest.RecoveryKey==key && guest.RecoveryStage==3 && guest.StageNumber==3 &&
            guest.CampaignSeed==501 && guest.CampaignOptions==route,"recovery across repeated Load");
        host.ConfirmLayout(96);
        guest.ConfirmLayout(96);
        guest.Pump(480);
        Thread.Sleep(20);
        host.Pump(500);
        Thread.Sleep(20);
        guest.Pump(510);
        Check(host.Playing && guest.Playing && host.StageNumber==3,"both peers ready at saved stage");
        var team = new Squad();
        var player = team.Join(8,100);
        var first = team.Join(9,80);
        foreach (float health in new[]{float.NaN,0f,81f,float.PositiveInfinity})
        {
            bool refused = false;
            try { _ = new Squad.TravelHealthBatch(team,new ulong[]{8,9},new[]{30f,health}); }
            catch (InvalidOperationException) { refused=true; }
            Check(refused && player.Health==100 && first.Health==80 && player.State.Revision==0,
                "bad secondary travel health leaves host untouched");
        }
        foreach (var invalid in new[]{new ulong[]{8,8},new ulong[]{8,999},new ulong[]{8}})
        {
            bool refused = false;
            try { _ = new Squad.TravelHealthBatch(team,invalid,new[]{30f,45f}); }
            catch (InvalidOperationException) { refused=true; }
            Check(refused && player.State.Revision==0,"reject duplicate, missing or mismatched travel members");
        }
        var interrupted = new Squad.TravelHealthBatch(team,new ulong[]{8,9},new[]{30f,45f});
        Check(interrupted.Valid && player.State.Health==100 && first.Health==80,"panel preparation does not heal or damage");
        team.Leave(9);
        var replacement = team.Join(10,80);
        void Refuse(Squad.TravelHealthBatch batch)
        {
            bool refused = false;
            try { batch.Apply(); }
            catch (InvalidOperationException) { refused=true; }
            Check(refused && !batch.Valid,"reject stale or repeated travel health");
        }
        Refuse(interrupted);
        team.Join(9,80);
        Refuse(interrupted); // A transient return cannot revive the old pull.
        team.Leave(9);
        Check(player.Health==100 && player.State.Revision==0 && replacement.Health==80,
            "cancelled pull cannot partially restore health");
        var healths = new[]{30f,45f};
        var retry = new Squad.TravelHealthBatch(team,new ulong[]{8,10},healths);
        healths[0]=99;
        Check(retry.Valid,"replacement prepared");
        retry.Apply();
        Refuse(retry);
        Check(team.TravelHealth(8)==30 && player.State.Health==30 && player.State.Revision==1 &&
            team.TravelHealth(10)==45 && replacement.State.Health==45 && replacement.State.Revision==1 &&
            first.Health==80 && first.State.Revision==0,"apply captured health once to current streams only");
        var downed = new Squad.TravelHealthBatch(team,new ulong[]{8,10},new[]{90f,35f});
        replacement.Damage(45);
        Refuse(downed);
        Check(player.Health==30 && player.State.Revision==1,"fall before decision invalidates entire batch");
        Console.WriteLine("PASS recovery destination retries, stage agreement and party health");
    }

    static void HubExit(bool guestPull, bool sandbox = false)
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        guest.Publish(Frame(1, 10));
        Thread.Sleep(20);
        host.Pump(20);
        if (sandbox) host.StartSandbox(-901, 30);
        else host.StartCampaign(501, 30);
        Thread.Sleep(20);
        guest.Pump(40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Thread.Sleep(20);
        host.Pump(60);
        Thread.Sleep(20);
        guest.Pump(70);
        Check(host.Playing && guest.Playing, "Hub exit setup");
        if (sandbox)
        {
            Check(host.Sandbox && guest.Sandbox && guest.CampaignSeed == -901, "sandbox destination");
            Check(!guest.RequestPack(1, 1, 1, 72) &&
                !guest.RequestResources(1, ResourceAction.Open, default, 72), "sandbox excludes campaign machines");
            var wallets = new Wallets();
            Check(wallets.Deposit(host.LocalId, 1, 50), "sandbox wallet fixture");
            host.PublishBalances(wallets);
            Check(host.LocalBalance == 0 && wallets.Balance(host.LocalId) == 50, "sandbox excludes campaign balance");
            host.PullExit(75);
            Check(host.Playing && host.StageNumber == 0, "sandbox cannot advance to a facility");
        }
        host.PullExit(76, true, sandbox ? 1u : 0u);
        Check(host.Playing && !host.Returning, "reject mismatched facility and sandbox handles");
        guest.Publish(Frame(2, 80));
        uint handle = sandbox ? 0u : 3u;
        guest.PullExit(81, true, handle);
        guest.Pump(82);
        Thread.Sleep(20);
        host.Pump(90);
        Check(!host.Returning && host.Playing, "reject unavailable Hub exit");
        if (guestPull)
        {
            host.CanExtract = (who, pose, exit) => who == guest.LocalId && exit == handle;
            guest.Pump(205);
            Thread.Sleep(20);
            host.Pump(207);
            Check(host.Playing && !host.Returning, "unavailable Hub pull stays rejected on retry");
            guest.Publish(Frame(3, 210));
            guest.PullExit(215, true, handle);
            guest.Pump(220);
            Thread.Sleep(20);
            host.Pump(230);
        }
        else host.PullExit(230, true, handle);
        Check(host.Extracted && !host.EndWipedRun(231), "successful exit wins once");
        Thread.Sleep(20);
        guest.Pump(240);
        Thread.Sleep(20);
        host.Pump(250);
        Check(host.CanReopenHub(250) && guest.Extracted && guest.ReturnSession == host.ReturnSession &&
            guest.StageNumber == 0 && !guest.Playing, "successful group Hub extraction");
    }

    static void Campaign(bool mismatch)
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var other = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        using var late = new PoseSession(id, 20 ^ 0x43414D50, bind, host.LocalEndpoint);
        guest.Publish(Frame(0, 0));
        other.Publish(Frame(0, 0));
        Thread.Sleep(20);
        host.Pump(10);
        host.Publish(Frame(1, 10));
        host.StartCampaign(-100, 11);
        Thread.Sleep(20);
        guest.Pump(50);
        other.Pump(50);
        Check(guest.CampaignSeed == -100 && other.CampaignSeed == -100 &&
            host.Tracks.Count == 0 && guest.Tracks.Count == 0, "campaign seed and Hub clear");
        host.ConfirmLayout(14);
        guest.ConfirmLayout(14);
        guest.Pump(5000);
        Thread.Sleep(20);
        host.Pump(5100);
        Check(!host.Playing, "still waiting for last guest");
        late.Publish(Frame(1, 5100));
        other.ConfirmLayout(mismatch ? 15u : 14u);
        other.Pump(5400);
        Thread.Sleep(20);
        host.Pump(5500);
        Check(host.Tracks.Count == 0, "no early pose admission");
        Thread.Sleep(20);
        guest.Pump(5600);
        other.Pump(5600);
        if (mismatch)
        {
            Check(host.TravelFailed && guest.TravelFailed && other.TravelFailed &&
                !guest.Playing && !other.Playing && !host.Playing, "reject divergent layout");
            return;
        }
        Check(host.Playing && guest.Playing && other.Playing, "all maps agree");
        Check(host.WaitingForPartyPoses(5700), "wait for initial guest poses");
        late.Publish(Frame(2, 5700));
        guest.Publish(Frame(2, 5700));
        other.Publish(Frame(2, 5700));
        Thread.Sleep(20);
        host.Pump(5800);
        Check(!host.WaitingForPartyPoses(5800), "first poses enable squad wipe");
        Check(host.Tracks.Count == 2 && !host.Tracks.ContainsKey(late.LocalId), "frozen campaign roster");
        host.Publish(Frame(3, 5800));
        Thread.Sleep(20);
        guest.Pump(5900);
        Check(guest.Tracks.ContainsKey(host.LocalId), "facility poses resume");
        int presses = 0, states = 0;
        host.DoorPressed += (id, index, pose) =>
        {
            Check(id == guest.LocalId && index == (7 | 1 << 16) && pose.Sequence == 2, "wrong door caller");
            presses++;
        };
        guest.DoorsReceived += (buffer, offset, count, captives) =>
        {
            Check(captives.Known == 0 && captives.Freed == 0 && captives.Leaving == 0 && !captives.Canned.HasValue &&
                count == 8 && buffer[offset + 7] == 7, "door open, locked and quiet flags");
            states++;
        };
        Check(!host.PressDoor(7, 5900) && !guest.PressDoor(PoseSession.MaxDoors, 5900) &&
            !guest.PressDoor(7,5900,-1) && !guest.PressDoor(7,5900,256) &&
            guest.PressDoor(7, 5900, 1) && !guest.PressDoor(7, 5901), "door role, bounds and cooldown");
        float guestScale = 1, otherScale = 1;
        guest.SlowdownChanged += scale => guestScale = scale;
        other.SlowdownChanged += scale => otherScale = scale;
        Check(!guest.PublishSlowdown(.25f) && !host.PublishSlowdown(float.NaN) &&
            !host.PublishSlowdown(0) && !host.PublishSlowdown(1.1f) && host.PublishSlowdown(.25f),
            "only host can send bounded world slowdown");
        int effectUpdates = 0, misdirected = 0;
        other.EffectsChanged += (_,_,_,_,_,_,_) => misdirected++;
        guest.EffectsChanged += (cleanse,ghost,shield,gravity,ammo,quad,muscle) =>
        {
            Check(cleanse == 34 && ghost.Seconds == 15 && ghost.Magnitude == 1 &&
                shield.Seconds == 10 && shield.Magnitude == .9f &&
                gravity.Seconds == 5 && gravity.Magnitude == .5f && ammo.Seconds == 8 && ammo.Magnitude == 1 &&
                quad.Seconds == 11 && quad.Magnitude == 1 && muscle.Seconds == 9 && muscle.Magnitude == 6, "capsule state values");
            effectUpdates++;
        };
        Check(!guest.PublishEffects(other.LocalId,0,default,default,default) &&
            !host.PublishEffects(late.LocalId,0,default,default,default), "effect sender and recipient");
        foreach (var bad in new[] { new PoseSession.TimedEffect(float.NaN,1),
            new PoseSession.TimedEffect(0,1), new PoseSession.TimedEffect(601,.1f),
            new PoseSession.TimedEffect(1,1.1f), new PoseSession.TimedEffect(1,float.NegativeInfinity) })
            Check(!host.PublishEffects(guest.LocalId,0,default,bad,default) &&
                !host.PublishEffects(guest.LocalId,0,default,default,default,bad) &&
                !host.PublishEffects(guest.LocalId,0,default,default,default,default,bad), "invalid timed effect");
        foreach (var invalid in new[] {float.NaN, -1, 17, float.PositiveInfinity})
            Check(!host.PublishEffects(guest.LocalId,0,default,default,default,
                muscle:new PoseSession.TimedEffect(9,invalid)), "invalid muscle effect");
        Check(host.PublishEffects(guest.LocalId,34,new PoseSession.TimedEffect(15,1),
            new PoseSession.TimedEffect(10,.9f),new PoseSession.TimedEffect(5,.5f),new PoseSession.TimedEffect(8,1),new PoseSession.TimedEffect(11,1),new PoseSession.TimedEffect(9,6)), "send personal effects");
        int consumedCount = 0;
        guest.ItemConsumed += id =>
        {
            Check(id == 42, "consumed item identity");
            consumedCount++;
        };
        Check(!guest.PublishConsumed(42) && !host.PublishConsumed(0) && host.PublishConsumed(42),
            "only the host removes nonzero item IDs");
        int vanishedCount = 0;
        guest.ItemVanished += (id, at) => { Check(id == 77, "vanished item identity"); vanishedCount++; };
        guest.PublishVanished(77);
        host.PublishVanished(0);
        host.PublishVanished(77);
        int updates = 0;
        guest.ReadersReceived += (readers,count) =>
        {
            Check(count == PoseSession.MaxReaders && readers[0].Rejected && !readers[0].Accepted &&
                readers[count-1].Accepted && !readers[count-1].Rejected &&
                readers[count-1].Content == 0xabcdef12 && readers[count-1].LooseId == 32,
                "replicate reader lights and accepted card identity");
            updates++;
        };
        var cardStates = new PoseSession.ReaderState[PoseSession.MaxReaders];
        cardStates[0] = new PoseSession.ReaderState(false,true);
        cardStates[cardStates.Length-1] = new PoseSession.ReaderState(true,false,0xabcdef12,32);
        host.PublishReaders(cardStates);
        host.PublishReaders(new PoseSession.ReaderState[PoseSession.MaxReaders+1]);
        host.PublishReaders(new[] { new PoseSession.ReaderState(false,true,100,42) });
        int payments = 0;
        guest.CoinLocksReceived += (buffer, offset, count) =>
        {
            Check(count == PoseSession.MaxCoinLocks && PosePacket.Read(buffer, offset) == 25 &&
                PosePacket.Read(buffer, offset + 4*(count-1)) == 0x80000032u,
                "partial payment and unlocked coin lock");
            payments++;
        };
        var locks = new uint[PoseSession.MaxCoinLocks];
        locks[0] = 25;
        locks[locks.Length-1] = 0x80000032u;
        host.PublishDoors(new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 }, locks);
        host.PublishDoors(new byte[0], new uint[PoseSession.MaxCoinLocks+1]);
        host.PublishDoors(new byte[] { 32 });
        Thread.Sleep(20);
        host.Pump(5910);
        guest.Pump(5990);
        Thread.Sleep(20);
        host.Pump(6000);
        other.Pump(6000);
        Check(guestScale == .25f && otherScale == .25f && host.PublishSlowdown(1), "slowdown reaches every guest");
        Thread.Sleep(20);
        guest.Pump(6010);
        other.Pump(6010);
        Check(guestScale == 1 && otherScale == 1, "world time restored");
        Check(effectUpdates == 1 && misdirected == 0, "only the holder receives personal effects");
        Check(vanishedCount == 1 && consumedCount == 1, "consumed item delivery");
        Check(updates == 1, "invalid or oversized keycard snapshot");
        Check(presses == 1 && states == 1 && payments == 1, "door state validation and duplicate suppression");
        Check(guest.PressDoor(8, 6300), "new press");
        Thread.Sleep(20);
        host.Pump(6310);
        Check(presses == 1, "expired hand pose");
        var wallets = new Wallets();
        Check(wallets.Deposit(guest.LocalId, 9, 50) && !wallets.Deposit(other.LocalId, 9, 50) &&
            wallets.Deposit(other.LocalId, 10, 10) && !wallets.Deposit(guest.LocalId, 11, -5) &&
            !wallets.Deposit(other.LocalId, 12, int.MaxValue), "one deposit per coin");
        Check(!wallets.Withdraw(other.LocalId, 20, () => true) && !wallets.Withdraw(guest.LocalId, -1, () => true),
            "insufficient balance and invalid cost");
        host.PublishBalances(wallets);
        Thread.Sleep(20);
        guest.Pump(6400);
        other.Pump(6400);
        Check(guest.LocalBalance == 50 && other.LocalBalance == 10 && host.LocalBalance == 0,
            "separate wallet snapshots");
        guest.Publish(Frame(3, 7000));
        Thread.Sleep(20);
        host.Pump(7010);
        int coins = 0;
        host.WithdrawalRequested += (who, machine, amount, frame) =>
        {
            Check(who == guest.LocalId && machine == 3 && frame.Sequence == 3 && amount == 20 &&
                wallets.Withdraw(who, amount, () => ++coins == 1), "valid purchase");
        };
        Check(guest.Withdraw(3, 20, 7020), "payment request");
        Thread.Sleep(20);
        host.Pump(7030);
        guest.Pump(7120);
        Thread.Sleep(20);
        host.Pump(7130);
        Check(coins == 1 && !wallets.Withdraw(guest.LocalId, 10, () => false), "one payout and failed spawn refund");
        host.PublishBalances(wallets);
        Thread.Sleep(20);
        guest.Pump(7140);
        other.Pump(7140);
        Check(guest.LocalBalance == 30 && other.LocalBalance == 10 && host.LocalBalance == 0,
            "only purchasing player pays");
        Console.WriteLine("PASS separate player balances, duplicate coins, insufficient funds and one shared payout per withdrawal");
        int operations = 0;
        var stock = new Resources3(0, 200, 0);
        host.ResourceHandler = (player, machine, action, amount, pose) =>
        {
            Check(machine == 27 && player == guest.LocalId && action == ResourceAction.Dispense &&
                amount.Fits(stock) && amount.Metal == 200, "facility resource request");
            operations++;
            stock = default;
            return true;
        };
        guest.Publish(Frame(4, 7200));
        other.Publish(Frame(4, 7200));
        Thread.Sleep(20);
        host.Pump(7210);
        host.PublishResources(stock, 27, 2);
        Thread.Sleep(20);
        guest.Pump(7220);
        other.Pump(7220);
        Check(guest.Pool.Metal == 200 && other.Pool.Metal == 200 &&
            !guest.RequestResources(27, ResourceAction.Dispense, new Resources3(-1, 200, 0), 7220) &&
            !guest.RequestResources(27, ResourceAction.Dispense, new Resources3(0, 5001, 0), 7220),
            "resource pool snapshot and invalid amounts");
        Check(guest.RequestResources(27, ResourceAction.Dispense, stock, 7230), "request pack");
        Thread.Sleep(20);
        host.Pump(7240);
        guest.Pump(7380);
        Thread.Sleep(20);
        host.Pump(7390);
        host.PublishResources(stock, 27, 1);
        Thread.Sleep(20);
        guest.Pump(7400);
        other.Pump(7400);
        Check(operations == 1 && guest.Waiting == ResourceAction.None &&
            guest.Pool.Metal == 0 && other.Pool.Metal == 0, "single public dispense after retry");
        Console.WriteLine("PASS level resource limits, shared debit, retries and acknowledgement");
        // Two squads: each hears its own amount, and what a guest buys is taken once.
        var theirs = new Resources3(700, 1700, 0);
        host.PoolOf = id => id == guest.LocalId ? theirs : new Resources3(5, 6, 7);
        host.ResourceHandler = (player, machine, action, amount, pose) =>
        {
            Check(player == guest.LocalId && action == ResourceAction.Spend, "only the buyer pays");
            operations++;
            theirs = new Resources3(theirs.Meat - amount.Meat, theirs.Metal - amount.Metal, theirs.Mustard - amount.Mustard);
            return true;
        };
        Check(guest.RequestResources(27, ResourceAction.Spend, new Resources3(0, 60, 0), 7410) &&
            !guest.RequestResources(27, ResourceAction.Denied, default, 7410), "spend request");
        Thread.Sleep(20);
        host.Pump(7420);
        guest.Pump(7570);
        Thread.Sleep(20);
        host.Pump(7580);
        host.PublishResources(new Resources3(1250, 0, 0), 27, 1);
        Thread.Sleep(20);
        guest.Pump(7590);
        other.Pump(7590);
        Check(operations == 2 && guest.Waiting == ResourceAction.None && guest.Answer == ResourceAction.Spend && guest.Pool.Metal == 1640 &&
            guest.Pool.Meat == 700 && other.Pool.Meat == 5 && host.Pool.Meat == 1250, "each squad has its own resources");
        host.PoolOf = null;
        Console.WriteLine("PASS separate resources for each squad and one charge for each purchase");
        var bytes = new byte[ExtractedItem.Maximum];
        var cartridges = new (uint Content, bool Fired)[ExtractedItem.Limit];
        for (int n = 0; n < cartridges.Length; n++) cartridges[n] = ((uint)n + 1, n % 2 != 0);
        int size = new ExtractedItem(99, cartridges).Write(bytes);
        Check(ExtractedItem.Read(bytes, size).Rounds[199] == (200u, true) &&
            ExtractedItem.Read(bytes, size - 1) == null, "maximum magazine and truncation");
        bytes[size - 1] = 2;
        Check(ExtractedItem.Read(bytes, size) == null, "invalid fired flag");
        PosePacket.Write(bytes, 56, uint.MaxValue);
        Check(ExtractedItem.Read(bytes, size) == null, "invalid count");
        size = new ExtractedItem(1, Array.Empty<(uint, bool)>()).Write(bytes);
        Check(ExtractedItem.Read(bytes, size).Rounds.Length == 0, "empty magazine");
        size = new ExtractedItem(1).Write(bytes);
        Check(ExtractedItem.Read(bytes, size).Rounds == null, "ordinary loot");
        var assembly = new ExtractedItem.Weapon {
            Magazine = 35, MagazineSeed = -20, Chamber = 42, Fired = true,
            Mounts = new[] {
                new ExtractedItem.Mount { Item = 85, Seed = 44, Socket = 2, Slot = 1, Point = 3, Rail = -.03f, Flipped = true },
                new ExtractedItem.Mount { Item = 12, Parent = 1, Turns = .5f } }
        };
        size = new ExtractedItem(888, cartridges, assembly).Write(bytes);
        var packed = ExtractedItem.Read(bytes, size);
        Check(packed.Seed == 888 && packed.Rounds[199] == (200u,true) && packed.Gun.Magazine == 35 &&
            packed.Gun.MagazineSeed == -20 && packed.Gun.Fired && packed.Gun.Chamber == 42 &&
            packed.Gun.Mounts.SequenceEqual(assembly.Mounts), "assembled weapon round trip");
        Check(ExtractedItem.Read(bytes,size-1) == null, "truncated weapon");
        bytes[ExtractedItem.GunHeader+8] = 1;
        Check(ExtractedItem.Read(bytes,size) == null, "cyclic weapon mount");
        bytes[ExtractedItem.GunHeader+8] = 0;
        PosePacket.WriteFloat(bytes, ExtractedItem.GunHeader+16, float.NaN);
        Check(ExtractedItem.Read(bytes,size) == null, "invalid threaded attachment");
        size = new ExtractedItem(7,null,new ExtractedItem.Weapon()).Write(bytes);
        Check(ExtractedItem.Read(bytes,size).Gun.Magazine == 0 && ExtractedItem.Read(bytes,size).Rounds == null,
            "unloaded weapon without a magazine");
        size = new ExtractedItem(7,Array.Empty<(uint,bool)>(),new ExtractedItem.Weapon { Magazine = 5 }).Write(bytes);
        Check(ExtractedItem.Read(bytes,size).Rounds.Length == 0, "empty inserted magazine");
        bool refused = false;
        try
        {
            new ExtractedItem(5,cartridges,new ExtractedItem.Weapon { Magazine = 35,
                Mounts = Enumerable.Repeat(assembly.Mounts[0],7).ToArray() });
        }
        catch (ArgumentException) { refused = true; }
        Check(refused,"assembled weapon packet budget");
        var manual = new ExtractedItem.Weapon { Chamber = 0, Cocked = true,
            More = new (uint,bool)[] { (9,true),(0,false),(8,false) }, Inside = new (uint,bool)[] { (7,false),(7,true) } };
        size = new ExtractedItem(12,null,manual).Write(bytes);
        var kept = ExtractedItem.Read(bytes,size)?.Gun;
        Check(kept != null && kept.Cocked && !kept.Fired && kept.Chamber == 0 && kept.More.SequenceEqual(manual.More) &&
            kept.Inside.SequenceEqual(manual.Inside), "manual gun chambers and fixed magazine");
        Check(ExtractedItem.Read(bytes,size-5) == null, "truncated manual gun");
        PosePacket.Write(bytes,ExtractedItem.GunHeader+15,0u);
        Check(ExtractedItem.Read(bytes,size) == null, "empty round in a fixed magazine");
        refused = false;
        try { new ExtractedItem(1,null,new ExtractedItem.Weapon { More = new (uint,bool)[ExtractedItem.MaxMore+1] }); }
        catch (ArgumentException) { refused = true; }
        Check(refused,"too many chambers");
        Console.WriteLine("PASS extraction payload bounds, assembled weapons, empty magazine and ordinary loot");
        int reserved = 0, stored = 0, returned = 0, committed = 0;
        host.ReservePack = (player, item, epoch, content, now) =>
        {
            if (player != guest.LocalId || item != 37 || content != 123 || epoch != reserved + 1) return null;
            reserved++;
            if (reserved == 3) return new ExtractedItem(-98765, cartridges);
            return new ExtractedItem(-98765, new[] { (41u, false), (42u, true), (41u, true) },
                reserved == 2 ? assembly : null);
        };
        guest.StorePack = (item, content, seed) =>
        {
            if (stored == 2)
            {
                Check(seed.Rounds.Length == ExtractedItem.Limit && seed.Rounds[199] == (200u, true),
                    "maximum magazine over UDP");
                stored++;
                return false;
            }
            Check(seed.Seed == -98765 && seed.Rounds.Length == 3 && seed.Rounds[0] == (41u, false) &&
                seed.Rounds[1] == (42u, true) && seed.Rounds[2] == (41u, true), "native seed and ordered rounds");
            Check(stored == 0 ? seed.Gun == null : seed.Gun?.Magazine == 35 &&
                seed.Gun.Mounts.SequenceEqual(assembly.Mounts), "private weapon assembly over UDP");
            return ++stored == 2;
        };
        other.StorePack = (item, content, seed) => throw new Exception("Private pack leaked.");
        host.FinishPack = (item, accepted) => { if (accepted) committed++; else returned++; };
        Check(!guest.RequestPack(0, 1, 123, 7410) && !host.RequestPack(37, 1, 123, 7410), "invalid transfer");
        for (uint attempt = 1; attempt <= 3; attempt++)
        {
            long start = 7420 + attempt * 400;
            guest.Publish(Frame(4 + attempt, (uint)start));
            other.Publish(Frame(4 + attempt, (uint)start));
            Check(guest.RequestPack(37, Math.Min(attempt, 2u), 123, start) &&
                !guest.RequestPack(38, 1, 123, start), "one transfer per player");
            Check(other.RequestPack(37, attempt, 123, start), "contending transfer");
            guest.Pump(start + 150);
            Thread.Sleep(20);
            host.Pump(start + 160);
            Thread.Sleep(20);
            guest.Pump(start + 170);
            other.Pump(start + 170);
            guest.Pump(start + 325);
            Thread.Sleep(20);
            host.Pump(start + 335);
            Thread.Sleep(20);
            guest.Pump(start + 345);
            Check(!guest.Transferring && !other.Transferring, "transfer settled");
        }
        Check(reserved == 2 && stored == 2 && returned == 1 && committed == 1, "private extraction exactly once");
        int draws = 0;
        host.ReleaseItem = (player, item, hand, extracted, now) =>
        {
            Check(player == guest.LocalId && item == 37 && hand == Side.Right && !extracted, "private draw identity");
            draws++;
            return true;
        };
        Check(other.LeaveGrid(37, 2, 123, 8970, Side.Left, false) &&
            guest.LeaveGrid(37, 1, 123, 8970, Side.None, true), "wrong player and stale grid exit");
        Thread.Sleep(20);
        host.Pump(8980);
        Thread.Sleep(20);
        guest.Pump(8990);
        other.Pump(8990);
        Check(draws == 0 && !guest.Transferring && !other.Transferring, "grid ownership enforced");
        Check(guest.LeaveGrid(37, 2, 123, 9000, Side.Right, false), "return stored item");
        guest.Pump(9150);
        Thread.Sleep(20);
        host.Pump(9160);
        Thread.Sleep(20);
        guest.Pump(9170);
        Check(draws == 1 && !guest.Transferring, "one draw after duplicate packets");
        Console.WriteLine("PASS private grid withdrawal, wrong owner, stale receipt and retry");
        guest.Publish(Frame(8, 9250));
        Check(guest.RequestPack(37, 3, 123, 9250), "start interrupted extraction");
        Thread.Sleep(20);
        host.Pump(9260);
        Thread.Sleep(20);
        guest.Pump(9270);
        Thread.Sleep(20);
        // Expire the route before the queued receipt reaches the host.
        host.Pump(12300);
        Check(guest.Transferring && stored == 3 && returned == 1 && !host.Tracks.ContainsKey(guest.LocalId),
            "keep unresolved reservation across tracking loss");
        guest.Publish(Frame(9, 12310));
        other.Publish(Frame(9, 12310));
        Thread.Sleep(20);
        host.Pump(12320);
        Thread.Sleep(20);
        guest.Pump(12330);
        other.Pump(12330);
        Check(host.Parked(guest.LocalId) && host.Parked(other.LocalId), "return waits for position correction");
        guest.Publish(Frame(10, 12510));
        other.Publish(Frame(10, 12510));
        guest.Pump(12510);
        Thread.Sleep(20);
        host.Pump(12520);
        Thread.Sleep(20);
        guest.Pump(12530);
        Check(!guest.Transferring && returned == 2 && committed == 1 && stored == 3 && reserved == 3,
            "restore without repeating local storage on route recovery");
        guest.Publish(Frame(11, 12600));
        other.Publish(Frame(11, 12600));
        Thread.Sleep(20);
        host.Pump(12610);
        guest.PullExit(12615, handle: 7);
        guest.Pump(12620);
        Thread.Sleep(20);
        host.Pump(12630);
        Check(host.Playing && host.StageNumber == 0, "reject unavailable exit");
        host.CanAdvance = (who, pose, exit) => who == guest.LocalId && exit == 7;
        guest.Pump(12750);
        Thread.Sleep(20);
        host.Pump(12760);
        Thread.Sleep(20);
        Check(host.Playing && host.StageNumber == 0, "locked pull cannot advance on retry after unlock");
        guest.Publish(Frame(12, 12761));
        guest.PullExit(12762, handle: 8);
        guest.Pump(12762);
        Thread.Sleep(20);
        host.Pump(12763);
        Check(host.Playing && host.StageNumber == 0, "wrong handle cannot borrow a nearby exit");
        guest.Publish(Frame(13, 12764));
        guest.PullExit(12765, handle: 7);
        guest.Pump(12765);
        Thread.Sleep(20);
        host.Pump(12766);
        Thread.Sleep(20);
        guest.Pump(12770);
        other.Pump(12770);
        Check(!host.Playing && host.StageNumber == 1 && guest.StageNumber == 1 && other.StageNumber == 1,
            "guest exit advances whole group");
        Check(host.TravelExit == 7 && guest.TravelExit == 7 && other.TravelExit == 7, "guest destination agreed");
        host.ConfirmLayout(99);
        guest.ConfirmLayout(99);
        other.ConfirmLayout(99);
        guest.Pump(12800);
        other.Pump(12800);
        Thread.Sleep(20);
        host.Pump(12810);
        Thread.Sleep(20);
        guest.Pump(12820);
        other.Pump(12820);
        Check(host.Playing && guest.Playing && other.Playing, "matching next stage");
        host.PullExit(12900, handle: 2);
        host.Pump(12900);
        Thread.Sleep(20);
        guest.Pump(12910);
        other.Pump(12910);
        Check(host.StageNumber == 2 && guest.StageNumber == 2 && other.StageNumber == 2, "host exit");
        Check(host.TravelExit == 2 && guest.TravelExit == 2 && other.TravelExit == 2, "host destination agreed");
        Console.WriteLine("PASS guest and host next-level handles with three peers");
        host.ConfirmLayout(123);
        guest.ConfirmLayout(123);
        other.ConfirmLayout(123);
        guest.Pump(13000);
        other.Pump(13000);
        Thread.Sleep(20);
        host.Pump(13010);
        Thread.Sleep(20);
        guest.Pump(13020);
        other.Pump(13020);
        Check(host.Playing && guest.Playing && other.Playing && !guest.EndWipedRun(13020),
            "only the host ends a run");
        int gearTransfers = 0;
        host.Departing += _ => gearTransfers++;
        Check(host.EndWipedRun(13030) && !host.EndWipedRun(13031) && !host.Playing, "one wipe");
        Thread.Sleep(20);
        guest.Pump(13040);
        Thread.Sleep(20);
        host.Pump(13250);
        Check(!host.CanReopenHub(13250) && guest.CanReopenHub(13250), "wait for last receipt");
        Thread.Sleep(20);
        other.Pump(13260);
        Thread.Sleep(20);
        host.Pump(13270);
        Check(host.CanReopenHub(13270) && other.CanReopenHub(13270) &&
            !guest.Playing && !other.Playing && host.ReturnSession != id &&
            guest.ReturnSession == host.ReturnSession && other.ReturnSession == host.ReturnSession &&
            gearTransfers == 0, "wipe returns party once without gear");
        AdvanceAfterLostPlay();
        HubExit(false);
        HubExit(true);
        HubExit(true, true);
        SandboxBays();
        SandboxSpawns();
        Console.WriteLine("PASS sandbox map, blocked facility advance and group return");
        Console.WriteLine("PASS host and guest Hub exits, unavailable handle, retry and result isolation");
        Console.WriteLine("PASS host-only wipe, delayed receipt, fresh Hub session and no gear transfer");
        Console.WriteLine("PASS extraction receipt recovery after tracking timeout");
        Console.WriteLine("PASS private pack transfer, full container return, retries, contention and stale epoch");
        Console.WriteLine("PASS door input, cooldown, duplicate, stale tracking and lock flags");
        Console.WriteLine("PASS campaign barrier, long load, frozen roster, layout mismatch and facility poses");
    }
}
