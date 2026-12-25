using System;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void ZeroPackTest()
    {
        var random = new Random(5);
        var into = new byte[1500];
        var back = new byte[1300];
        int before = 0, after = 0;
        for (int round = 0; round < 20000; round++)
        {
            int count = 1 + random.Next(1200), start = random.Next(20), full = random.Next(101);
            var data = new byte[start + count];
            for (int i = 0; i < data.Length; i++) if (random.Next(100) < full) data[i] = (byte)random.Next(256);
            int size = ZeroPack.Pack(data, start, count, into);
            if (size >= count) throw new InvalidOperationException("Packing made it larger.");
            if (size == 0) continue;
            before += count;
            after += size;
            Array.Fill(back, (byte)77);
            if (ZeroPack.Unpack(into, 0, size, back, 3, 1209) != count || !back.AsSpan(3, count).SequenceEqual(data.AsSpan(start, count)) || back[3 + count] != 77 || back[2] != 77)
                throw new InvalidOperationException("A message changed on the way.");
            if (ZeroPack.Unpack(into, 0, size, back, 0, count - 1) >= 0) throw new InvalidOperationException("Too long.");
        }
        Check(after < before, "packing helps");
        // Whatever a stranger sends stays inside its place.
        for (int round = 0; round < 50000; round++)
        {
            var junk = new byte[random.Next(200)];
            random.NextBytes(junk);
            if (random.Next(2) == 0) for (int i = 1; i < junk.Length; i++) if (random.Next(3) != 0) junk[i] = 0;
            if (junk.Length != 0) junk[0] &= 7;
            back[600] = 77;
            if (ZeroPack.Unpack(junk, 0, junk.Length, back, 0, 600) > 600 || back[600] != 77) throw new InvalidOperationException("Junk went too far.");
        }
        var magazine = new ItemState(8, 22, 4, 900, 0, Side.None, new TrackedPose(12.5f, 1.1f, -40.2f, .1f, .2f, .3f, .927f));
        var wire = new byte[ItemState.MaxSize];
        int raw = magazine.Encode(wire, Guid.NewGuid().ToByteArray(), 1) - 24, small = ZeroPack.Pack(wire, 24, raw, into);
        Check(small != 0 && small < raw / 2, "a loose item is less than half");
        Console.WriteLine($"PASS empty bytes stay home, a loose item takes {small} bytes instead of {raw}");
    }
}
