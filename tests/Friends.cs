using System;
using System.IO;
using System.Linq;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void Friends()
    {
        string folder = Path.Combine(Path.GetTempPath(), "coop-friends-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(folder, "key"), code;
            using var jo = FriendIdentity.Open(Path.Combine(folder, "jo"));
            using (var al = FriendIdentity.Open(file))
            {
                code = al.Code;
                var exchange = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
                var signed = al.Sign("guest", exchange);
                Check(FriendIdentity.CodeOf(al.Public) == code && code != jo.Code && FriendIdentity.Verify(al.Public, "guest", exchange, signed), "a friend proves who they are");
                var later = exchange.Reverse().ToArray();
                Check(!FriendIdentity.Verify(al.Public, "guest", later, signed) && !FriendIdentity.Verify(al.Public, "host", exchange, signed) &&
                    !FriendIdentity.Verify(jo.Public, "guest", exchange, signed) && !FriendIdentity.Verify(al.Public, "guest", exchange, jo.Sign("guest", exchange)),
                    "old, turned around and borrowed signatures fail");
                Check(!FriendIdentity.Verify(null, "guest", exchange, signed) && !FriendIdentity.Verify(new byte[256], "guest", exchange, signed) &&
                    !FriendIdentity.Verify(al.Public, "guest", exchange, new byte[3]) && FriendIdentity.CodeOf(new byte[256]) == null, "broken keys fail");
            }
            using (var again = FriendIdentity.Open(file)) Check(again.Code == code, "the code survives a restart");
            Check(FriendIdentity.Read(" " + FriendIdentity.Show(code).ToLowerInvariant()) == code && FriendIdentity.Read("oil0-0000-0000") == "011000000000" &&
                FriendIdentity.Read("ABC") == null && FriendIdentity.Read("ABCD-EFGH-JKM!") == null && FriendIdentity.Read(null) == null, "typed codes");
            File.WriteAllText(file, "broken");
            bool refused = false;
            try { FriendIdentity.Open(file).Dispose(); } catch (Exception) { refused = true; }
            Check(refused && File.ReadAllText(file) == "broken", "a damaged key is never replaced");

            string saved = Path.Combine(folder, "list");
            var list = new FriendList(saved);
            Check(list.Add(FriendIdentity.Show(code), jo.Code, "Al") && !list.Add(code, jo.Code) && !list.Add(jo.Code, jo.Code) && !list.Add("nonsense", jo.Code), "one entry each, never yourself");
            list.Seen(code, "<b>Big Al");
            list.Seen(jo.Code, "Stranger");
            list = new FriendList(saved);
            Check(list.Friends.Count == 1 && list.Find(code).Name == "bBig Al", "friends and names are kept");
            Check(list.Remove(code) && !list.Remove(code) && new FriendList(saved).Friends.Count == 0, "a removed friend stays removed");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        var parts = new DatagramParts(1170);
        var from = new IPEndPoint(1, 1);
        var other = new IPEndPoint(2, 1);
        var random = new Random(3);
        var output = new byte[1300];
        foreach (int size in new[] { 0, 1, 1167, 1168, 1265 })
        {
            var data = new byte[size];
            random.NextBytes(data);
            var sent = parts.Split(data, size);
            Check(sent.Length == (size > 1167 ? 2 : 1) && sent.All(p => p.Length <= 1170), "parts fit");
            foreach (var order in new[] { sent, sent.Reverse().ToArray() })
            {
                int got = -1;
                foreach (var part in order) { Check(got == -1, "not whole yet"); got = parts.Join(from, part, part.Length, output); }
                Check(got == size && output.Take(size).SequenceEqual(data), "whole in either order");
            }
        }
        var big = new byte[1200];
        byte[][] one = parts.Split(big, 1200), two = parts.Split(big, 1200);
        Check(parts.Join(from, one[0], one[0].Length, output) == -1 && parts.Join(from, one[0], one[0].Length, output) == -1 &&
            parts.Join(other, one[1], one[1].Length, output) == -1 && parts.Join(from, two[1], two[1].Length, output) == -1 &&
            parts.Join(from, two[0], two[0].Length, output) == 1200 && parts.Join(from, one[1], one[1].Length, output) == 1200, "halves never mix");
        Check(parts.Join(from, new byte[] { 9, 0, 0 }, 3, output) == -1 && parts.Join(from, new byte[2], 2, output) == -1, "bad parts");
        Console.WriteLine("PASS friend codes, the friends list and split datagrams");
    }
}
