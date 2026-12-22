using System;
using System.Collections.Generic;
using System.Text;

namespace RetubedCoop
{
    // A whole station fits in one datagram. Preserve native port and list order.
    // Personal XP rewards and Hub uploads are not part of field chip stock.
    internal sealed class VendoStock
    {
        internal const int Maximum = 1200, MaxPorts = 8, MaxItems = 64, MaxApps = 8, MaxAppBytes = 64;
        private const int Header = 41; // room envelope, station, revision, port count
        private const byte Locked = 1, Occupied = 2, Broken = 4;
        private static readonly Encoding Utf8 = new UTF8Encoding(false,true);

        internal sealed class Port
        {
            internal readonly bool Locked, Broken;
            internal readonly uint Chip;
            internal readonly int Seed;
            internal readonly IReadOnlyList<uint> Items;
            internal readonly IReadOnlyList<string> Apps;
            internal readonly int Size;

            internal Port(bool locked, uint chip = 0, int seed = 0, bool broken = false,
                uint[] items = null, string[] apps = null)
            {
                items ??= Array.Empty<uint>();
                apps ??= Array.Empty<string>();
                if (items.Length > MaxItems || apps.Length > MaxApps || Array.Exists(items,id => id == 0) ||
                    (chip == 0 && (seed != 0 || broken || items.Length != 0 || apps.Length != 0)))
                    throw new ArgumentException("Invalid VendO port.");
                Size = chip == 0 ? 1 : 11 + 4 * items.Length;
                foreach (string app in apps)
                {
                    if (string.IsNullOrWhiteSpace(app) || app.Length > MaxAppBytes ||
                        Utf8.GetByteCount(app) > MaxAppBytes || Array.Exists(app.ToCharArray(),char.IsControl))
                        throw new ArgumentException("Invalid VendO app.");
                    Size += 1 + Utf8.GetByteCount(app);
                }
                Locked = locked;
                Broken = broken;
                Chip = chip;
                Seed = seed;
                Items = Array.AsReadOnly((uint[])items.Clone());
                Apps = Array.AsReadOnly((string[])apps.Clone());
            }
        }

        internal readonly uint Station, Revision;
        internal readonly IReadOnlyList<Port> Ports;
        internal readonly int Length;

        internal VendoStock(uint station, uint revision, params Port[] ports)
        {
            if (station == 0 || revision == 0 || ports == null || ports.Length == 0 || ports.Length > MaxPorts)
                throw new ArgumentException("Invalid VendO station.");
            Length = Header;
            foreach (var port in ports)
            {
                if (port == null || Length + port.Size > Maximum)
                    throw new ArgumentException("Missing or oversized VendO stock.");
                Length += port.Size;
            }
            Station = station;
            Revision = revision;
            Ports = Array.AsReadOnly((Port[])ports.Clone());
        }

        // PoseSession owns and validates the first 32 bytes.
        internal int Write(byte[] packet)
        {
            if (packet == null || packet.Length < Length) throw new ArgumentException(nameof(packet));
            PosePacket.Write(packet,32,Station);
            PosePacket.Write(packet,36,Revision);
            packet[40] = (byte)Ports.Count;
            int at = Header;
            foreach (var port in Ports)
            {
                packet[at++] = (byte)((port.Locked ? Locked : 0) | (port.Chip != 0 ? Occupied : 0) |
                    (port.Broken ? Broken : 0));
                if (port.Chip == 0) continue;
                PosePacket.Write(packet,at,port.Chip);
                PosePacket.Write(packet,at+4,unchecked((uint)port.Seed));
                at += 8;
                packet[at++] = (byte)port.Items.Count;
                packet[at++] = (byte)port.Apps.Count;
                foreach (uint item in port.Items)
                {
                    PosePacket.Write(packet,at,item);
                    at += 4;
                }
                foreach (string app in port.Apps)
                {
                    int count = Utf8.GetBytes(app,0,app.Length,packet,at+1);
                    packet[at] = (byte)count;
                    at += 1 + count;
                }
            }
            return at;
        }

        internal static VendoStock Read(byte[] packet, int length)
        {
            if (packet == null || length <= Header || length > Maximum || length > packet.Length ||
                packet[40] == 0 || packet[40] > MaxPorts) return null;
            uint station = PosePacket.Read(packet,32), revision = PosePacket.Read(packet,36);
            if (station == 0 || revision == 0) return null;
            var ports = new Port[packet[40]];
            int at = Header;
            try
            {
                for (int i = 0; i < ports.Length; i++)
                {
                    if (at >= length) return null;
                    byte flags = packet[at++];
                    if ((flags & ~(Locked | Occupied | Broken)) != 0) return null;
                    bool locked = (flags & Locked) != 0;
                    if ((flags & Occupied) == 0)
                    {
                        if ((flags & Broken) != 0) return null;
                        ports[i] = new Port(locked);
                        continue;
                    }
                    if (length - at < 10) return null;
                    uint chip = PosePacket.Read(packet,at);
                    int seed = unchecked((int)PosePacket.Read(packet,at+4));
                    at += 8;
                    int count = packet[at++], appCount = packet[at++];
                    if (chip == 0 || count > MaxItems || appCount > MaxApps || length - at < count * 4) return null;
                    var items = new uint[count];
                    for (int j = 0; j < count; j++, at += 4) items[j] = PosePacket.Read(packet,at);
                    var apps = new string[appCount];
                    for (int j = 0; j < appCount; j++)
                    {
                        if (at >= length) return null;
                        int size = packet[at++];
                        if (size == 0 || size > MaxAppBytes || size > length - at) return null;
                        apps[j] = Utf8.GetString(packet,at,size);
                        at += size;
                    }
                    ports[i] = new Port(locked,chip,seed,(flags & Broken) != 0,items,apps);
                }
            }
            catch (ArgumentException) { return null; } // Invalid UTF-8 or invalid port contents.
            return at == length ? new VendoStock(station,revision,ports) : null;
        }
    }
}
