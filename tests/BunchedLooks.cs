using System;
using RetubedCoop;

static partial class Program
{
    // The internet holds messages up and hands them over together. The newest hand must not be lost.
    static void BunchedLooks()
    {
        var key = Guid.NewGuid().ToByteArray();
        var here = new TrackedPose(0, 0, 0, 0, 0, 0, 1);
        Appearance sent = new Appearance { Height = 1.7f }, seen = new Appearance();
        var packet = new byte[Appearance.MaxSnapshot];
        bool Hand(float x, long now)
        {
            for (int i = 0; i <= Appearance.Fingers; i++) sent.Hands[0][i] = i == 0 ? new TrackedPose(x, 0, 0, 0, 0, 0, 1) : here;
            int length = sent.Encode(packet, key, 1, 5, 1, (uint)now);
            return seen.Accept(packet, length, 1, now);
        }
        Check(Hand(.1f, 1000), "first hand");
        for (int i = 2; i <= 5; i++) Check(Hand(i * .1f, 1000), "hand that came in a bunch");
        Check(Math.Abs(seen.Hands[0][0].X - .5f) < .001f && seen.Received[1] == 1000, "newest hand of the bunch");
        int taken = 0;
        for (long now = 2000; now < 4000; now++) if (Hand(.1f, now)) taken++;
        Check(taken >= 100 && taken <= 110, "flood of hands is still limited: " + taken);
        Console.WriteLine("PASS hand positions that arrive together, without letting a flood through");
    }
}
