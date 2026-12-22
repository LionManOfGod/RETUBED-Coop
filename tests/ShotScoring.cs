using System;
using RetubedCoop;

static partial class Program
{
    static void ShotScoring()
    {
        static PoseFrame At(uint seq, uint stamp, float x)
        {
            var p = new TrackedPose(x, 1 + x * .5f, -x, 0, 0, 0, 1);
            return new PoseFrame(seq, stamp, p, p, p);
        }
        static void Expect(RemoteTrack track, uint stamp, float x, string reason)
        {
            var p = track.ScoringHead(stamp);
            Check(Math.Abs(p.X - x) < .0001f && Math.Abs(p.Y - (1 + x * .5f)) < .0001f &&
                Math.Abs(p.Z + x) < .0001f, reason);
        }

        var crossing = new RemoteTrack();
        Check(crossing.Accept(At(1, 100, .40f), 110) && crossing.Accept(At(2, 140, .60f), 153),
            "scoring boundary crossing poses");
        Expect(crossing, 110, .45f, "early shot was inside half-metre box");
        Expect(crossing, 130, .55f, "late shot was outside half-metre box");
        Expect(crossing, 141, .60f, "future request never extrapolates");
        Expect(crossing, 99, .60f, "before oldest sample falls back to latest");
        Check(!crossing.Accept(At(1, 120, 9), 160) && crossing.Latest.Head.X == .60f,
            "reordered pose cannot change authority");
        Expect(crossing, 100, .40f, "rejected pose leaves history intact");

        var ring = new RemoteTrack();
        for (uint i = 0; i <= 20; i++)
            Check(ring.Accept(At(i + 1, unchecked(uint.MaxValue - 500 + i * 33), i * .05f), 1000 + i * 33),
                "wrap-safe scoring history");
        // The last pose is timestamp 159. The 250 ms window crosses rollover.
        Expect(ring, unchecked(159u - 250), 1 - 250f / 33 * .05f, "250 ms history survives ring and clock wrap");
        Expect(ring, unchecked(159u - 251), 1, "old shot cannot rewind beyond limit");
        Expect(ring, 0, 1 - 159f / 33 * .05f, "interpolation crosses sender timestamp zero");

        var gap = new RemoteTrack();
        Check(gap.Accept(At(1, 10, 0), 10) && gap.Accept(At(2, 110, .1f), 110), "short gap");
        Expect(gap, 60, .05f, "100 ms sender gap permitted");
        Check(gap.Accept(At(3, 211, .2f), 211), "long gap");
        Expect(gap, 200, .2f, "101 ms sender gap discards history");
        Check(gap.Accept(At(4, 244, 8), 244), "teleport");
        Expect(gap, 230, 8, "no interpolation across a teleport");
        Check(gap.Accept(At(5, 244, 8.1f), 245), "same clock tick");
        Expect(gap, 244, 8.1f, "latest pose wins duplicate timestamp");
        Check(gap.Accept(At(6, 277, 8.2f), 3400), "reconnect");
        Expect(gap, 260, 8.2f, "tracking gap resets history even with short sender gap");
        gap.ObserveLife(new HealthSnapshot(1, 0, Life.Down, 30000));
        Check(gap.Accept(At(7, 310, 8.3f), 3433), "downed pose");
        gap.ObserveLife(new HealthSnapshot(2, 1));
        Check(gap.Accept(At(8, 343, 8.4f), 3466), "revived pose");
        Expect(gap, 320, 8.4f, "no interpolation across revival");
        Check(gap.Accept(At(9, 376, 8.5f), 3499), "fresh pose after revival");
        Expect(gap, 354, 8.4f + .1f / 3, "scoring resumes after revival");
        Console.WriteLine("PASS shot-time boundary sampling, rollover, teleport, reconnect and revival");
    }
}
