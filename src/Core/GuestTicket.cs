using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace RetubedCoop
{
    // Local guest credentials for one active facility. Never include in logs,
    // campaign backups, transit manifests or host account data.
    internal sealed class GuestTicket
    {
        public Guid Profile, Session;
        public ulong Player, Leader;
        public byte[] RouteKey;
        public uint Room, Layout, Options, Build;
        public int Stage, Seed, Biome, Floor, LevelSeed;
        public string Host, Level;
        public int Port;
        internal bool PrivateNetwork;

        private const uint Magic = 0x32544752; // RGT2
        private const int DigestSize = 32, MaxLevelBytes = 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private static string FileName(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("Campaign folder required.");
            return Path.Combine(folder, "guest.ticket");
        }

        internal bool Valid()
        {
            if (Profile == Guid.Empty || Session == Guid.Empty || Player == 0 || Leader == 0 || Player == Leader ||
                RouteKey == null || RouteKey.Length != 32 || RouteKey.All(b => b == 0) ||
                Room == 0 || Layout == 0 || Build == 0 || (Options & 0x80000000u) != 0 ||
                (uint)Stage > ushort.MaxValue || (uint)Biome > ushort.MaxValue || (uint)Floor > ushort.MaxValue ||
                Port < 1 || Port > ushort.MaxValue || !IPAddress.TryParse(Host, out var address) ||
                address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != Host) return false;
            byte first = address.GetAddressBytes()[0];
            // 240 stands for a player on Epic, who has no address.
            if (first == 0 || first >= 224 && first != 240 || string.IsNullOrWhiteSpace(Level) || Level.Length > MaxLevelBytes ||
                Level.Any(char.IsControl) || Level.Trim() != Level || Utf8.GetByteCount(Level) > MaxLevelBytes) return false;
            return true;
        }

        public void Save(string folder)
        {
            if (!Valid()) throw new InvalidDataException("Invalid guest return ticket.");
            string path = FileName(folder);
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes, Utf8, true);
            writer.Write(Magic);
            writer.Write(DateTime.UtcNow.Ticks);
            writer.Write(PrivateNetwork);
            writer.Write(Profile.ToByteArray());
            writer.Write(Session.ToByteArray());
            writer.Write(Player);
            writer.Write(Leader);
            writer.Write(RouteKey);
            writer.Write(Room);
            writer.Write(Layout);
            writer.Write(Options);
            writer.Write(Build);
            writer.Write(Stage);
            writer.Write(Seed);
            writer.Write(Biome);
            writer.Write(Floor);
            writer.Write(LevelSeed);
            writer.Write(IPAddress.Parse(Host).GetAddressBytes());
            writer.Write((ushort)Port);
            byte[] level = Utf8.GetBytes(Level);
            writer.Write((ushort)level.Length);
            writer.Write(level);
            writer.Flush();
            var payload = bytes.ToArray();
            // Detect accidental corruption. Only the live host can authorize a return.
            using var hash = SHA256.Create();
            byte[] digest = hash.ComputeHash(payload);
            Directory.CreateDirectory(folder);
            // One writer per guest profile. Discard an interrupted write before reuse.
            string temp = path + ".new";
            File.Delete(temp);
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(payload, 0, payload.Length);
                    output.Write(digest, 0, digest.Length);
                    output.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }

        public static GuestTicket Read(string folder, Guid profile, uint build)
        {
            try
            {
                string path = FileName(folder);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length <= DigestSize || stream.Length > 2048) return null;
                using var file = new BinaryReader(stream);
                int size = (int)stream.Length - DigestSize;
                byte[] payload = file.ReadBytes(size);
                using var hash = SHA256.Create();
                if (payload.Length != size || !hash.ComputeHash(payload).SequenceEqual(file.ReadBytes(DigestSize))) return null;
                using var reader = new BinaryReader(new MemoryStream(payload));
                if (reader.ReadUInt32() != Magic) return null;
                long written = reader.ReadInt64(), now = DateTime.UtcNow.Ticks;
                if (written > now || written <= now - TimeSpan.TicksPerDay) return null;
                var ticket = new GuestTicket {
                    PrivateNetwork = reader.ReadBoolean(),
                    Profile = new Guid(reader.ReadBytes(16)), Session = new Guid(reader.ReadBytes(16)),
                    Player = reader.ReadUInt64(), Leader = reader.ReadUInt64(), RouteKey = reader.ReadBytes(32),
                    Room = reader.ReadUInt32(), Layout = reader.ReadUInt32(), Options = reader.ReadUInt32(),
                    Build = reader.ReadUInt32(), Stage = reader.ReadInt32(), Seed = reader.ReadInt32(),
                    Biome = reader.ReadInt32(), Floor = reader.ReadInt32(), LevelSeed = reader.ReadInt32(),
                    Host = new IPAddress(reader.ReadBytes(4)).ToString(), Port = reader.ReadUInt16()
                };
                int count = reader.ReadUInt16();
                if (count > MaxLevelBytes || count != payload.Length - reader.BaseStream.Position) return null;
                ticket.Level = Utf8.GetString(reader.ReadBytes(count));
                return ticket.Profile == profile && ticket.Build == build && ticket.Valid() ? ticket : null;
            }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // An offline Hub must not create an identity while looking for a
        // return ticket. Also keep private addresses on their original network.
        internal static GuestTicket ForStation(string folder,uint build,PrivateRoom network,bool trial)
        {
            try
            {
                var identity = Path.Combine(folder,"player.id");
                if (!File.Exists(FileName(folder)) || !File.Exists(identity) ||
                    new FileInfo(identity).Length != 16) return null;
                var ticket = Read(folder,new Guid(File.ReadAllBytes(identity)),build);
                if (ticket == null || ticket.PrivateNetwork != (network != null) || ticket.Port != 28761)
                    return null;
                var address = IPAddress.Parse(ticket.Host);
                if (trial && !IPAddress.IsLoopback(address)) return null;
                return network == null || network.Allows(address) ? ticket : null;
            }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void Clear(string folder)
        {
            string path = FileName(folder);
            try
            {
                File.Delete(path);
                File.Delete(path + ".new");
            }
            catch (DirectoryNotFoundException) { }
        }
    }
}
