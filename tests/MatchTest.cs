using System;
using System.Collections.Generic;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void MatchTest()
    {
        void Need(bool good, string what) { if (!good) throw new InvalidOperationException("Match: " + what); }
        Func<ulong, ulong> mark = id => id;
        string Squads(ulong[] others, params ulong[] strangers) =>
            string.Join(" ", PoseSession.MatchedSquads(9, others, new HashSet<ulong>(strangers), mark).OrderBy(p => p.Key).Select(p => p.Key + ":" + p.Value));
        Need(Squads(new ulong[0]) == "9:1", "alone");
        Need(Squads(new ulong[] { 5, 3 }, 5, 3) == "3:2 5:3 9:1", "two strangers");
        Need(Squads(new ulong[] { 5, 3, 7 }, 5, 3) == "3:2 5:3 7:1 9:1", "a friend and two strangers");
        Need(Squads(new ulong[] { 5, 3, 7 }, 5, 3, 7) == "3:2 5:3 7:2 9:1", "one stranger too many");
        mark = id => id == 5 || id == 3 ? 100 : id;
        Need(Squads(new ulong[] { 5, 3, 7 }, 5, 3, 7) == "3:2 5:2 7:3 9:1", "two who came together and one alone");
        mark = id => 100;
        Need(Squads(new ulong[] { 5, 3, 7 }, 5, 3, 7) == "3:2 5:2 7:2 9:1", "three who came together");

        // An honest player at twice the sprint speed, over a connection that stalls now and then.
        var random = new Random(3);
        var check = new MotionCheck();
        float x = 0;
        long now = 1000;
        for (int i = 0; i < 40000; i++)
        {
            long step = random.Next(400) == 0 ? random.Next(300, 6000) : random.Next(10, 60);
            now += step;
            x += 10 * step / 1000f;
            check.Step(x, i % 300 == 0 ? -20 : 0, 0, now);
        }
        Need(check.Strikes == 0, "an honest runner is suspected");
        // The game's own jumps: a teleport step several times a second would still be allowed.
        for (int i = 0; i < 20; i++) { now += 1000; x += 8; check.Step(x, 0, 0, now); }
        Need(check.Strikes == 0, "teleport steps are suspected");
        for (int i = 0; i < 3; i++) { now += 50; x += 80; Need(check.Step(x, 0, 0, now), "a jump across the map is allowed"); }
        Need(check.Strikes == MotionCheck.Most, "strikes do not add up");
        // Very fast, without one large jump.
        check = new MotionCheck();
        int noticed = 0;
        for (int i = 0; i < 400; i++) { now += 50; x += 1.5f; if (check.Step(x, 0, 0, now)) noticed++; }
        Need(noticed >= 3, "running at 30 m/s is allowed");
        Console.WriteLine("PASS squads against strangers and impossible movement");
    }
}
