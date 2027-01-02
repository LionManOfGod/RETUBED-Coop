using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // The host repeats its friendly fire setting once a second. Tests that count packets skip it.
    static byte[] Next(System.Net.Sockets.UdpClient from, ref System.Net.IPEndPoint source)
    {
        byte[] data;
        do data = from.Receive(ref source); while (data.Length == 48 && data[3] == 93);
        return data;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static PoseFrame Frame(uint sequence, uint time)
    {
        var head = new TrackedPose(sequence % 500 / 100f, 1.8f, -2, 0, 0, 0, 1);
        var left = new TrackedPose(-1, 1, 2, 1, 0, 0, 0);
        var right = new TrackedPose(1, 1, 2, 0, 0.6f, 0, 0.8f);
        return new PoseFrame(sequence, time, head, left, right);
    }

    static void Codec()
    {
        var session = Guid.NewGuid().ToByteArray();
        const ulong player = 0x123456789abcdef0;
        var bytes = new byte[PosePacket.Size + 1];
        for (uint sequence = 0; sequence < 100000; sequence++)
        {
            var frame = Frame(sequence, sequence * 33).WithMovement((byte)(64 | (sequence & 63)));
            Check(new PosePacket(player, frame).Encode(bytes, session, 45), "encode");
            Check(PosePacket.TryDecode(bytes, PosePacket.Size, session, 45, out var packet), "decode");
            Check(packet.Player == player && packet.Frame.Equals(frame), "round trip");
        }
        Check(bytes[24] == 0xf0 && bytes[31] == 0x12 && bytes[66] == 128 && bytes[67] == 63, "wire order");
        bool Valid(int count) => PosePacket.TryDecode(bytes, count, session, 45, out _);
        for (int count = -1; count <= bytes.Length; count++)
            Check(Valid(count) == (count == PosePacket.Size), "length");
        byte movement = bytes[326];
        foreach (byte invalid in new byte[] {1,63,128,255})
        {
            bytes[326] = invalid;
            Check(!Valid(PosePacket.Size),"invalid movement flags");
        }
        bytes[326] = movement;
        foreach (int index in new[] { 0, 1, 2, 3, 4, 19, 20 })
        {
            bytes[index] ^= 1;
            Check(!Valid(PosePacket.Size), "header");
            bytes[index] ^= 1;
        }
        foreach (int offset in new[] { 40, 68, 96, 64, 92, 120 })
        {
            foreach (float value in new[] { float.NaN, float.PositiveInfinity, 20000f })
            {
                new PosePacket(player, Frame(1, 2)).Encode(bytes, session, 45);
                BitConverter.GetBytes(value).CopyTo(bytes, offset);
                Check(!Valid(PosePacket.Size), "invalid pose");
            }
        }
        var plain = Frame(12, 34);
        var muzzle = new TrackedPose(.2f, 1.65f, -1.5f, 0, 0, 0, 1);
        var gun = new HeldGun(42, plain.Head, muzzle);
        var armed = new PoseFrame(12, 34, plain.Head, plain.LeftHand, plain.RightHand, gun, gun);
        Check(new PosePacket(player, armed).Encode(bytes, session, 45) &&
            PosePacket.TryDecode(bytes, PosePacket.Size, session, 45, out var both) &&
            both.Frame.Equals(armed), "dual wield");
        foreach (int offset in new[] { 124, 184 })
        {
            foreach (int field in new[] { 0, 4, 32, 56 })
            {
                new PosePacket(player, armed).Encode(bytes, session, 45);
                BitConverter.GetBytes(field == 0 ? 0f : 17f).CopyTo(bytes, offset + field);
                Check(!Valid(PosePacket.Size), "invalid gun reference, reach or rotation");
            }
        }
        Check(new PosePacket(player, plain).Encode(bytes, session, 45) && Valid(PosePacket.Size),
            "holster clears reused buffer");
        var reference = new TrackedPose(.05f,-.04f,.01f,0,0,0,1);
        var braced = new PoseFrame(14,36,plain.Head,plain.LeftHand,plain.RightHand,
            leftGrip:new Grip(10,3),rightGrip:new Grip(10,3,220),rightReference:reference,foregrip:2);
        Check(!armed.CanResume(Side.Left,0) && !braced.CanResume(Side.Right,0) &&
            plain.CanResume(Side.Right,0), "travel requires a free hand");
        var destination = new Holster[Holster.Count];
        destination[8] = new Holster(2,plain.Head);
        var wearing = new PoseFrame(14,36,plain.Head,plain.LeftHand,plain.RightHand,
            rightSlot:new Holster(Holster.Occupied,plain.Head), pockets:destination);
        const Side chest = Side.FirstPocket + 8;
        Check(wearing.CanResume(chest,2) && !wearing.CanResume(chest,3) &&
            !wearing.CanResume(chest,int.MaxValue) && !plain.CanResume(chest,1) &&
            !wearing.CanResume(Side.RightHip,1) && wearing.CanResume(Side.LeftHip,int.MaxValue),
            "travel checks rig capacity, missing pockets, personal occupancy and hip fallback");
        var forePacket = new PosePacket(player,braced);
        var foreBytes = new byte[forePacket.Length];
        Check(forePacket.Encode(foreBytes,session,45) &&
            PosePacket.TryDecode(foreBytes,foreBytes.Length,session,45,out var foreDecoded) &&
            foreDecoded.Frame.Equals(braced), "alternate rifle grip with primary trigger");
        foreach (int field in new[] {244,248,260,2})
        {
            forePacket.Encode(foreBytes,session,45);
            foreBytes[field] ^= 1;
            Check(!PosePacket.TryDecode(foreBytes,foreBytes.Length,session,45,out _),
                "reject mismatched foregrip ID, epoch, support trigger or version");
        }
        var removal = new PoseFrame(15,37,plain.Head,plain.LeftHand,plain.RightHand,
            leftGrip:new Grip(10,3,255),rightGrip:new Grip(10,3),rightReference:reference,foregrip:128);
        Check(new PosePacket(player,removal).Encode(foreBytes,session,45) &&
            PosePacket.TryDecode(foreBytes,foreBytes.Length,session,45,out var removeDecoded) &&
            removeDecoded.Frame.Equals(removal),"mounted foregrip trigger");
        foreBytes[324] = 152;
        Check(!PosePacket.TryDecode(foreBytes,foreBytes.Length,session,45,out _),"invalid attachment index");
        var reversed = new PoseFrame(15,37,plain.Head,plain.LeftHand,plain.RightHand,
            leftGrip:new Grip(10,3,255),rightGrip:new Grip(10,3),leftReference:reference,foregrip:1);
        Check(new PosePacket(player,reversed).Encode(foreBytes,session,45) &&
            PosePacket.TryDecode(foreBytes,foreBytes.Length,session,45,out var reverseDecoded) &&
            reverseDecoded.Frame.Equals(reversed), "left-handed rifle grip");
        Check(new PosePacket(player,plain).Encode(foreBytes,session,45) &&
            PosePacket.TryDecode(foreBytes,PosePacket.Size,session,45,out var unbraced) &&
            unbraced.Frame.Equals(plain), "release clears reused foregrip selection");
        Check(!new PoseFrame(1,2,plain.Head,plain.LeftHand,plain.RightHand,foregrip:1).IsValid,
            "reject unowned foregrip");
        Console.WriteLine("PASS alternate foregrip selection and invalid lease rejection");
        var bothHands = new PoseFrame(14,36,plain.Head,plain.LeftHand,plain.RightHand,
            leftGrip:new Grip(10,3),rightGrip:new Grip(11,4),leftReference:reference,rightReference:reference);
        var calibrated = new PosePacket(player,bothHands);
        var calibration = new byte[calibrated.Length];
        Check(calibration.Length == PosePacket.Size+56 && calibrated.Encode(calibration,session,45) &&
            PosePacket.TryDecode(calibration,calibration.Length,session,45,out var decodedCalibration) &&
            decodedCalibration.Frame.Equals(bothHands), "both grip references round trip");
        Check(!PosePacket.TryDecode(calibration,calibration.Length-28,session,45,out _), "missing grip reference");
        PosePacket.WriteFloat(calibration,PosePacket.Size,.26f);
        Check(!PosePacket.TryDecode(calibration,calibration.Length,session,45,out _), "oversized grip reference");
        Check(!new PoseFrame(1,2,plain.Head,plain.LeftHand,plain.RightHand,leftReference:reference).IsValid,
            "no controller offset without lease request");
        var full = new Holster[Holster.Count];
        for (int i=0; i<full.Length; i++) full[i] = new Holster(2,plain.Head);
        var largest = new PosePacket(player,new PoseFrame(15,37,plain.Head,plain.LeftHand,plain.RightHand,
            leftGrip:new Grip(10,3),rightGrip:new Grip(11,4),pockets:full,leftReference:reference,rightReference:reference));
        var maxPose = new byte[PosePacket.Maximum];
        Check(largest.Length == maxPose.Length && maxPose.Length <= 1200 &&
            largest.Encode(maxPose,session,45) && PosePacket.TryDecode(maxPose,maxPose.Length,session,45,out var maxDecoded) &&
            maxDecoded.Frame.RightReference.Equals(reference) && maxDecoded.Frame.LeftReference.Equals(reference) &&
            maxDecoded.Frame.Slot(Side.LastPocket).Capacity == 2, "full inventory with both grip references");
        var pulling = new PoseFrame(13,35,plain.Head,plain.LeftHand,plain.RightHand,
            rightGrip: new Grip(4,2), leftSqueeze:true);
        Check(new PosePacket(player,pulling).Encode(bytes,session,45) &&
            PosePacket.TryDecode(bytes,PosePacket.Size,session,45,out var action) &&
            action.Frame.Equals(pulling), "offhand grip round trip");
        bytes[323] |= 32;
        Check(!Valid(PosePacket.Size), "occupied hand cannot pull slide");
        Check(!new PosePacket(player, default).Encode(bytes, session, 45), "zero quaternion");
        Console.WriteLine("PASS 100000 frames, wire order, malformed packets and isolation");
    }

    static void Replay()
    {
        var track = new RemoteTrack();
        Check(track.Accept(Frame(uint.MaxValue, uint.MaxValue), 1), "initial");
        Check(track.Accept(Frame(0, 0), 2), "rollover");
        Check(!track.Accept(Frame(uint.MaxValue, 0), 3), "late");
        Check(!track.Accept(Frame(1, uint.MaxValue), 4), "time reversal");
        Check(!track.Accept(Frame(0x80000000, 1), 5), "half-range");
        Check(track.Expired(3002), "expiry");

        var random = new Random(17);
        var deliveries = new System.Collections.Generic.List<(long time, uint seq)>();
        for (uint i = 0; i < 3000; i++)
        {
            if (random.Next(100) < 5) continue;
            deliveries.Add((i * 33 + random.Next(150), i));
            if (i % 10 == 0) deliveries.Add((i * 33 + 200, i));
        }
        deliveries.Sort();
        for (int pass = 0; pass < 2; pass++)
        {
            track = new RemoteTrack();
            long last = -1;
            foreach (var delivery in deliveries)
            {
                bool accepted = track.Accept(Frame(delivery.seq, delivery.seq * 33), delivery.time);
                Check(accepted == (delivery.seq > last), "reordered packet");
                last = Math.Max(last, delivery.seq);
            }
            Check(track.Latest.Sequence == last, "final replay state");
        }
        Console.WriteLine("PASS sequence and clock wrap, loss, jitter, duplicate and reordered replay");
    }

    static void Loopback()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        PoseSession Join() => new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var a = Join();
        using var b = Join();
        using var c = Join();
        var peers = new[] { host, a, b, c };
        for (uint i = 0; i < 12; i++)
        {
            var pose = Frame(i, 33 * i);
            var mounts = new Holster[Holster.Count];
            for (int index = 0; index < mounts.Length; index++) mounts[index] = new Holster(3, pose.Head);
            foreach (var peer in peers) peer.Publish(peer == a ?
                new PoseFrame(i, 33*i, pose.Head, pose.LeftHand, pose.RightHand, leftGrip:new Grip(4,1), pockets: mounts,
                    rightSqueeze: true, leftReference:new TrackedPose(0,.06f,0,0,0,0,1)) : pose);
            Thread.Sleep(4);
            foreach (var peer in peers) peer.Pump(33 * i);
        }
        foreach (var peer in peers)
        {
            Check(peer.Tracks.Count == 3, "four participants");
            if (peer != a) Check(peer.Tracks[a.LocalId].Latest.Slot(Side.LastPocket).Capacity == 3 &&
                peer.Tracks[a.LocalId].Latest.LeftReference.Y == .06f && peer.Tracks[a.LocalId].Latest.RightSqueeze && !peer.Tracks[a.LocalId].Latest.LeftSqueeze,
                "full equipment pose survives four-player relay");
            foreach (var other in peers)
                if (peer != other) Check(peer.Tracks[other.LocalId].Latest.Sequence >= 8, "relay");
        }
        using var extra = Join();
        a.Publish(Frame(11, 363));
        using var wrongRoom = new PoseSession(id, 2, bind, host.LocalEndpoint);
        wrongRoom.Publish(Frame(13, 429));
        using var oldSession = new PoseSession(Guid.NewGuid(), 1, bind, host.LocalEndpoint);
        oldSession.Publish(Frame(13, 429));
        using var spoof = new UdpClient(bind);
        byte[] bytes = new byte[PosePacket.Size];
        new PosePacket(a.LocalId, Frame(999, 999)).Encode(bytes, id.ToByteArray(), 1);
        spoof.Send(bytes, bytes.Length, host.LocalEndpoint);
        Thread.Sleep(20);
        host.Pump(500);
        Check(host.Rejected >= 3 && host.Tracks.Count == 3 && host.Tracks[a.LocalId].Latest.Sequence == 11, "invalid senders");
        Check(!a.PublishHealth(host.LocalId, new HealthSnapshot(1, 0, Life.Out)), "guest cannot publish health");
        Check(!host.PublishHealth(a.LocalId, new HealthSnapshot(1, float.NaN)), "nonfinite health");
        Check(host.PublishHealth(a.LocalId, new HealthSnapshot(5, 70)), "host damage");
        host.PublishHealth(a.LocalId, new HealthSnapshot(4, 80));
        host.PublishHealth(a.LocalId, new HealthSnapshot(5, 60));
        var spoofHealth = new byte[HealthSnapshot.Size];
        new HealthSnapshot(6, 0, Life.Out).Encode(spoofHealth, id.ToByteArray(), 1, a.LocalId);
        spoof.Send(spoofHealth, spoofHealth.Length, a.LocalEndpoint);
        Thread.Sleep(20);
        a.Pump(600);
        b.Pump(600);
        Check(a.LocalHealth?.Health == 70 && a.Rejected >= 3 && !b.LocalHealth.HasValue &&
            b.HealthStates[a.LocalId].Health == 70,
            "health recipient, revision and host validation");
        Console.WriteLine("PASS host-only squad health and duplicate suppression");
        EnemyPackets(host, a, b, c, id, spoof);
        host.Pump(4000);
        Check(host.Tracks.Count == 0, "timeout cleanup");
        extra.Publish(Frame(14, 462));
        Thread.Sleep(20);
        host.Pump(4020);
        Check(host.Tracks.Count == 1 && host.Tracks.ContainsKey(extra.LocalId), "new connection");
        a.Publish(Frame(11, 363));
        Thread.Sleep(20);
        host.Pump(4040);
        Check(!host.Tracks.ContainsKey(a.LocalId), "replay after expiry");
        a.Publish(Frame(12, 396));
        Thread.Sleep(20);
        host.Pump(4060);
        Check(host.Tracks.ContainsKey(a.LocalId), "resume after network stall");
        Console.WriteLine("PASS four UDP sockets, host relay, capacity, sender checks and reconnect");
    }

    // Turns are packed, places are not.
    internal static bool Alike(TrackedPose a, TrackedPose b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z &&
        Math.Abs(a.Qx * b.Qx + a.Qy * b.Qy + a.Qz * b.Qz + a.Qw * b.Qw) > .99999f;

    static void EnemyPackets(PoseSession host, PoseSession a, PoseSession b, PoseSession c,
                             Guid session, UdpClient spoof)
    {
        var state = new EnemySnapshot
        {
            Id = 999, Body = 101, Weapon = 102, Sequence = uint.MaxValue, Shots = 9,
            WeaponPose = Frame(1, 0).Head, Muzzle = Frame(2, 0).Head, Hidden = 4, Severed = 3,
            Spare = 103, SparePose = Frame(3, 0).Head, Bot = 0x243
        };
        state.Outfit[7] = 27;
        for (int i = 0; i < state.Links.Length; i++) state.Links[i] = Frame((uint)i, 0).Head;
        Check(!a.PublishEnemy(state), "guest attempted enemy replication");
        Check(host.PublishEnemy(state), "initial enemy state");
        state.Sequence = 0;
        state.Shots++;
        state.Mustard = 30;
        state.HeadIntegrity = 21;
        state.Dead = true;
        state.Links[3] = Frame(100, 0).Head;
        Check(host.PublishEnemy(state), "moving enemy");
        host.PublishEnemy(state);
        state.Sequence++;
        state.Shots--;
        host.PublishEnemy(state);
        var buffer = new byte[EnemySnapshot.Size];
        state.Id++;
        Check(state.Encode(buffer, session.ToByteArray(), 1), "enemy encoding");
        spoof.Send(buffer, buffer.Length, a.LocalEndpoint);
        spoof.Send(buffer, buffer.Length, host.LocalEndpoint);
        var parsed = new EnemySnapshot();
        Check(!parsed.Decode(buffer, buffer.Length - 1, session.ToByteArray(), 1), "truncated enemy");
        Check(!parsed.Decode(buffer, buffer.Length, session.ToByteArray(), 2), "wrong enemy room");
        PosePacket.WriteFloat(buffer, 168, float.NaN);
        Check(!parsed.Decode(buffer, buffer.Length, session.ToByteArray(), 1), "invalid muzzle");
        Thread.Sleep(20);
        host.Pump(700);
        Check(host.Enemies.Count == 0, "host accepted foreign enemy");
        foreach (var guest in new[] { a, b, c })
        {
            guest.Pump(700);
            Check(guest.Enemies.Count == 1, "enemy count");
            var snapshot = guest.Enemies[999].Latest;
            Check(snapshot.Sequence == 0 && snapshot.Shots == 10 && snapshot.Links[3].X == 1 &&
                guest.Enemies[999].InitialShots == 9 && snapshot.Mustard == 30 && snapshot.HeadIntegrity == 21 &&
                snapshot.Dead && snapshot.Outfit[7] == 27 && snapshot.Severed == 3 && snapshot.Hidden == 4 &&
                snapshot.Weapon == 102 && snapshot.Spare == 103 && snapshot.BotNumber == 3 && snapshot.BotKind == 4 && snapshot.HurtSquad(1) && !snapshot.HurtSquad(0) && Alike(snapshot.SparePose, state.SparePose) &&
                Alike(snapshot.WeaponPose, state.WeaponPose) && snapshot.Muzzle.Equals(state.Muzzle),
                "enemy snapshot corruption or rollback");
            guest.Pump(3700);
            Check(guest.Enemies.Count == 0, "enemy expiry");
        }
        Console.WriteLine("PASS enemy broadcast, motion, shot ordering, spoof rejection and expiry");
        FarEnemies();
        OfficesCrowdPackets();
        CrowdPackets();
    }

    static void OfficesCrowdPackets()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var guest = new PoseSession(id, 1, bind, host.LocalEndpoint);
        guest.Publish(Frame(1, 1));
        Check(SpinWait.SpinUntil(() =>
        {
            host.Pump(1);
            return host.Tracks.Count == 1;
        }, 1000), "Offices crowd setup");

        // The shuffled Offices roster spans two publications even without loss.
        var actors = Enumerable.Range(1, 46).Select(i =>
        {
            var actor = new EnemySnapshot { Id = (ulong)i, Body = 101 };
            Array.Fill(actor.Links, new TrackedPose(i, 1.6f, 0, 0, 0, 0, 1));
            return actor;
        }).ToList();
        for (uint tick = 1; tick <= 2; tick++)
        {
            foreach (var actor in actors) actor.Sequence = tick;
            host.PublishEnemies(actors);
            Check(SpinWait.SpinUntil(() =>
            {
                guest.Pump(50 * tick);
                return guest.Enemies.Values.Count(e => e.Latest.Sequence == tick) == 32;
            }, 1000), "Offices crowd publication " + tick);
            if (tick == 1) Check(guest.Enemies.Count == 32, "partial first Offices roster");
            actors.Reverse();
        }
        Check(guest.Enemies.Count == actors.Count && actors.All(a => guest.Enemies.ContainsKey(a.Id)),
            "Offices rotation must retain earlier actors and fill every missing ID");
        Console.WriteLine("PASS Offices guest roster grows from 32 to 46 in two publications");
    }

    static void CrowdPackets()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var a = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var b = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var c = new PoseSession(id, 1, bind, host.LocalEndpoint);
        var peers = new[] { a, b, c };
        TrackedPose Point(float x) => new TrackedPose(x, 1.6f, 0, 0, 0, 0, 1);
        for (int i = 0; i < peers.Length; i++)
        {
            var p = Point(i * 120);
            peers[i].Publish(new PoseFrame(1, 1, p, p, p));
        }
        Thread.Sleep(20);
        host.Pump(1);
        Check(host.Tracks.Count == 3, "crowd setup");
        var crowd = Enumerable.Range(1, 241).Select(i =>
        {
            var actor = new EnemySnapshot { Id = (ulong)i, Body = 101 };
            Array.Fill(actor.Links, Point(i - 1));
            return actor;
        }).ToList();
        var shooter = crowd[74];
        for (int tick = 1; tick <= 12; tick++)
        {
            crowd.Reverse();
            foreach (var actor in crowd) actor.Sequence++;
            host.PublishEnemies(crowd);
            Thread.Sleep(20);
            for (int i = 0; i < peers.Length; i++)
            {
                var guest = peers[i];
                guest.Pump(50*tick);
                if (tick == 1) Check(guest.Enemies.Count == PoseSession.EnemyBudget(crowd.Count) &&
                    guest.Enemies.Count < crowd.Count, "bounded first crowd update");
                Check(guest.Enemies[(ulong)(1 + i*120)].Latest.Sequence == tick, "nearest actor updated for each guest");
                if (tick == 10) Check(guest.Enemies.Count == crowd.Count, "rotation reaches every actor");
            }
        }
        shooter.Shots++;
        shooter.Sequence++;
        Check(host.PublishEnemy(shooter), "send immediate distant shot");
        Thread.Sleep(20);
        foreach (var guest in peers)
        {
            guest.Pump(610);
            Check(guest.Enemies[shooter.Id].Latest.Shots == 1 && guest.Enemies[shooter.Id].ReceivedAt == 610,
                "shot bypasses rotation");
            guest.Pump(3610);
            Check(guest.Enemies.Count == 0, "large crowd expires");
        }
        Check(PoseSession.EnemyBudget(32) == 32 && PoseSession.EnemyBudget(40) == 32,
            "standard update budget");
        Console.WriteLine("PASS 241 enemies, three guest priorities, rotation, immediate gunfire and expiry");
    }

    static void Shots()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var guest = new PoseSession(id, 1, bind, host.LocalEndpoint);
        var frame = Frame(1, 50);
        guest.Publish(frame);
        int delivered = 0;
        host.ShotReceived += shot =>
        {
            Check(shot.Player == guest.LocalId && shot.Muzzle.Equals(frame.RightHand) &&
                shot.Weapon == 101 && shot.Round == 202 && shot.Modifiers.Roll == .75f &&
                shot.Modifiers[0] == 300 && shot.Modifiers[1] == 400 && shot.Modifiers[2] == 0 &&
                shot.Barrel == 1 && shot.Count == 9 && shot.Additional(7).Z == 1, "shot contents");
            delivered++;
        };
        Check(!host.RequestShot(101, 202, frame.RightHand, 50), "wrong role");
        Check(!guest.RequestShot(0, 202, frame.RightHand, 50), "missing weapon");
        Check(!guest.RequestShot(101, 202, frame.RightHand, 50, new ShotModifiers(float.NaN)), "invalid roll");
        var pattern = Enumerable.Repeat(new PelletDirection(0, 0, 1), 8).ToArray();
        Check(guest.RequestShot(101, 202, frame.RightHand, 50, new ShotModifiers(.75f, 300, 400), 1, pattern), "guest firing");
        pattern[7] = default; // retries retain the original shell
        guest.Pump(125); // Host deliberately delayed to force a retransmission.
        Thread.Sleep(25);
        host.Pump(130);
        Check(delivered == 1 && host.Rejected == 1, "shot retried exactly once");
        Thread.Sleep(25);
        guest.Pump(150);
        Check(guest.PendingShots == 0 && guest.AcknowledgedShots == 1, "shot acknowledgement");

        using var spoof = new UdpClient(bind);
        byte[] bytes = new byte[ShotRequest.Size];
        var request = new ShotRequest(guest.LocalId, 2, 155, 101, 202, frame.RightHand);
        request.Encode(bytes, id.ToByteArray(), 1);
        spoof.Send(bytes, bytes.Length, host.LocalEndpoint);
        Check(!ShotRequest.TryDecode(bytes, bytes.Length - 1, id.ToByteArray(), 1, out _), "shot length");
        Check(!ShotRequest.TryDecode(bytes, bytes.Length, id.ToByteArray(), 2, out _), "shot room");
        foreach (float bad in new[] { -0.1f, 1.01f, float.NaN, float.PositiveInfinity })
        {
            PosePacket.WriteFloat(bytes, 76, bad);
            Check(!ShotRequest.TryDecode(bytes, bytes.Length, id.ToByteArray(), 1, out _), "unbounded velocity roll");
        }
        PosePacket.WriteFloat(bytes, 76, 1f);
        PosePacket.Write(bytes, 92, 304);
        Check(!ShotRequest.TryDecode(bytes, bytes.Length, id.ToByteArray(), 1, out _), "hole in device chain");
        for (int i = 0; i < 3; i++) PosePacket.Write(bytes, 80 + 4*i, (uint)(301 + i));
        Check(ShotRequest.TryDecode(bytes, bytes.Length, id.ToByteArray(), 1, out var full) &&
            full.Modifiers[3] == 304 && full.Modifiers.Roll == 1, "four-device chain");
        PosePacket.WriteFloat(bytes, 48, float.PositiveInfinity);
        Check(!ShotRequest.TryDecode(bytes, bytes.Length, id.ToByteArray(), 1, out _), "nonfinite muzzle");
        Thread.Sleep(25);
        host.Pump(160);
        Check(delivered == 1 && host.Rejected == 2, "spoofed shooter");
        guest.RequestShot(101, 202, frame.RightHand, 180);
        guest.Pump(930);
        Check(guest.PendingShots == 0 && guest.Dropped == 1, "shot timeout");

        var pellets = Enumerable.Repeat(new PelletDirection(0, 0, 1), ShotRequest.MaxProjectiles - 1).ToArray();
        pellets[0] = new PelletDirection(.6f, 0, .8f);
        var shell = new ShotRequest(1, 2, 3, 4, 5, frame.RightHand, default, 1, pellets, 1024, uint.MaxValue, 0x1fffff);
        pellets[0] = default;
        var data = new byte[ShotRequest.Maximum];
        shell.Encode(data, id.ToByteArray(), 1);
        Check(shell.Valid && shell.Length == data.Length && data.Length <= 1200 &&
            ShotRequest.TryDecode(data, data.Length, id.ToByteArray(), 1, out var volley) &&
            volley.Generation == 0x1fffff && volley.Token == 1024 && volley.HealthRevision == uint.MaxValue &&
            volley.Additional(0).X == .6f && volley.Additional(1).Z == 1 && volley.Barrel == 1, "maximum shell");
        Check(!ShotRequest.TryDecode(data, data.Length - 12, id.ToByteArray(), 1, out _), "missing final pellet");
        PosePacket.Write(data,98,1025);
        Check(!ShotRequest.TryDecode(data,data.Length,id.ToByteArray(),1,out _),"unbounded weapon token");
        PosePacket.Write(data,98,1024);
        data[97] = 0;
        Check(!ShotRequest.TryDecode(data, ShotRequest.Size, id.ToByteArray(), 1, out _), "empty shell");
        data[97] = ShotRequest.MaxProjectiles;
        foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 0f, 2f })
        {
            PosePacket.WriteFloat(data, data.Length - 4, bad);
            Check(!ShotRequest.TryDecode(data, data.Length, id.ToByteArray(), 1, out _), "invalid final pellet");
        }
        Check(!new ShotRequest(1, 2, 3, 4, 5, frame.RightHand, default, 0,
            Enumerable.Repeat(new PelletDirection(0,0,1), ShotRequest.MaxProjectiles).ToArray()).Valid, "too many pellets");

        var window = new ShotWindow();
        ShotRequest Shot(uint sequence, uint time = 50) =>
            new ShotRequest(1, sequence, time, 101, 202, frame.RightHand);
        foreach (uint latest in new[] { 5u, 70000u, uint.MaxValue - 3 })
            foreach (int late in new[] { -40, 0, 180, 20000 })
                Check(new ShotRequest(1, 2, 3, 4, 5, frame.RightHand, aimed: 6, aimedAt: unchecked(latest - (uint)late)).AimedAt(latest) == unchecked(latest - (uint)late), "the moment of the aim");
        Check(window.Admit(Shot(uint.MaxValue - 1), frame, 1) &&
              window.Admit(Shot(0), frame, 2) && window.Admit(Shot(uint.MaxValue), frame, 3),
              "reordered rollover");
        Check(!window.Admit(Shot(uint.MaxValue), frame, 4), "replayed shot");
        Check(window.Admit(Shot(1), frame, 5) && !window.Admit(Shot(2), frame, 6), "burst limit");
        Check(!window.Admit(Shot(2), frame, 80) && window.Admit(Shot(3), frame, 80), "refill");
        Check(!window.Admit(Shot(4, 400), frame, 81) && !window.Admit(Shot(4), Frame(2, 900), 82),
              "stale and future timestamps");
        Console.WriteLine("PASS shotgun patterns, bounded shells, shot retry, acknowledgement, endpoint, rate, age and replay checks");
    }

    static void Healing()
    {
        var squad = new Squad();
        var owner = squad.Join(1,100);
        var teammate = squad.Join(2,150);
        teammate.Damage(50);
        owner.Damage(40);
        squad.Tick(0);
        uint before = teammate.State.Revision;
        foreach (float amount in new[] { -5f, float.NaN, float.PositiveInfinity, 0f }) teammate.Heal(amount);
        squad.Tick(1);
        Check(teammate.State.Revision == before && teammate.Health == 100, "invalid heals ignored");
        teammate.Heal(12.5f);
        squad.Tick(2);
        Check(teammate.State.Revision > before && teammate.State.Health == 112.5f &&
            owner.State.Health == 60, "healing updates only its recipient");
        teammate.Heal(100);
        Check(teammate.Health == 150, "heal capped by recipient maximum");
        squad.Leave(1);
        owner.Heal(40);
        Check(owner.Health == 60, "no healing offline");
        squad.Join(1,100);
        teammate.Damage(150);
        teammate.Heal(150);
        squad.Tick(3);
        Check(teammate.Phase == Life.Down && teammate.Health == 0, "heal cannot bypass revive");
        squad.Tick(3 + 60000);
        teammate.Heal(150);
        Check(teammate.Phase == Life.Down && teammate.Health == 0, "still needs a revive after a minute");
        owner.Damage(60);
        squad.Tick(4 + 60000);
        owner.Heal(100);
        Check(owner.Phase == Life.Wiped && owner.Health == 0, "heal cannot undo squad wipe");
        Console.WriteLine("PASS healing recipient, health revision, maximum, disconnection and incapacitation");
    }

    static void Revives()
    {
        var squad = new Squad();
        var host = squad.Join(1, 100);
        var guest = squad.Join(2, 150);
        var h = new TrackedPose(0, 1.7f, 0, 0, 0, 0, 1);
        var hand = new TrackedPose(0, 1.38f, 0, 0, 0, 0, 1);
        var idle = new PoseFrame(1, 1, h, hand, hand);
        var pose = idle;
        guest.Body = new[] { hand };
        void Step(long now)
        {
            squad.Track(1, pose, now);
            squad.Track(2, pose, now);
            squad.Tick(now);
        }
        uint scan = squad.StandingMember(2).InteractionRevision;
        guest.Damage(float.NaN);
        Check(guest.Health == 150, "ignore invalid damage");
        guest.Damage(200);
        Step(0);
        pose = idle.GrabBody(2,Side.Right);
        for (int i = 100; i <= 5000; i += 100) Step(i);
        Check(guest.Phase == Life.Down && guest.State.Progress == 0,"holding alone does not wake anybody");
        var holds = squad.Holders(2,5000).ToArray();
        Check(holds.Length == 1 && holds[0].By == 1 && holds[0].Side == Side.Right &&
            squad.CanHold(1,holds[0].Hand,guest.Body,null) && squad.CanHold(1,holds[0].Hand,guest.Body,(_,_) => true) &&
            !squad.CanHold(1,holds[0].Hand,guest.Body,(_,_) => false),"one hand holds, not through a wall");
        pose = idle.GrabBody(2,PoseFrame.BothHands,true);
        Step(5050);
        Check(squad.Holders(2,5050).Select(o => o.Side).SequenceEqual(new[] { Side.Left, Side.Right }) && pose.Rescues(Side.Left) && pose.Rescues(Side.Right),"both hands hold");
        Check(!new PoseFrame(1,1,h,hand,hand,rightGrip:new Grip(7,1)).GrabBody(2,PoseFrame.BothHands).IsValid && !idle.GrabBody(2,(Side)4).IsValid &&
            !idle.GrabBody(2,Side.Left).Rescues(Side.Right) && !idle.Rescues(Side.Left),"an occupied second hand cannot hold");
        var twoPacket = new PosePacket(1,pose);
        var twoBytes = new byte[twoPacket.Length];
        var twoKey = Guid.NewGuid().ToByteArray();
        Check(twoPacket.Encode(twoBytes,twoKey,7) && PosePacket.TryDecode(twoBytes,twoBytes.Length,twoKey,7,out var two) &&
            two.Frame.RescueHand == PoseFrame.BothHands && two.Frame.Strong && two.Frame.Patient == 2,"both hands on the wire");
        pose = idle.GrabBody(2,Side.Right);
        Check(!squad.Holders(2,5400).Any() && !squad.Holders(1,5000).Any(),"a stale hand lets go");
        var sessionKey = Guid.NewGuid().ToByteArray();
        for (byte button=1;button<=2;button++)
        {
            bool left = button == 1;
            var grip = new Grip(10,5,80);
            var capFrame = new PoseFrame(7,1,h,hand,hand,leftGrip:left ? default : grip,rightGrip:left ? grip : default,
                leftSqueeze:left,rightSqueeze:!left,capButton:button);
            var capPacket = new PosePacket(1,capFrame);
            var bytes = new byte[capPacket.Length];
            Check(capPacket.Encode(bytes,sessionKey,7) && PosePacket.TryDecode(bytes,bytes.Length,sessionKey,7,out var result) &&
                result.Frame.CapButton == button && result.Frame.RescueHand == Side.None &&
                (left ? result.Frame.RightGrip : result.Frame.LeftGrip).Trigger == 80,"cap controls preserve trigger and rescue fields");
            bytes[325] = 12;
            Check(!PosePacket.TryDecode(bytes,bytes.Length,sessionKey,7,out _),"invalid cap direction");
        }
        Check(!new PoseFrame(1,1,h,hand,hand,capButton:1).IsValid &&
            !new PoseFrame(1,1,h,hand,hand,leftGrip:new Grip(1,1),capButton:2).IsValid,"cap requires two hands");
        var grabPacket = new PosePacket(1,pose.WithMovement(68));
        var grabBytes = new byte[grabPacket.Length];
        Check(grabPacket.Encode(grabBytes,sessionKey,7) &&
            PosePacket.TryDecode(grabBytes,grabBytes.Length,sessionKey,7,out var grab) &&
            grab.Frame.Movement == 68 && grab.Frame.Patient == 2 && grab.Frame.RescueHand == Side.Right,"body and hand identity on wire");
        Check(!PosePacket.TryDecode(grabBytes,grabBytes.Length-1,sessionKey,7,out _),"truncated grab");
        grabBytes[PosePacket.Size] = 1;
        Check(!PosePacket.TryDecode(grabBytes,grabBytes.Length,sessionKey,7,out _),"self revive rejected");
        Check(!new PoseFrame(1,1,h,hand,hand,rightGrip:new Grip(7,1)).GrabBody(2,Side.Right).IsValid,
            "occupied hand cannot grab body");
        foreach (float bad in new[] { 0f, -5f, float.NaN }) Check(!squad.Wake(2,1,bad),"a blow without damage");
        HelpInTime();
        Check(!squad.Wake(1,2,50) && !squad.Wake(2,2,50) && !squad.Wake(2,9,50),"only somebody standing wakes somebody down");
        Check(!squad.Wake(2,1,900),"one blow is never enough");
        Step(5500);
        Check(guest.State.Progress == 2500 && guest.State.IsValid && guest.State.Remaining == Squad.DownMarker,"blows count without a countdown");
        Check(!squad.Wake(2,1,14.9f),"not quite");
        Step(5600);
        Check(guest.State.Progress == 3990 && guest.Phase == Life.Down,"blows add up");
        Check(squad.Wake(2,1,1) && !squad.Wake(2,1,40),"woken once");
        Step(8600);
        Check(guest.Health == 1 && guest.Phase == Life.Standing && guest.State.Progress == 0, "one HP after revive");
        Check(squad.StandingMember(2).InteractionRevision != scan, "revival cannot resume the previous checkout");
        guest.Damage(100);
        Step(11000);
        Check(guest.State.Progress == 0,"a new fall starts from nothing");
        squad.Leave(2);
        squad.Tick(70999);
        Check(guest.State.Remaining == Squad.DownMarker, "disconnect preserves the downed state");
        Check(squad.Join(2, 150) == guest, "same stream preserves life");
        Step(71000);
        Check(guest.Phase == Life.Down && !squad.Wiped, "still revivable on reconnect");
        host.Damage(100);
        squad.Tick(71050, awaitingPeers: true);
        Check(!squad.Wiped && host.Phase == Life.Down, "wait for first guest poses after load");
        Step(71100);
        Check(squad.Wiped && host.Phase == Life.Wiped && guest.Phase == Life.Wiped, "wipe");
        squad.Join(3, 100);
        Step(71200);
        squad.AdvanceStage(1);
        Check(squad.Wiped && guest.Phase == Life.Wiped, "wipe is terminal");

        var travel = new Squad();
        var survivor = travel.Join(1, 100);
        var eliminated = travel.Join(2, 200);
        var injured = travel.Join(3, 100);
        uint pendingScan = travel.StandingMember(1).InteractionRevision;
        survivor.Damage(23);
        Check(travel.StandingMember(1).InteractionRevision == pendingScan, "nonlethal damage preserves checkout");
        travel.Leave(1);
        Check(travel.StandingMember(1) == null, "disconnected buyer cannot start checkout");
        Check(travel.Join(1,100).InteractionRevision != pendingScan, "reconnecting cancels the pending scan");
        Console.WriteLine("PASS checkout interruption across revival and reconnect, ordinary damage preserves scan");
        eliminated.Retire();
        travel.Tick(100);
        travel.Tick(100 + 60000);
        injured.Damage(100);
        travel.Tick(60200);
        travel.AdvanceStage(0);
        Check(eliminated.Phase == Life.Out && injured.Phase == Life.Down, "first entry preserves life");
        uint previous = injured.State.Revision;
        travel.AdvanceStage(1);
        Check(survivor.Health == 77 && Math.Abs(eliminated.State.Health - 60) < .001 &&
            Math.Abs(injured.State.Health - 30) < .001 && injured.State.Revision > previous &&
            injured.State.Phase == Life.Standing && eliminated.State.Phase == Life.Standing &&
            injured.State.Remaining == 0 && injured.State.Progress == 0, "next floor restores incapacitated teammates");
        injured.Damage(100);
        travel.AdvanceStage(1);
        travel.Tick(70000);
        Check(injured.State.Remaining == Squad.DownMarker, "still down and no repeated recovery");
        travel.Leave(1);
        eliminated.Damage(200);
        travel.AdvanceStage(2);
        travel.Tick(70001);
        Check(travel.Wiped, "disconnected survivor cannot avert wipe");
        Check(!new HealthSnapshot(1, 0).IsValid && !new HealthSnapshot(1, 1, Life.Out).IsValid &&
            !new HealthSnapshot(1, 0, Life.Down, 60001).IsValid &&
            !new HealthSnapshot(1, 0, Life.Down, 1, Squad.WakeFull).IsValid, "invalid states");
        var four = new Squad();
        var patient = four.Join(1, 100);
        var first = four.Join(2, 100);
        four.Join(3, 100);
        four.Join(4, 100);
        patient.Damage(100);
        patient.Body = new[] { hand };
        pose = idle.GrabBody(1,Side.Left);
        void FourStep(int t)
        {
            for (ulong id = 1; id <= 4; id++) four.Track(id, pose, t);
            four.Tick(t);
        }
        FourStep(100);
        Check(four.Holders(1,100).Count() == 3,"three people carry one");
        first.Damage(100);
        FourStep(200);
        Check(four.Holders(1,200).Select(h => h.By).SequenceEqual(new ulong[] {3,4}),"a downed helper lets go");
        Check(!four.Wake(1,2,20) && !four.Wake(1,3,20) && four.Wake(1,4,20),"blows from several people add up");
        Console.WriteLine("PASS waking by blows, carrying, stale contact, unlimited revive time, reconnect and wipe");
    }

    static void Pings()
    {
        var tap = new DoubleTap();
        Check(!tap.Update(true, true, 0) && !tap.Update(true, true, 150) &&
            !tap.Update(false, true, 180) && tap.Update(true, true, 300), "double tap");
        Check(!tap.Update(false, true, 350) && !tap.Update(true, true, 400) &&
            !tap.Update(false, false, 410) && !tap.Update(true, true, 590) &&
            !tap.Update(false, true, 600) && !tap.Update(true, true, 1100), "occupied hand and slow tap");

        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var one = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var two = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var spoof = new UdpClient(bind);
        var frame = Frame(1, 100);
        one.Publish(frame);
        two.Publish(frame);
        Thread.Sleep(20);
        host.Pump(100);
        host.Publish(frame);
        one.Publish(Frame(2, 110));
        Thread.Sleep(20);
        host.Pump(110);
        Check(!one.Ping(PingKind.Location, 100, 1, 1, 110) &&
            !one.Ping(PingKind.Location, float.NaN, 1, 1, 110), "ping range and finite values");
        Check(one.Ping(PingKind.Danger, 1, 2, 3, 120) &&
            !one.Ping(PingKind.Location, 0, 0, 0, 121), "ping cooldown");
        Check(one.Pings.Count == 0, "guest waits for echo");
        one.Pump(250);
        var bytes = new byte[WorldPing.Size];
        var fake = new WorldPing(one.LocalId, 99, 120, 1, 1, 1, PingKind.Location);
        fake.Encode(bytes, id.ToByteArray(), 1);
        spoof.Send(bytes, bytes.Length, host.LocalEndpoint);
        spoof.Send(bytes, bytes.Length, two.LocalEndpoint);
        Check(!WorldPing.TryDecode(bytes, bytes.Length - 1, id.ToByteArray(), 1, out _), "short ping");
        PosePacket.Write(bytes, 52, 42);
        Check(!WorldPing.TryDecode(bytes, bytes.Length, id.ToByteArray(), 1, out _), "unknown kind");
        Thread.Sleep(20);
        host.Pump(260);
        Check(host.Pings.Count == 1 && host.Rejected >= 2, "retry and endpoint checks");
        Check(host.Ping(PingKind.Location, -1, 2, -3, 260), "host location");
        Thread.Sleep(20);
        one.Pump(275);
        two.Pump(275);
        foreach (var peer in new[] { host, one, two })
            Check(peer.Pings.Count == 2 && peer.Pings[one.LocalId].Ping.Sequence == 1 &&
                peer.Pings[one.LocalId].Ping.Kind == PingKind.Danger &&
                peer.Pings[host.LocalId].Ping.Z == -3, "host echo and relay");
        host.Pump(410);
        Thread.Sleep(20);
        two.Pump(440);
        Check(two.Pings[one.LocalId].ReceivedAt == 275, "duplicates cannot extend lifetime");
        host.AllowPing = _ => false;
        Check(!host.Ping(PingKind.Location, 1, 1, 1, 1200), "inactive host");
        one.Publish(Frame(3, 1200));
        Check(one.Ping(PingKind.Location, 2, 1, 2, 1200), "guest request");
        Thread.Sleep(20);
        host.Pump(1200);
        Check(host.Pings[one.LocalId].Ping.Sequence == 1, "inactive guest blocked");
        host.AllowPing = _ => true;
        one.Pump(1350);
        Thread.Sleep(20);
        host.Pump(1350);
        Check(host.Pings[one.LocalId].Ping.Sequence == 2 &&
            host.Pings[one.LocalId].Ping.Kind == PingKind.Location, "retry replaces previous ping");
        host.Pump(4500);
        Check(host.Pings.Count == 1 && host.Pings.ContainsKey(host.LocalId), "disconnected marker cleanup");
        host.Pump(6260);
        Check(host.Pings.Count == 0, "ping expiration");
        Console.WriteLine("PASS ping gesture, admission, relay, cooldown, spoof rejection, disconnect and expiry");
    }

    static void Voice()
    {
        var encoder = new VoiceEncoder();
        var stream = new VoiceStream();
        var samples = new float[VoicePacket.Samples];
        var frames = new byte[10][];
        for (int f = 0; f < frames.Length; f++)
        {
            for (int i = 0; i < samples.Length; i++)
                samples[i] = .2f * (float)Math.Sin(2 * Math.PI * 500 * i / VoicePacket.Rate);
            frames[f] = (byte[])encoder.Encode(samples).Clone();
        }
        foreach (int i in new[] { 1, 0, 2, 4, 5, 6, 7, 8, 9 })
            stream.Insert(unchecked(uint.MaxValue + (uint)i), frames[i], 0, 0);
        stream.Update(59);
        stream.Read(samples);
        Check(Array.TrueForAll(samples, x => x == 0), "voice prebuffer");
        stream.Update(240);
        Check(stream.Invalid == 0 && stream.Decoded == 9 && stream.Concealed == 1, "Opus loss and reorder");
        var pcm = new float[VoicePacket.Samples * 10];
        stream.Read(pcm);
        int crossings = 0;
        for (int i = 1; i < pcm.Length; i++) if (pcm[i-1] <= 0 && pcm[i] > 0) crossings++;
        Check(crossings > 75 && crossings < 130 && Array.Exists(pcm, x => x > .05f), "Opus tone round trip");
        stream.Read(samples);
        Check(Array.TrueForAll(samples, x => x == 0), "voice underrun");
        stream.Reset();
        var malformed = new byte[VoicePacket.Payload];
        malformed[0] = 3; // Code 3 requires a nonzero Opus frame count.
        stream.Insert(1, malformed, 0, 300);
        stream.Update(360);
        stream.Read(samples);
        Check(stream.Invalid == 1 && Array.TrueForAll(samples, x => x == 0), "malformed voice is silent");
        stream.Insert(2, frames[1], 0, 380);
        stream.Update(380);
        Check(stream.Decoded == 10, "decoder recovers after malformed frame");
        var window = new VoiceWindow();
        for (uint i = 0; i < 8; i++) Check(window.Accept(i, 0), "voice burst");
        Check(!window.Accept(8, 0) && window.Accept(8, 20) && !window.Accept(8, 40), "voice rate and replay");

        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var a = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var b = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var c = new PoseSession(id, 1, bind, host.LocalEndpoint);
        PoseFrame At(float x, uint sequence)
        {
            var pose = new TrackedPose(x, 1, 0, 0, 0, 0, 1);
            return new PoseFrame(sequence, sequence * 20, pose, pose, pose);
        }
        int near = 0, far = 0, self = 0, local = 0;
        a.VoiceReceived += (_,_,_,_,_) => self++;
        host.VoiceReceived += (_,_,_,_,_) => local++;
        b.VoiceReceived += (player,seq,data,offset,_) =>
        {
            Check(player == a.LocalId && seq == 0 && data[offset] == frames[0][0], "voice content");
            near++;
        };
        c.VoiceReceived += (_,_,_,_,_) => far++;
        for (uint i = 1; i <= 3; i++)
        {
            host.Publish(At(40, i)); a.Publish(At(0, i)); b.Publish(At(19, i)); c.Publish(At(300, i));
            Thread.Sleep(12);
            host.Pump(i * 20);
        }
        using var spoof = new UdpClient(bind);
        var bytes = new byte[VoicePacket.Size];
        VoicePacket.Encode(bytes, id.ToByteArray(), 1, a.LocalId, 22, 70, frames[0]);
        spoof.Send(bytes, bytes.Length, host.LocalEndpoint);
        spoof.Send(bytes, bytes.Length, b.LocalEndpoint);
        Check(a.SendVoice(frames[0], 70) && !a.SendVoice(new byte[1], 70), "voice payload size");
        Thread.Sleep(20);
        host.Pump(75);
        Thread.Sleep(20);
        a.Pump(80); b.Pump(80); c.Pump(80);
        Check(near == 1 && self == 0 && local == 1 && far == 1 && host.Rejected > 0 &&
            b.Rejected > 0, "voice routing and spoofing");
        // Speech through the loop, as Unity plays it: a frame every 14 ms, one long stall.
        foreach (float muffle in new[] { 0f, .5f, 1f })
        {
            var speech = new VoiceStream();
            var player = new VoicePlayer();
            var encode = new VoiceEncoder();
            var heard = new System.Collections.Generic.List<float>();
            long sent = 0;
            int at = 0;
            for (long now = 0; now < 6000; now += now == 2002 ? 150 : 14)
            {
                for (; sent * 20 <= now && now < 4000; sent++)
                {
                    for (int i = 0; i < samples.Length; i++)
                        samples[i] = .2f * (float)Math.Sin(2 * Math.PI * 2500 * (sent * 320 + i) / VoicePacket.Rate);
                    speech.Insert((uint)sent, encode.Encode(samples), 0, now);
                }
                speech.Update(now);
                player.Fill(speech, at % VoicePlayer.Length, muffle);
                for (int target = (int)((now + 14) * 16); at < target; at++) heard.Add(player.Sound[at % VoicePlayer.Length]);
            }
            float Peak(int from, int to) { float most = 0; for (int i = from; i < to; i++) most = Math.Max(most, Math.Abs(heard[i])); return most; }
            int gaps = 0;
            for (int from = 300 * 16; from < 3900 * 16; from += 160) if (Peak(from, from + 160) < Peak(0, heard.Count) * .3f) gaps++;
            float loud = Peak(500 * 16, 1900 * 16);
            Check(gaps <= 20, "speech without holes " + gaps);
            Check(Peak(4300 * 16, heard.Count) == 0, "speech does not repeat");
            Check(muffle == 0 ? loud > .15f : muffle == 1 ? loud < .03f && loud > .001f : loud < .14f && loud > .03f, "muffled speech " + loud);
        }
        float before = 1;
        for (float m = 0; m < 800; m += .5f)
        {
            float loud = VoicePacket.Loudness(m);
            Check(loud <= before && loud > 0 && before - loud < .05f, "voice fades evenly");
            before = loud;
        }
        Check(VoicePacket.Loudness(1) == 1 && VoicePacket.Loudness(25) * VoiceStream.Boost * VoiceStream.Mixed > .6f && VoicePacket.Loudness(100) * VoiceStream.Boost * VoiceStream.Mixed > .1f && Math.Abs(before * VoiceStream.Boost * VoiceStream.Mixed - .01f) < .0001f, "voice stays faint across the map");
        Console.WriteLine("PASS Opus, loss concealment, jitter, replay, proximity and guest-to-guest voice");
    }

    static void Handoff()
    {
        var head = new TrackedPose(0, 1.5f, 0, 0, 0, 0, 1);
        var point = new TrackedPose(0, 1, .4f, 0, 0, 0, 1);
        var swap = new ReloadLatch();
        var primary = new Grip(10,1);
        var spare = new Grip(20,2);
        var press = spare.WithTrigger(255);
        Check(!swap.Pressed(primary,press,10,1,0) && !swap.Pressed(primary,spare,10,1,0) &&
            swap.Pressed(primary,press,10,1,50) && !swap.Pressed(primary,press,10,1,55),
            "one reload per released offhand press");
        swap.Pressed(primary,spare,10,1,0);
        Check(!swap.Pressed(primary,new Grip(20,3,255),10,1,10), "new magazine lease must rearm");
        swap.Pressed(primary,spare,10,1,0);
        Check(!swap.Pressed(primary,press,10,1,151) && !swap.Pressed(primary,press,10,1,0),
            "stale tracking disarms reload");
        swap.Pressed(primary,spare,10,1,0);
        Check(!swap.Pressed(primary.WithTrigger(255),press,10,1,10) && !swap.Pressed(primary,press,10,1,10),
            "firing hand blocks reload until next press");
        var remove = new DetachLatch();
        bool Pull(int t, byte support = 255, byte main = 0, int part = 1, uint epoch = 1) =>
            remove.Read(epoch,part,main,support,t,t);
        for (int i=0; i<=600; i+=100) Check(!Pull(i),"held on initial contact");
        Check(!Pull(650,0) && !Pull(700) && !Pull(800) && !Pull(900) && !Pull(1000) &&
            !Pull(1100) && !Pull(1199) && Pull(1200) && !Pull(1201),"one removal after sustained press");
        foreach (int kind in new[] {0,1,2,3})
        {
            remove = default;
            Pull(0,0);
            for (int t=50; t<=450; t+=100) Check(!Pull(t),"short squeeze");
            Check(!(kind == 0 ? Pull(550,main:20) : kind == 1 ? Pull(550,part:2) :
                kind == 2 ? Pull(550,epoch:2) : Pull(601)),"main trigger, mount, epoch or stale sample cancels");
        }
        Console.WriteLine("PASS mounted grip release, dwell, single removal and cancellation");
        var latch = new TriggerLatch();
        Check(latch.Read(255, 0) == 0 && latch.Read(0, 0) == 0 && latch.Read(128, 10) > .5f,
            "release trigger before trigger use");
        Check(latch.Read(255, 151) == 0 && latch.Read(255, 0) == 0, "stale trigger resets latch");
        Check(!new Grip(0, 0, 1).Valid && default(Grip).WithTrigger(255).Trigger == 0,
            "empty grip cannot pull trigger");
        var lease = new ItemLease(8);
        var tracks = new System.Collections.Generic.Dictionary<ulong, RemoteTrack>();
        PoseFrame Want(uint seq, uint epoch, float offset)
        {
            var hand = new TrackedPose(offset, 1, .4f, 0, 0, 0, 1);
            return new PoseFrame(seq, seq * 33, head, head, hand, rightGrip: new Grip(8, epoch, 193));
        }
        foreach (ulong player in new ulong[] { 4, 2, 3 })
        {
            tracks[player] = new RemoteTrack();
            tracks[player].Accept(Want(1, 1, player == 3 ? .31f : .1f), 10);
        }
        void Tick(long t, bool clear = true) => lease.Resolve(tracks, t, point, _ => true, (_,_) => clear);
        Tick(11, false);
        Check(lease.Owner == 0, "wall blocks grab");
        Tick(12);
        Check(lease.Owner == 2 && lease.Hand == Side.Right, "one winner for simultaneous grab");
        tracks[4].Accept(Want(2, 1, 0), 30);
        Tick(31);
        Check(lease.Owner == 2, "closer player cannot steal");
        tracks[2].Accept(new PoseFrame(2, 66, head, point, head), 40);
        Tick(41);
        Tick(42);
        Check(lease.Owner == 0 && lease.Epoch == 2, "stale claim after release");
        tracks[4].Accept(Want(3, 2, 0), 50);
        Tick(51);
        Check(lease.Owner == 4, "new owner");
        Tick(401);
        Check(lease.Owner == 0 && lease.Epoch == 3, "tracking loss releases item");
        tracks[2].Accept(Want(3, 3, .31f), 402);
        Tick(403);
        Check(lease.Owner == 0, "out of reach");
        lease.HostGrab(1, Side.Left);
        lease.Release();
        Check(lease.Epoch == 4, "native pickup and drop");

        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(room, 1, bind);
        using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint);
        var request = Want(4, 4, .15f);
        guest.Publish(request);
        Thread.Sleep(20);
        host.Pump(132);
        Check(host.Tracks[guest.LocalId].Latest.Equals(request), "grip round trip");
        var stock = new ItemState(8, 22, 4, 9, guest.LocalId, Side.Right, point,stock:new ItemState.Offer(77,2,1000));
        var offer = new byte[ItemState.MaxSize];
        int offerSize = stock.Encode(offer,room.ToByteArray(),1);
        Check(stock.Valid && ItemState.Decode(offer,offerSize,room.ToByteArray(),1,out var shelf) &&
            shelf.Stock.Product == 77 && shelf.Stock.Price == 1000 && shelf.Stock.Quantity == 2 &&
            !ItemState.Decode(offer,offerSize-1,room.ToByteArray(),1,out _), "store offer round trip");
        var sold = new ItemState(8, 22, 4, 9, guest.LocalId, Side.RightHip, point,stock:new ItemState.Offer(77,2,0,true));
        offerSize = sold.Encode(offer,room.ToByteArray(),1);
        Check(sold.Valid && ItemState.Decode(offer,offerSize,room.ToByteArray(),1,out shelf) && shelf.Stock.Sold &&
            !shelf.Stock.ForSale && shelf.Stock.Product == 77 && shelf.Stock.Quantity == 2, "sold box round trip");
        foreach (int at in new[] { ItemState.Size, ItemState.Size+4, ItemState.Size+8 })
        {
            stock.Encode(offer,room.ToByteArray(),1);
            PosePacket.Write(offer,at,at == ItemState.Size ? 0 : uint.MaxValue);
            Check(!ItemState.Decode(offer,offerSize,room.ToByteArray(),1,out _), "invalid store offer");
        }
        foreach (byte bits in new byte[] { 0,1,2,3,6,7 })
        {
            var grenade = new ItemState(8,22,4,9,guest.LocalId,Side.Right,point,grenade:bits);
            int grenadeSize = grenade.Encode(offer,room.ToByteArray(),1);
            Check(grenade.Valid && ItemState.Decode(offer,grenadeSize,room.ToByteArray(),1,out var copyPin) &&
                copyPin.Grenade == bits && copyPin.Chamber == ChamberState.None,"grenade safety and lever snapshot");
        }
        foreach (var (bits,progress) in new (byte,byte)[] { (8,0),(8,117),(8,254),(9,255),(11,255) })
        {
            var cap = new ItemState(8,22,4,9,guest.LocalId,Side.Right,point,grenade:bits,capProgress:progress);
            int capSize = cap.Encode(offer,room.ToByteArray(),1);
            Check(cap.Valid && ItemState.Decode(offer,capSize,room.ToByteArray(),1,out var capCopy) &&
                capCopy.Grenade == bits && capCopy.CapProgress == progress && capCopy.Bolt == 0,"threaded cap snapshot");
        }
        foreach (var (bits,progress) in new (byte,byte)[] { (8,255),(9,0),(11,254),(10,255),(1,17),(0,1) })
            Check(!new ItemState(8,22,4,9,guest.LocalId,Side.Right,point,grenade:bits,capProgress:progress).Valid,"invalid cap progress");
        foreach (byte bits in new byte[] { 4,5,10,12,16 })
            Check(!new ItemState(8,22,4,9,guest.LocalId,Side.Right,point,grenade:bits).Valid,"invalid grenade sequence");
        Check(!new ItemState(8,22,4,9,guest.LocalId,Side.Right,point,ChamberState.Live,0,point,grenade:2).Valid,
            "mixed grenade and gun snapshot");
        var state = new ItemState(8, 22, 4, 9, guest.LocalId, Side.Right, point);
        var gun = new ItemState(8, 22, 4, 10, guest.LocalId, Side.Right, point, ChamberState.Spent, 1, point);
        var loaded = new ItemState(8, 22, 4, 10, guest.LocalId, Side.Right, point,
            ChamberState.Live, 0, point, 11, 7, point, insertedId: 17, bolt: 204);
        var localRound = new TrackedPose(.02f,.01f,0,0,0,0,1);
        var spentCase = new ItemState.Cartridge(101,localRound,true,true);
        var liveRound = new ItemState.Cartridge(102,localRound,false,false);
        var rounds = Enumerable.Repeat(liveRound, ItemState.DisplayLimit(ItemState.MaxParts)).ToArray();
        rounds[0] = spentCase;
        var fullGun = new ItemState(8,22,4,10,guest.LocalId,Side.Right,point,ChamberState.Spent,1,point,
            11,(uint)rounds.Length-1,point,Enumerable.Repeat(new ItemState.Part(50,localRound),ItemState.MaxParts).ToArray(),
            bolt:200,displays:rounds);
        var data = new byte[ItemState.MaxSize];
        int length = fullGun.Encode(data,room.ToByteArray(),1);
        Check(fullGun.Valid && length <= 1200 && length + ItemState.CartridgeSize > 1200 &&
            ItemState.Decode(data,length,room.ToByteArray(),1,out var loadedGun) &&
            loadedGun.Bolt == 200 && loadedGun.Displays.SequenceEqual(rounds), "visible ammunition and maximum fittings");
        Check(!ItemState.Decode(data,length-1,room.ToByteArray(),1,out _), "incomplete cartridge");
        data[length-1] = 4;
        Check(!ItemState.Decode(data,length,room.ToByteArray(),1,out _), "invalid cartridge flags");
        data[length-1] = 3;
        Check(!ItemState.Decode(data,length,room.ToByteArray(),1,out _), "second chamber");
        data[length-1] = 0;
        PosePacket.WriteFloat(data,length-ItemState.CartridgeSize+4,float.NaN);
        Check(!ItemState.Decode(data,length,room.ToByteArray(),1,out _), "invalid cartridge position");
        Check(!new ItemState(8,22,4,10,0,Side.None,point,ChamberState.Live,1,point,
            displays:new[]{spentCase}).Valid, "spent case in live chamber");
        Check(!new ItemState(8,22,4,10,0,Side.None,point,ChamberState.Empty,0,point,11,0,point,
            displays:new[]{liveRound}).Valid, "visible rounds in empty magazine");
        Check(new ItemState(8,22,4,10,0,Side.None,point,displays:new[]{liveRound}).Valid, "loose magazine");
        var wire = new byte[ItemState.Size];
        loaded.Encode(wire, room.ToByteArray(), 1);
        Check(ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out var inserted) &&
            inserted.Equals(loaded), "inserted magazine, bolt and round count");
        state.Encode(wire, room.ToByteArray(), 1);
        wire[87] = 255;
        Check(!ItemState.Decode(wire,wire.Length,room.ToByteArray(),1,out _), "loose item cannot cycle");
        loaded.Encode(wire, room.ToByteArray(), 1);
        PosePacket.Write(wire, 156, 8);
        Check(!ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out _), "cannot retire gun itself");
        loaded.Encode(wire, room.ToByteArray(), 1);
        PosePacket.Write(wire, 120, 0);
        Check(!ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out _), "missing magazine reference");
        loaded.Encode(wire, room.ToByteArray(), 1);
        PosePacket.WriteFloat(wire, 128, float.NaN);
        Check(!ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out _), "invalid magazine position");
        gun.Encode(wire, room.ToByteArray(), 1);
        Check(ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out var restored) &&
            restored.Equals(gun), "firearm snapshot");
        PosePacket.Write(wire, 84, 5);
        Check(!ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out _), "invalid chamber");
        gun.Encode(wire, room.ToByteArray(), 1);
        PosePacket.WriteFloat(wire, 92, 4);
        Check(!ItemState.Decode(wire, wire.Length, room.ToByteArray(), 1, out _), "detached muzzle");
        int received = 0;
        guest.ItemReceived += (s, _) => { Check(s.Equals(state), "item snapshot"); received++; };
        Check(!guest.PublishItem(state) && host.PublishItem(state), "host item authority");
        using var spoof = new UdpClient(bind);
        var bytes = new byte[ItemState.Size];
        state.Encode(bytes, room.ToByteArray(), 1);
        spoof.Send(bytes, bytes.Length, guest.LocalEndpoint);
        PosePacket.Write(bytes, 52, 0);
        Check(!ItemState.Decode(bytes, bytes.Length, room.ToByteArray(), 1, out _), "invalid owning hand");
        Thread.Sleep(20);
        guest.Pump(150);
        Check(received == 1 && guest.Rejected == 1, "foreign item snapshot");
        using var fittedGuest = new PoseSession(room, 1, bind, host.LocalEndpoint);
        fittedGuest.Publish(Frame(1, 1));
        Thread.Sleep(20);
        host.Pump(180);
        var mount = new TrackedPose(.2f, .1f, .04f, 0,0,0,1);
        var rail = new ItemState.Part[] { new ItemState.Part(43, mount), new ItemState.Part(51, mount, 18) };
        var fitted = new ItemState(8,22,4,11,guest.LocalId,Side.Right,point,
            ChamberState.Live,0,point,11,7,point,rail);
        var extended = new byte[ItemState.MaxSize];
        int size = fitted.Encode(extended, room.ToByteArray(), 1);
        Check(size == ItemState.Size + 72 && !ItemState.Decode(extended, size-ItemState.PartSize, room.ToByteArray(),1,out _),
            "truncated shared attachment list");
        foreach (uint invalid in new uint[] { 8, 18 })
        {
            PosePacket.Write(extended,ItemState.Size+32,invalid);
            Check(!ItemState.Decode(extended,size,room.ToByteArray(),1,out _),"self or duplicate retired attachment");
        }
        PosePacket.Write(extended,ItemState.Size+32,0);
        PosePacket.WriteFloat(extended,ItemState.Size+4,3f);
        Check(!ItemState.Decode(extended,size,room.ToByteArray(),1,out _), "out of reach accessory");
        PosePacket.WriteFloat(extended,ItemState.Size+4,float.NaN);
        Check(!ItemState.Decode(extended,size,room.ToByteArray(),1,out _), "nonfinite accessory");
        int partsReceived = 0;
        fittedGuest.ItemReceived += (s,_) =>
        {
            if (partsReceived++ == 0)
                Check(s.PartCount == 2 && s.Parts[1].Item == 51 && s.Parts[1].LooseId == 18 && s.Parts[0].Pose.Equals(mount) &&
                    s.Magazine == 11 && s.Owner == guest.LocalId, "shared attachments and magazine");
            else Check(s.PartCount == 0 && s.Owner == 0, "detachment and release");
        };
        Check(host.PublishItem(fitted) &&
            host.PublishItem(new ItemState(8,22,5,12,0,Side.None,point,ChamberState.Spent,1,point)), "shared part authority");
        Thread.Sleep(20);
        fittedGuest.Pump(210);
        Check(partsReceived == 2, "shared fitting delivery");
        Console.WriteLine("PASS shared grip, contention, reach, stale ownership, tracking loss, triggers and magazine snapshots");
    }

    static void Avatars()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key, 18, bind);
        using var a = new PoseSession(key, 18, bind, host.LocalEndpoint);
        using var b = new PoseSession(key, 18, bind, host.LocalEndpoint);
        b.Publish(Frame(1, 1));
        a.Publish(Frame(1, 1));
        var look = new Appearance { Height = 1.65f, Count = 1 };
        look.Items[0] = 72;
        look.Scale[0] = .5f;
        var joint = new TrackedPose(.05f, .01f, 0, 0,0,0,1);
        look.Mounts[0] = joint;
        look.FittingCount = 2;
        look.Fittings[0] = new Appearance.Fitting { Parent = 0, ParentId = 72, Item = 73, Pose = joint };
        look.Fittings[1] = new Appearance.Fitting { Parent = Appearance.Capacity+1, ParentId = 86, Item = 99, Pose = joint };
        look.Worn[7] = 41;
        look.Worn[8] = 42;
        for (int i=0; i<=Appearance.Fingers; i++) look.Hands[0][i] = joint;
        a.PublishLook(look, 0);
        look.HeldItems[0] = 95;
        look.HeldOffsets[0] = joint;
        a.PublishLook(look, 1);
        Thread.Sleep(20);
        host.Pump(15);
        Thread.Sleep(20);
        b.Pump(30);
        Check(b.Looks.TryGetValue(a.LocalId, out var peer) && peer.Count == 1 && peer.Items[0] == 72 &&
            peer.Worn[7] == 41 && peer.Worn[8] == 42 && Math.Abs(peer.Hands[0][26].X-joint.X) < .0001f && Math.Abs(peer.Hands[0][26].Y-joint.Y) < .0001f && peer.Hands[0][26].Qw > .9999f, "glove and holster relay");
        Check(peer.FittingCount == 2 && peer.Fittings[0].Item == 73 && peer.Fittings[0].Pose.Equals(joint) &&
            peer.Fittings[1].Parent == Appearance.Capacity+1 && peer.Fittings[1].ParentId == 86, "weapon fitting relay");
        Check(peer.HeldItems[0] == 95 && peer.HeldOffsets[0].Equals(joint) &&
            peer.HeldItems[1] == 0, "hand-relative personal item relay");
        var packet = new byte[Appearance.MaxSize];
        int length = look.Encode(packet, key.ToByteArray(), 18, a.LocalId, 0, 50);
        using var fake = new UdpClient(bind);
        fake.Send(packet, length, host.LocalEndpoint);
        look.Fittings[0].ParentId = 43;
        a.PublishLook(look, 0);
        look.Fittings[0].ParentId = 72;
        look.HeldOffsets[0] = new TrackedPose(3,0,0,0,0,0,1);
        a.PublishLook(look, 1);
        look.Scale[0] = float.NaN;
        a.PublishLook(look, 0);
        Thread.Sleep(20);
        host.Pump(80);
        Check(host.Rejected == 4 && host.Looks[a.LocalId].HeldOffsets[0].Equals(joint) && host.Looks[a.LocalId].Scale[0] == .5f && host.Looks[a.LocalId].Fittings[0].ParentId == 72, "spoof and nonfinite appearance");
        look.FittingCount = 0;
        look.Count = 0;
        look.Worn[7] = 0;
        look.HeldItems[0] = 0;
        a.PublishLook(look, 1);
        a.PublishLook(look,0);
        Thread.Sleep(20);
        host.Pump(110);
        Thread.Sleep(20);
        b.Pump(125);
        Check(peer.HeldItems[0] == 0 && peer.HeldOffsets[0].Empty, "personal item release");
        Check(peer.Count == 0 && peer.FittingCount == 0 && peer.Worn[7] == 0 && peer.Worn[8] == 42, "unholster and independent glove change");
        look.Count = Appearance.Capacity;
        look.FittingCount = Appearance.MaxFittings;
        for (int i=0; i<look.Count; i++)
        {
            look.Items[i] = 72;
            look.Scale[i] = 1;
            look.Mounts[i] = joint;
        }
        for (int i=0; i<look.FittingCount; i++)
            look.Fittings[i] = new Appearance.Fitting { Parent = (uint)i, ParentId = 72, Item = (uint)(73+i), Pose = joint };
        a.PublishLook(look, 0);
        Thread.Sleep(20);
        host.Pump(160);
        Thread.Sleep(20);
        b.Pump(180);
        Check(peer.Count == Appearance.Capacity && peer.FittingCount == Appearance.MaxFittings &&
            peer.Fittings[23].Item == 96 && peer.Fittings[23].Parent == 23, "complete heavy loadout relay");
        packet = new byte[Appearance.MaxSnapshot];
        length = look.Encode(packet, key.ToByteArray(), 18, a.LocalId, 0, 80);
        var full = new Appearance();
        var tail = new byte[Appearance.MaxSize];
        int extra = length - Appearance.MaxSize;
        int size = Appearance.Prefix + extra;
        Buffer.BlockCopy(packet,0,tail,0,Appearance.Prefix);
        Buffer.BlockCopy(packet,Appearance.MaxSize,tail,Appearance.Prefix,extra);
        packet[3] = Appearance.First;
        tail[3] = Appearance.Last;
        Check(length == Appearance.MaxSnapshot && size <= 1200 &&
            full.ReceivePage(tail,size,1,out int done) && done == 0 && !full.Seen[0] &&
            !full.ReceivePage(tail,size,2,out _) &&
            !full.ReceivePage(packet,1199,3,out _) &&
            full.ReceivePage(packet,1200,4,out done) && done == length &&
            full.FittingCount == Appearance.MaxFittings && full.Count == Appearance.Capacity,
            "reversed pages, duplicate and truncation");
        uint seq = look.Sequence[0];
        PosePacket.Write(packet,32,seq+1);
        Check(full.ReceivePage(packet,1200,40,out done) && done == 0, "missing tail");
        PosePacket.Write(tail,32,seq+2);
        Check(full.ReceivePage(tail,size,70,out done) && done == 0 &&
            !full.ReceivePage(packet,1200,71,out _), "never combine different snapshots");
        PosePacket.Write(packet,32,seq+2);
        PosePacket.Write(packet,36,81);
        Check(!full.ReceivePage(packet,1200,72,out _), "mismatched timestamp");
        PosePacket.Write(packet,36,80);
        PosePacket.Write(tail,size-Appearance.FittingSize,500);
        var invalid = new Appearance();
        Check(invalid.ReceivePage(packet,1200,80,out _) && !invalid.ReceivePage(tail,size,81,out _) &&
            !invalid.Seen[0], "invalid parent on second page");
        // 168 + 21*36 + 7*40 = 1204 bytes. The final page is only 44 bytes.
        look.Count = 21;
        look.FittingCount = 7;
        a.PublishLook(look,0);
        Thread.Sleep(20);
        host.Pump(190);
        Thread.Sleep(20);
        b.Pump(210);
        Check(peer.Count == 21 && peer.FittingCount == 7 && peer.Fittings[6].Item == 79,
            "short final page relayed");
        look.Count = look.FittingCount = 0;
        a.PublishLook(look,0);
        Thread.Sleep(20);
        host.Pump(220);
        Thread.Sleep(20);
        b.Pump(240);
        Check(peer.Count == 0 && peer.FittingCount == 0, "small snapshot clears full loadout");
        host.Pump(5000);
        Check(host.Looks.Count == 0, "cleanup on tracking expiry");
        Console.WriteLine("PASS wearable, holster and fitting relay, glove joints, removal, expiry and sender checks");
    }

    static void StoreScans()
    {
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(room,30,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(room,30,bind,host.LocalEndpoint) { CampaignEnabled = true };
        var hand = new TrackedPose(0,1,0,0,0,0,1);
        var box = new TrackedPose(.6f,1,0,0,0,0,1);
        var grip = new Grip(7,2);
        int scans = 0, retired = 0, opened = 0;
        host.Scanned += (buyer,id,epoch,price,scanner) =>
        {
            if (price == PoseSession.OpenBox) { opened++; return; }
            Check(buyer == guest.LocalId && id == 7 && epoch == 2 && price == 250 && scanner.X == 0,"reader data");
            scans++;
        };
        guest.ItemConsumed += id => { Check(id == 7,"wrong retired box"); retired++; };
        guest.Publish(new PoseFrame(1,10,hand,hand,box,rightGrip:grip));
        Thread.Sleep(20);
        host.Pump(20);
        host.Publish(new PoseFrame(1,20,hand,hand,box));
        Check(!guest.ScanOffer(7,1,250,hand,30) && !guest.ScanOffer(7,2,250,box,30) &&
            !guest.ScanOffer(7,2,-1,hand,30) && guest.ScanOffer(7,2,250,hand,30) &&
            !guest.ScanOffer(7,2,250,hand,31),"scanner hand, epoch, price and cooldown");
        Thread.Sleep(20);
        host.Pump(50);
        guest.Pump(130);
        Thread.Sleep(20);
        host.Pump(150);
        Check(scans == 1 && host.PublishConsumed(7) && !guest.PublishConsumed(7),"checkout replay or retirement");
        guest.Pump(350);
        Check(guest.ScanOffer(7,2,250,hand,360),"second trigger");
        Thread.Sleep(20);
        host.Pump(390);
        Check(scans == 1 && retired == 1,"stale hand or missing retirement");
        guest.Publish(new PoseFrame(2,700,hand,hand,box,rightGrip:grip));
        Check(guest.ScanOffer(7,2,250,hand,710),"scan before damage");
        host.AllowInteraction = _ => false;
        Thread.Sleep(20);
        host.Pump(720);
        host.AllowInteraction = who => who == guest.LocalId;
        guest.Pump(810);
        Thread.Sleep(20);
        host.Pump(830);
        Check(scans == 1,"downed scan cannot retry on revival");
        guest.AllowInteraction = _ => false;
        Check(!guest.ScanOffer(7,2,250,hand,1020),"downed scanner disabled locally");
        guest.AllowInteraction = null;
        guest.Publish(new PoseFrame(3,1030,hand,hand,box,rightGrip:grip));
        Check(guest.ScanOffer(7,2,250,hand,1040),"fresh scan after revive");
        Thread.Sleep(20);
        host.Pump(1050);
        Check(scans == 2,"standing guest can scan while host is down");
        guest.Publish(new PoseFrame(4,1400,hand,hand,box,rightGrip:grip));
        Check(!guest.OpenSold(7,1,hand,1410) && !guest.OpenSold(7,2,box,1410) && guest.OpenSold(7,2,hand,1410),"box opening hand and epoch");
        Thread.Sleep(20);
        host.Pump(1420);
        guest.Pump(1510);
        Thread.Sleep(20);
        host.Pump(1530);
        Check(opened == 1 && scans == 2,"box opened once without another charge");
        guest.Publish(new PoseFrame(5,1900,hand,hand,box,rightGrip:new Grip(8,2)));
        Check(!guest.ScanOffer(7,2,250,box,1910) && guest.ScanOffer(7,2,250,hand,1910),"box on its shelf, by the empty hand");
        Thread.Sleep(20);
        host.Pump(1920);
        Check(scans == 3,"box sold where it stands");
        guest.Publish(new PoseFrame(6,2300,hand,hand,box));
        Check(guest.OpenSold(7,2,hand,2310),"strip of a box that stands free");
        Thread.Sleep(20);
        host.Pump(2320);
        Check(opened == 2,"box opened where it stands");
        Console.WriteLine("PASS checkout scanner hand, price, freshness, downed retry and Hub retirement");
    }

    static void Main(string[] args)
    {
        // Forged packets below target the layers under SecureLink. SecureRooms covers it.
        SecureLink.Plain = true;
        if (args.Length == 1 && args[0] == "rest") { Rest(); return; }
        if (args.Length == 1 && args[0] == "kits") { LoadoutTest(); InterruptedPanel(); return; }
        if (args.Length == 1 && args[0] == "rejoin") { GuestRejoinTests(); RouteRecovery(); return; }
        if (args.Length == 1 && args[0] == "quick") { ItemPartsTest(); ZeroPackTest(); MatchTest(); FarEnemies(); return; }
        if (args.Length == 1 && args[0] == "raid") { RaidTests(); TwelveTests(); return; }
        if (args.Length == 1 && args[0] == "best") { BestHostTests(); return; }
        if (args.Length == 1 && args[0] == "clean") { CleanVoice(); return; }
        if (args.Length == 1 && args[0] == "join") { NewcomerTests(); return; }
        if (args.Length == 1 && args[0] == "looks") { BunchedLooks(); return; }
        if (args.Length != 0) { CheckoutChild(args); return; }
        ItemPartsTest();
        ZeroPackTest();
        MatchTest();
        CheckoutProcessLoss();
        PaymentOverlap();
        HostLoss();
        SecondDrop();
        UnseenOutfit();
        RestartHand();
        TradeRecovery();
        TradeNetwork();
        CheckoutRecovery();
        StoreScans();
        Avatars();
        Accounts();
        OwnSaveCash();
        OwnSaveDelivery();
        HubLoanTest();
        HandoverTest();
        LoadoutTest();
        OwnSaveGuard();
        GuestTicketTests();
        GuestRejoinTests();
        NewcomerTests();
        BunchedLooks();
        DownedInteractions();
        DelayedControls();
        RetainedDeadline();
        RestartTransfer();
        EarlyReturn();
        LooseAppearance();
        LooseReturn();
        RestartAppearance();
        SharedGunControls();
        ExtractorRestart();
        EarlyGridReturn();
        SharedGrace();
        RestartPocket();
        CashPayout();
        GuestDeposit();
        OutletMigration();
        OrderTests();
        HubOrderVisibility();
        ShopBoardTransport();
        ShopRoles();
        RescueRoom();
        LootSelection();
        DatagramRecovery();
        Friends();
        RaidTests();
        TwelveTests();
        BestHostTests();
        CleanVoice();
        HazardTests();
        ServerTests();
        InterruptedPanel();
        CampaignRetries();
        RecoveryTravel();
        Campaign(true);
        Campaign(false);
        Handoff();
        Voice();
        VoiceFocus();
        VoiceMute();
        VoiceReconnect();
        TradeCapacity();
        TransitCheckpoints();
        TransitEligibilityTests();
        OrderCheckpointTests();
        RangeKitPackets();
        RangeKitRestart();
        GridExit();
        DroneSync();
        WorldSync();
        VendoStockRoundTrip();
        PersonalUploads();
        RangeShotRestart();
        ShotDevices();
        Pings();
        Healing();
        Revives();
        FallenBodies();
        BlastCues();
        PlayTogether();
        GetMods();
        RouteRecovery();
        Greetings();
        Assignments();
        DifficultySync();
        PersonalRepair();
        OutfitBackup();
        OutfitBurst();
        DelayedHandRecovery();
        PackRecovery();
        DropObserver();
        ReorderedGear();
        TailnetStatusChecks();
        Codec();
        Replay();
        Loopback();
        Shots();
        ShotOwnership();
        ShotScoring();
        FrozenGunIdentity();
        ExitRecovery();
        PlaybackTests();
        SmallPoses();
        Rest();
    }
}
