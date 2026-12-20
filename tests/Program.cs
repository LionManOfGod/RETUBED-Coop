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

    static void Main()
    {
        Codec();
        Replay();
        Loopback();
    }
}
