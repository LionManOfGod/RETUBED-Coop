using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using RetubedCoop;

static partial class Program
{
    static void GuestTicketTests()
    {
        string folder = Path.Combine(Path.GetTempPath(), "guest-ticket-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(folder, "guest.ticket");
        Guid profile = Guid.NewGuid();
        const uint build = 123;
        GuestTicket Sample() => new GuestTicket {
            Profile = profile, Session = Guid.NewGuid(), Player = ulong.MaxValue, Leader = 42,
            RouteKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray(),
            Room = 11, Layout = 12, Options = 7, Build = build, Stage = 0, Seed = int.MinValue,
            Biome = 0, Floor = 0, LevelSeed = -745, Host = "127.0.0.1", Port = 65535,
            Level = "extref://footlong.base/FacilityLevel/First"
        };
        GuestTicket Load() => GuestTicket.Read(folder, profile, build);
        void Reject(Action<GuestTicket> change)
        {
            var invalid = Sample();
            change(invalid);
            try { invalid.Save(folder); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid guest ticket accepted.");
        }
        try
        {
            GuestTicket.Clear(folder);
            Check(Load() == null && !Directory.Exists(folder), "ticket absent");
            Check(GuestTicket.ForStation(folder,build,null,false) == null && !Directory.Exists(folder),
                "offline station does not create campaign files");
            var first = Sample();
            first.Save(folder);
            var restored = Load();
            Check(restored != null && restored.Profile == first.Profile && restored.Session == first.Session &&
                restored.Player == first.Player && restored.Leader == first.Leader &&
                restored.RouteKey.SequenceEqual(first.RouteKey) && restored.Room == first.Room &&
                restored.Layout == first.Layout && restored.Options == first.Options && restored.Build == build &&
                restored.Stage == 0 && restored.Seed == first.Seed && restored.LevelSeed == first.LevelSeed &&
                restored.Biome == 0 && restored.Floor == 0 && restored.Host == first.Host &&
                restored.Level == first.Level && restored.Port == first.Port, "guest ticket round trip");
            Check(GuestTicket.Read(folder, Guid.NewGuid(), build) == null &&
                GuestTicket.Read(folder, profile, build + 1) == null, "guest ticket session compatibility");
            Check(GuestTicket.ForStation(folder,build,null,false) == null,"no guest without player identity");
            string identity = Path.Combine(folder,"player.id");
            File.WriteAllBytes(identity,profile.ToByteArray());
            Check(GuestTicket.ForStation(folder,build,null,false) == null,"station requires gameplay port");
            var station = Sample();
            station.Port = 28761;
            station.Save(folder);
            Check(GuestTicket.ForStation(folder,build,null,true)?.Player == station.Player &&
                GuestTicket.ForStation(folder,build,PrivateRoom.LoopbackTrial(),true) == null,"LAN ticket only on LAN");
            station.PrivateNetwork = true;
            station.Host = "100.64.1.3";
            station.Save(folder);
            var allowed = new PrivateRoom(System.Net.IPAddress.Parse("100.64.1.2"),"100.64.1.3");
            var missing = new PrivateRoom(System.Net.IPAddress.Parse("100.64.1.2"),"100.64.1.4");
            Check(GuestTicket.ForStation(folder,build,allowed,false) != null &&
                GuestTicket.ForStation(folder,build,missing,false) == null &&
                GuestTicket.ForStation(folder,build,allowed,true) == null &&
                GuestTicket.ForStation(folder,build,null,false) == null,"only listed private host, no LAN fallback");
            File.Delete(identity);
            first.Save(folder);
            Reject(t => t.Profile = Guid.Empty);
            Reject(t => t.Session = Guid.Empty);
            Reject(t => t.Player = t.Leader);
            Reject(t => t.Leader = 0);
            Reject(t => t.RouteKey = new byte[32]);
            Reject(t => t.RouteKey = new byte[31]);
            Reject(t => t.Stage = -1);
            Reject(t => t.Stage = 65536);
            Reject(t => t.Biome = -1);
            Reject(t => t.Floor = -1);
            Reject(t => t.Layout = 0);
            Reject(t => t.Options = 0x80000000u);
            Reject(t => t.Host = "127.1");
            Reject(t => t.Host = "::1");
            Reject(t => t.Host = "0.0.0.0");
            Reject(t => t.Host = "224.0.0.1");
            Reject(t => t.Port = 65536);
            Reject(t => t.Port = 0);
            Reject(t => t.Level = "bad\0level");
            Reject(t => t.Level = new string('a', 1025));
            Check(Load()?.Session == first.Session, "invalid write displaced good guest ticket");

            var next = Sample();
            next.Stage = 4;
            next.Biome = 2;
            next.Floor = 3;
            next.Host = "192.168.1.5";
            File.WriteAllBytes(file + ".new", new byte[5]);
            next.Save(folder);
            Check(Directory.GetFiles(folder).Length == 1 && Load()?.Session == next.Session &&
                Load().Stage == 4 && Load().Biome == 2 && Load().Floor == 3 && Load().Host == next.Host,
                "guest ticket replacement");
            byte[] valid = File.ReadAllBytes(file);
            void Dated(DateTime utc)
            {
                // Exercise the clock rules independently of the corruption check.
                byte[] data = (byte[])valid.Clone();
                BitConverter.GetBytes(utc.Ticks).CopyTo(data, 4);
                using var hash = SHA256.Create();
                hash.ComputeHash(data, 0, data.Length - 32).CopyTo(data, data.Length - 32);
                File.WriteAllBytes(file, data);
            }
            Dated(DateTime.UtcNow.AddHours(-23));
            Check(Load() != null, "premature guest ticket expiry");
            Dated(DateTime.UtcNow.AddDays(-1));
            Check(Load() == null, "expired guest ticket");
            Dated(DateTime.UtcNow.AddHours(1));
            Check(Load() == null, "future guest ticket");
            File.WriteAllBytes(file, valid.Take(valid.Length - 1).ToArray());
            Check(Load() == null, "truncated guest ticket");
            File.WriteAllBytes(file, valid.Append((byte)0).ToArray());
            Check(Load() == null, "trailing guest ticket data");
            valid[60] ^= 1;
            File.WriteAllBytes(file, valid);
            Check(Load() == null, "damaged guest ticket");
            File.WriteAllBytes(file, new byte[2049]);
            Check(Load() == null, "oversized guest ticket");
            File.WriteAllBytes(file + ".new", new byte[4]);
            GuestTicket.Clear(folder);
            GuestTicket.Clear(folder);
            Check(Load() == null && Directory.GetFiles(folder).Length == 0, "guest ticket cleanup");
            Console.WriteLine("PASS guest return ticket validation, recovery and expiry");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
