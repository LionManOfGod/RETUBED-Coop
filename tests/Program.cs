using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static class Program
{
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
            var frame = Frame(sequence, sequence * 33);
            Check(new PosePacket(player, frame).Encode(bytes, session, 45), "encode");
            Check(PosePacket.TryDecode(bytes, PosePacket.Size, session, 45, out var packet), "decode");
            Check(packet.Player == player && packet.Frame.Equals(frame), "round trip");
        }
        Check(bytes[24] == 0xf0 && bytes[31] == 0x12 && bytes[66] == 128 && bytes[67] == 63, "wire order");
        bool Valid(int count) => PosePacket.TryDecode(bytes, count, session, 45, out _);
        for (int count = -1; count <= bytes.Length; count++)
            Check(Valid(count) == (count == PosePacket.Size), "length");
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
            foreach (var peer in peers) peer.Publish(Frame(i, 33 * i));
            Thread.Sleep(4);
            foreach (var peer in peers) peer.Pump(33 * i);
        }
        foreach (var peer in peers)
        {
            Check(peer.Tracks.Count == 3, "four participants");
            foreach (var other in peers)
                if (peer != other) Check(peer.Tracks[other.LocalId].Latest.Sequence >= 8, "relay");
        }
        using var extra = Join();
        extra.Publish(Frame(13, 429));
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
        Check(host.Rejected >= 5 && host.Tracks[a.LocalId].Latest.Sequence == 11, "invalid senders");
        Check(!a.PublishHealth(host.LocalId, new HealthSnapshot(1, 0)), "guest cannot publish health");
        Check(!host.PublishHealth(a.LocalId, new HealthSnapshot(1, float.NaN)), "nonfinite health");
        Check(host.PublishHealth(a.LocalId, new HealthSnapshot(5, 70)), "host damage");
        host.PublishHealth(a.LocalId, new HealthSnapshot(4, 80));
        host.PublishHealth(a.LocalId, new HealthSnapshot(5, 60));
        var spoofHealth = new byte[HealthSnapshot.Size];
        new HealthSnapshot(6, 0).Encode(spoofHealth, id.ToByteArray(), 1, a.LocalId);
        spoof.Send(spoofHealth, spoofHealth.Length, a.LocalEndpoint);
        Thread.Sleep(20);
        a.Pump(600);
        b.Pump(600);
        Check(a.LocalHealth?.Health == 70 && a.Rejected >= 3 && !b.LocalHealth.HasValue,
            "health recipient, revision and host validation");
        Console.WriteLine("PASS host-only targeted health and duplicate suppression");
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

    static void EnemyPackets(PoseSession host, PoseSession a, PoseSession b, PoseSession c,
                             Guid session, UdpClient spoof)
    {
        var state = new EnemySnapshot
        {
            Id = 999, Body = 101, Weapon = 102, Sequence = uint.MaxValue, Shots = 9,
            WeaponPose = Frame(1, 0).Head, Muzzle = Frame(2, 0).Head, Hidden = 4, Severed = 3
        };
        state.Outfit[7] = 27;
        for (int i = 0; i < state.Links.Length; i++) state.Links[i] = Frame((uint)i, 0).Head;
        Check(!a.PublishEnemy(state), "guest attempted enemy replication");
        Check(host.PublishEnemy(state), "initial enemy state");
        state.Sequence = 0;
        state.Shots++;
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
        PosePacket.WriteFloat(buffer, 228, float.NaN);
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
                snapshot.Outfit[7] == 27 && snapshot.Severed == 3 && snapshot.Hidden == 4 &&
                snapshot.WeaponPose.Equals(state.WeaponPose) && snapshot.Muzzle.Equals(state.Muzzle),
                "enemy snapshot corruption or rollback");
            guest.Pump(3700);
            Check(guest.Enemies.Count == 0, "enemy expiry");
        }
        Console.WriteLine("PASS enemy broadcast, motion, shot ordering, spoof rejection and expiry");
    }

    static void Main()
    {
        Codec();
        Replay();
        Loopback();
    }
}
