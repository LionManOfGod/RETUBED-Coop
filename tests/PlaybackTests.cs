using System;
using System.Collections.Generic;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static TrackedPose Spot(float x, float y = 0, float z = 0) => new TrackedPose(x, y, z, 0, 0, 0, 1);

    // Somebody walks at 2 m/s. How uneven does it look, and how far behind is it?
    static (double Uneven, double Behind) Walk(int send, int delay, int jitter, int loss, bool even, uint first = 0)
    {
        var random = new Random(3);
        var arrivals = new List<(double At, int Time)>();
        for (int t = 0; t < 20000; t += send)
            if (random.Next(100) >= loss) arrivals.Add((t + delay + random.NextDouble() * jitter, t));
        arrivals.Sort();
        var clock = new Playback();
        var motion = new Motion(1);
        var into = new TrackedPose[1];
        double shown = 0, before = 0, behind = 0;
        int next = 0, newest = -1;
        var speeds = new List<double>();
        for (double now = 0; now < 20000; now += 1000 / 90.0)
        {
            for (; next < arrivals.Count && arrivals[next].At <= now; next++)
            {
                int time = arrivals[next].Time;
                if (time <= newest) continue;
                newest = time;
                if (motion.Add(clock.Observe(unchecked(first + (uint)time), now)) is { } place) place[0] = Spot(time * .002f);
            }
            if (newest < 0) continue;
            double goal = newest * .002, rate = 20;
            if (even && motion.Sample(clock.At(now), into)) { goal = into[0].X; rate = 70; }
            shown += (goal - shown) * (1 - Math.Exp(-rate / 90));
            if (now > 3000)
            {
                speeds.Add((shown - before) * 90);
                behind += now * .002 - shown;
            }
            before = shown;
        }
        double mean = speeds.Average();
        return (Math.Sqrt(speeds.Average(s => (s - mean) * (s - mean))) / mean, behind / speeds.Count / .002);
    }

    static void PlaybackTests()
    {
        foreach (var (name, send, delay, jitter, loss) in new[] { ("LAN", 33, 1, 2, 0), ("internet", 33, 30, 15, 1), ("bad", 33, 50, 40, 5), ("bad, enemies", 50, 50, 40, 5) })
        {
            var old = Walk(send, delay, jitter, loss, false);
            var now = Walk(send, delay, jitter, loss, true);
            Console.WriteLine($"  {name}: speed varies {old.Uneven:P0} -> {now.Uneven:P0}, behind {old.Behind:F0} -> {now.Behind:F0} ms");
            Check(now.Uneven < old.Uneven * .7 && now.Behind < old.Behind + 60, "movement is even: " + name);
        }
        Check(Math.Abs(Walk(33, 30, 15, 1, true).Behind - Walk(33, 30, 15, 1, true, uint.MaxValue - 5000).Behind) < .01, "the clock may roll over");

        var jump = new Motion(1);
        jump.Add(0)[0] = Spot(0);
        jump.Add(100)[0] = Spot(5);
        var into = new TrackedPose[1];
        Check(jump.Sample(90, into) && into[0].X == 0 && jump.Sample(100, into) && into[0].X == 5, "nobody glides through a jump");
        Check(jump.Add(50) == null, "older places are left out");

        // An enemy runs sideways at 4 m/s, 10 m away. The guest saw it 130 ms ago and aims right at it.
        TrackedPose[] Body(float x) => new[] { Spot(x, .5f, 10), Spot(x, .9f, 10), Spot(x, 1.2f, 10), Spot(x, 1.6f, 10) };
        var then = Body(0);
        var now2 = Body(.52f);
        var gun = Spot(0, 1.6f, 0);
        Check(!float.IsInfinity(Rewind.Miss(gun, 0, 0, 1, then, out int part, out float along)) && part == 3 && Math.Abs(along - 10) < .01, "aimed at the head");
        Check(float.IsInfinity(Rewind.Miss(gun, 0, 0, 1, now2, out _, out _)), "missed without help");
        var by = Rewind.Shift(then[part], now2[part], 0, 0, 1);
        Check(Rewind.Miss(Spot(by.X, 1.6f + by.Y, by.Z), 0, 0, 1, now2, out part, out _) < .001f && part == 3, "hits the head it aimed at");
        Check(Rewind.Shift(Spot(0), Spot(3), 0, 0, 1) == default && float.IsInfinity(Rewind.Miss(gun, 0, 0, -1, then, out _, out _)), "no help for jumps or behind the back");

        var pace = new Pace(1);
        Check(pace.Due(0, new[] { Spot(0) }, 1) && !pace.Due(50, new[] { Spot(.001f) }, 1) && pace.Due(100, new[] { Spot(.02f) }, 1) &&
            pace.Due(150, new[] { Spot(.02f) }, 2) && !pace.Due(390, new[] { Spot(.02f) }, 2) && pace.Due(400, new[] { Spot(.02f) }, 2), "still things are told less often");
        // The same through two real sessions. The guest's clock is 5 s ahead and it draws a moment late.
        var bind = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0);
        var key = Guid.NewGuid();
        using var host = new PoseSession(key, 9, bind);
        using var guest = new PoseSession(key, 9, bind, host.LocalEndpoint);
        ShotRequest heard = default;
        host.ShotReceived += shot => heard = shot;
        var enemy = new EnemySnapshot { Id = 7, Body = 1 };
        double moment = 0;
        for (uint i = 1; i <= 40; i++)
        {
            long time = i * 50;
            guest.Publish(Frame(i, guest.PacketTime(time + 5000)));
            System.Threading.Thread.Sleep(3);
            host.Pump(time);
            enemy.Sequence = i;
            enemy.Time = (uint)time;
            Body(time * .004f).CopyTo(enemy.Links, 0);
            host.PublishEnemy(enemy);
            System.Threading.Thread.Sleep(3);
            guest.Pump(time + 5010);
            moment = guest.EnemyClock.At(time + 5010);
        }
        var seenBody = new TrackedPose[EnemyTrack.Things];
        Check(guest.Enemies[7].Motion.Sample(moment, seenBody), "guest shows the enemy");
        Check(guest.RequestShot(1, 2, Spot(0), 7010), "guest fires");
        System.Threading.Thread.Sleep(5);
        host.Pump(2020);
        Check(heard.Seen > 1800 && heard.Seen < 2000 && Math.Abs(seenBody[3].X - heard.Seen * .004f) < .01f, $"the host knows what the guest saw: {heard.Seen} {seenBody[3].X}");
        Console.WriteLine("PASS even movement, shots at what was seen and slower news of still things");
        GuestShootsGuest();
    }

    // Three players. Another guest runs sideways at 4 m/s, 10 m away, and the shooter aims right at what it sees.
    static void GuestShootsGuest()
    {
        var bind = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0);
        var key = Guid.NewGuid();
        using var host = new PoseSession(key, 9, bind);
        using var shooter = new PoseSession(key, 9, bind, host.LocalEndpoint);
        using var runner = new PoseSession(key, 9, bind, host.LocalEndpoint);
        ShotRequest heard = default;
        host.ShotReceived += shot => heard = shot;
        PoseFrame At(uint i, uint time, TrackedPose head) => new PoseFrame(i, time, head, head, head);
        var drawn = new TrackedPose[7];
        TrackedPose onHost = default, onScreen = default;
        for (uint i = 1; i <= 40; i++)
        {
            long time = i * 33;
            runner.Publish(At(i, runner.PacketTime(time + 9000), Spot(time * .004f, 1.6f, 10)));
            shooter.Publish(At(i, shooter.PacketTime(time + 5000), Spot(0, 1.6f, 0)));
            host.Publish(At(i, host.PacketTime(time), Spot(-time * .004f, 1.6f, 10)));
            System.Threading.Thread.Sleep(3);
            host.Pump(time);
            host.Flush();
            foreach (var pair in host.Tracks) if (pair.Value.Show(time, drawn) && pair.Key == runner.LocalId) onHost = drawn[0];
            System.Threading.Thread.Sleep(3);
            shooter.Pump(time + 5060);
            foreach (var pair in shooter.Tracks) if (pair.Value.Show(time + 5060, drawn) && pair.Key == runner.LocalId) onScreen = drawn[0];
        }
        Check(shooter.Tracks.Count == 2 && onScreen.X > 3 && onScreen.X < 40 * 33 * .004f, "one guest sees the other run");
        // The drawn body glides a little behind its place.
        const float glide = PoseSession.Glide * .004f;
        Check(shooter.RequestShot(1, 2, Spot(onScreen.X - glide, 1.6f, 0), 40 * 33 + 5061), "guest fires at the other guest");
        System.Threading.Thread.Sleep(5);
        // The shot is on its way for a while, and the runner goes on.
        for (uint i = 41; i <= 44; i++)
        {
            long time = i * 33;
            runner.Publish(At(i, runner.PacketTime(time + 9000), Spot(time * .004f, 1.6f, 10)));
            System.Threading.Thread.Sleep(3);
            host.Pump(time);
            foreach (var pair in host.Tracks) if (pair.Value.Show(time, drawn) && pair.Key == runner.LocalId) onHost = drawn[0];
        }
        Check(heard.Aimed == runner.LocalId, "the host knows who was meant");
        var body = new TrackedPose[4];
        Check(float.IsInfinity(Rewind.MissPlayer(heard.Muzzle, 0, 0, 1, onHost, body, out _)), $"it would miss: {onScreen.X} {onHost.X}");
        var by = host.AimShift(heard, onHost, out float along);
        Check(Math.Abs(along - 10) < .01f && Rewind.MissPlayer(Spot(heard.Muzzle.X + by.X, 1.6f, 0), 0, 0, 1, onHost, body, out _) < .03f, $"it hits now: {by.X}");
        // The host runs the other way.
        TrackedPose hostThere = default;
        foreach (var pair in shooter.Tracks) if (pair.Key == host.LocalId) hostThere = pair.Value.ShownHead;
        Check(shooter.RequestShot(1, 2, Spot(hostThere.X + glide, 1.6f, 0), 40 * 33 + 5062), "guest fires at the host");
        System.Threading.Thread.Sleep(5);
        host.Pump(45 * 33);
        by = host.AimShift(heard, Spot(-40 * 33 * .004f, 1.6f, 10), out along);
        Check(heard.Aimed == host.LocalId && Math.Abs(heard.Muzzle.X + by.X + 40 * 33 * .004f) < .03f, "a shot at the running host hits too");
        Check(shooter.RequestShot(1, 2, Spot(50, 1.6f, 0), 40 * 33 + 5063), "guest fires at nobody");
        System.Threading.Thread.Sleep(5);
        host.Pump(46 * 33);
        Check(heard.Aimed == 0 && host.AimShift(heard, onHost, out along) == default, "no help for a shot at nobody");
        Console.WriteLine("PASS a guest hits another running guest and the running host");
    }

    static void SmallPoses()
    {
        var random = new Random(4);
        var data = new byte[12];
        for (int i = 0; i < 20000; i++)
        {
            double[] q = Enumerable.Range(0, 4).Select(_ => random.NextDouble() * 2 - 1).ToArray();
            if (i < 8) q = Enumerable.Range(0, 4).Select(n => n == i / 2 ? (i % 2 == 0 ? 1.0 : -1.0) : 0).ToArray();
            double size = Math.Sqrt(q.Sum(v => v * v));
            if (size < .01) continue;
            float[] t = q.Select(v => (float)(v / size)).ToArray();
            var pose = new TrackedPose((float)random.NextDouble() * 2 - 1, (float)random.NextDouble() - .5f, -.3f, t[0], t[1], t[2], t[3]);
            PosePacket.WriteSmallPose(data, 1, pose);
            var back = PosePacket.ReadSmallPose(data, 1);
            double same = Math.Abs((double)back.Qx * t[0] + (double)back.Qy * t[1] + (double)back.Qz * t[2] + (double)back.Qw * t[3]);
            Check(back.IsValid && Math.Abs(back.X - pose.X) < .00003f && Math.Abs(back.Y - pose.Y) < .00003f && Math.Abs(back.Z - pose.Z) < .00003f && 2 * Math.Acos(Math.Min(1, same)) * 180 / Math.PI < .25, "a finger's place survives packing");
        }
        Console.WriteLine("PASS packed finger poses");
    }
}
