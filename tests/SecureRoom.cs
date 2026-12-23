using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    // Runs real discovery sockets until every guest joins or the time is up.
    static (IPEndPoint Route, Guid Key)[] Meet(HubDiscovery host, int milliseconds, params HubDiscovery[] guests)
    {
        var results = new (IPEndPoint Route, Guid Key)[guests.Length];
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds && results.Any(r => r.Route == null))
        {
            long now = clock.ElapsedMilliseconds;
            host?.Poll(now, out _);
            for (int i = 0; i < guests.Length; i++)
                if (results[i].Route == null) results[i].Route = guests[i].Poll(now, out results[i].Key);
            Thread.Sleep(2);
        }
        return results;
    }

    static bool Contains(byte[] data, byte[] part)
    {
        for (int i = 0; i + part.Length <= data.Length; i++)
            if (data.Skip(i).Take(part.Length).SequenceEqual(part)) return true;
        return false;
    }

    static void SecureRooms()
    {
        const uint build = 91, code = 654321;
        var loop = IPAddress.Loopback;
        var nonce = RoomExchange.Random(16); var hostNonce = RoomExchange.Random(16);
        var guest = new RoomExchange(build, code, nonce);
        var host = new RoomExchange(build, code, nonce);
        byte[] Proof(RoomExchange own, byte[] other, byte[] id, bool hosting) => own.Agree(other, id, hosting).GuestProof();
        var good = Proof(guest, host.Public, hostNonce, false);
        Check(good.SequenceEqual(Proof(host, guest.Public, hostNonce, true)), "matching codes agree");
        var stranger = new RoomExchange(build, code + 1, nonce);
        Check(!good.SequenceEqual(Proof(stranger, guest.Public, hostNonce, true)) &&
            !Proof(guest, stranger.Public, hostNonce, false).SequenceEqual(Proof(stranger, guest.Public, hostNonce, true)) &&
            !good.SequenceEqual(Proof(guest, host.Public, RoomExchange.Random(16), false)) &&
            !Proof(new RoomExchange(build + 1, code, nonce), host.Public, hostNonce, false).SequenceEqual(good),
            "another code, build or exchange disagrees");
        foreach (var weak in new[] { BigInteger.Zero, BigInteger.One, RoomExchange.Prime - 1, RoomExchange.Prime, RoomExchange.Prime + 1 })
        {
            var bytes = new byte[256];
            var value = weak.ToByteArray();
            Array.Copy(value, bytes, Math.Min(value.Length, 256));
            Check(guest.Agree(bytes, hostNonce, false) == null, "weak public value rejected");
        }
        Check(guest.Agree(new byte[8], hostNonce, false) == null, "short public value rejected");

        // Watch a full join from the middle. The host port only exists on the
        // relay, as it would for someone who answers a broadcast first.
        var key = Guid.NewGuid();
        var seen = new List<byte[]>();
        using (var impostor = new UdpClient(new IPEndPoint(loop, HubDiscovery.Port)))
        using (var victim = new HubDiscovery(loop, build, code, Guid.Empty))
        {
            impostor.Client.Blocking = false;
            var wrong = new Dictionary<string, RoomExchange>();
            int proofs = 0;
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 2200)
            {
                Check(victim.Poll(clock.ElapsedMilliseconds, out var stolen) == null && stolen == Guid.Empty, "impostor host refused");
                while (impostor.Client.Poll(0, SelectMode.SelectRead))
                {
                    IPEndPoint from = null;
                    var data = impostor.Receive(ref from);
                    seen.Add(data);
                    var id = data.Skip(12).Take(16).ToArray();
                    void Reply(uint type, params byte[][] parts)
                    {
                        var head = new byte[28];
                        PosePacket.Write(head, 0, HubDiscovery.Magic); PosePacket.Write(head, 4, build); PosePacket.Write(head, 8, type);
                        id.CopyTo(head, 12);
                        var all = head.Concat(parts.SelectMany(p => p)).ToArray();
                        impostor.Send(all, all.Length, from);
                    }
                    if (PosePacket.Read(data, 8) == 1)
                    {
                        // Keep offering fresh exchanges, each a chance to test a code.
                        var attempt = RoomExchange.Random(16);
                        var guess = wrong[Convert.ToHexString(attempt)] = new RoomExchange(build, code + 1, id);
                        Reply(2, attempt, guess.Public);
                        // An accept made without knowing the code.
                        Reply(4, attempt, new byte[16], new byte[32]);
                    }
                    else
                    {
                        proofs++;
                        var attempt = data.Skip(28).Take(16).ToArray();
                        var keys = wrong[Convert.ToHexString(attempt)].Agree(seen[0].Skip(28).Take(256).ToArray(), attempt, true);
                        Check(!keys.GuestProof().SequenceEqual(data.Skip(44)), "impostor cannot confirm its guess");
                        var hidden = keys.Mask(key.ToByteArray());
                        Reply(4, attempt, hidden, keys.HostProof(hidden));
                    }
                }
                Thread.Sleep(2);
            }
            Check(proofs > 0 && wrong.Count > 1, "impostor reached the proof step");
        }

        // A listener between both sides sees neither the code nor the key.
        using (var room = new HubDiscovery(loop, build, code, key))
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            probe.Bind(new IPEndPoint(loop, 0));
            probe.Blocking = false;
            var target = new IPEndPoint(loop, HubDiscovery.Port);
            var packet = new byte[284];
            PosePacket.Write(packet, 0, HubDiscovery.Magic); PosePacket.Write(packet, 4, build); PosePacket.Write(packet, 8, 1);
            nonce.CopyTo(packet, 12); guest.Public.CopyTo(packet, 28);
            var buffer = new byte[512];
            byte[] Exchange(byte[] message, uint wanted, int wait)
            {
                var clock = Stopwatch.StartNew();
                long sent = -1000;
                while (clock.ElapsedMilliseconds < wait)
                {
                    if (clock.ElapsedMilliseconds - sent > 100) { probe.SendTo(message, target); sent = clock.ElapsedMilliseconds; }
                    room.Poll(clock.ElapsedMilliseconds, out _);
                    while (probe.Poll(0, SelectMode.SelectRead))
                    {
                        int n = probe.Receive(buffer);
                        seen.Add(buffer.Take(n).ToArray());
                        if (PosePacket.Read(buffer, 8) == wanted) return buffer.Take(n).ToArray();
                    }
                    Thread.Sleep(1);
                }
                return null;
            }
            var offer = Exchange(packet, 2, 2000);
            var id = offer.Skip(28).Take(16).ToArray();
            var keys = guest.Agree(offer.Skip(44).ToArray(), id, false);
            var proof = packet.Take(28).Concat(id).Concat(keys.GuestProof()).ToArray();
            PosePacket.Write(proof, 8, 3);
            var accept = Exchange(proof, 4, 1000);
            var hidden = accept.Skip(44).Take(16).ToArray();
            Check(new Guid(keys.Mask(hidden)) == key && keys.HostProof(hidden).SequenceEqual(accept.Skip(60)), "code holder receives the key");
            Check(Exchange(proof, 4, 1000)?.SequenceEqual(accept) == true, "lost accept is repeated");
            Check(!seen.Any(p => Contains(p, BitConverter.GetBytes(code)) || Contains(p, key.ToByteArray())),
                "code and session key never sent in the clear");

            // Guessing codes stops at a fixed limit, one guess per exchange.
            int before = room.Failures;
            RoomExchange.Random(16).CopyTo(packet, 12);
            offer = Exchange(packet, 2, 2000);
            var bad = packet.Take(28).Concat(offer.Skip(28).Take(16)).Concat(new byte[32]).ToArray();
            PosePacket.Write(bad, 8, 3);
            Check(Exchange(bad, 4, 350) == null && room.Failures == before + 1, "a refused exchange cannot guess again");
            typeof(HubDiscovery).GetProperty("Failures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(room, HubDiscovery.MaxFailures);
            RoomExchange.Random(16).CopyTo(packet, 12);
            Check(room.Locked && Exchange(packet, 2, 400) == null, "room stops answering after too many wrong codes");
        }
        Console.WriteLine("PASS code proof, impostor host, passive listener, weak values and guess limit");

        var session = Guid.NewGuid();
        SecureLink.Plain = false;
        try
        {
            using var a = new SecureLink(session.ToByteArray());
            using var b = new SecureLink(session.ToByteArray());
            using var other = new SecureLink(Guid.NewGuid().ToByteArray());
            var wire = new byte[1300]; var output = new byte[1300];
            foreach (int size in new[] { 0, 1, 15, 16, 17, 160, 1200, 1232 })
            {
                var data = RoomExchange.Random(Math.Max(size, 1)).Take(size).ToArray();
                int n = a.Seal(data, size, wire);
                Check(n == size + SecureLink.Overhead && (size < 16 || !Contains(wire.Take(n).ToArray(), data)), "sealed size and content");
                for (int bit = 0; bit < n; bit += Math.Max(1, n / 40))
                {
                    wire[bit] ^= 1;
                    Check(b.Open(wire, n, output) == -1, "altered packet rejected");
                    wire[bit] ^= 1;
                }
                Check(other.Open(wire, n, output) == -1 && a.Open(wire, n, output) == -1 && b.Open(wire, n - 1, output) == -1,
                    "outsider, reflected and cut packets rejected");
                Check(b.Open(wire, n, output) == size && output.Take(size).SequenceEqual(data) &&
                    b.Open(wire, n, output) == -1, "delivered once");
            }
            var packets = Enumerable.Range(0, 1100).Select(i => {
                var p = new byte[4 + SecureLink.Overhead];
                a.Seal(BitConverter.GetBytes(i), 4, p);
                return p;
            }).ToArray();
            Check(b.Open(packets[1050], 36, output) == 4 && b.Open(packets[1049], 36, output) == 4 &&
                b.Open(packets[1049], 36, output) == -1 && b.Open(packets[40], 36, output) == 4 &&
                b.Open(packets[1], 36, output) == -1 && b.Open(packets[1099], 36, output) == 4, "reorder window");

            // Two real sessions, and an outsider with the same room number.
            using var server = new PoseSession(session, 5, new IPEndPoint(loop, 0));
            using var client = new PoseSession(session, 5, new IPEndPoint(loop, 0), server.LocalEndpoint);
            using var outsider = new PoseSession(Guid.NewGuid(), 5, new IPEndPoint(loop, 0), server.LocalEndpoint);
            for (uint i = 1; i < 12; i++)
            {
                var frame = Frame(i, i * 100);
                server.Publish(frame); client.Publish(frame); outsider.Publish(frame);
                Thread.Sleep(5);
                server.Pump(i * 100); client.Pump(i * 100); outsider.Pump(i * 100);
            }
            Check(server.Tracks.Count == 1 && server.Tracks.ContainsKey(client.LocalId) && client.Tracks.ContainsKey(server.LocalId) &&
                outsider.Tracks.Count == 0 && server.Rejected >= 10, "only the key holder joins the session");
        }
        finally { SecureLink.Plain = true; }
        Console.WriteLine("PASS sealed traffic, tampering, replay, reordering and outsider rejection");
    }
}
