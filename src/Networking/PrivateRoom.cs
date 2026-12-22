using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    // Tailscale carries the datagrams. Never translate keypad input into an
    // arbitrary destination. Resolve it only against the launcher peer list.
    internal sealed class PrivateRoom
    {
        internal readonly IPAddress Bind;
        private readonly Dictionary<uint, IPAddress> peers = new Dictionary<uint, IPAddress>();
        private readonly HashSet<IPAddress> allowed = new HashSet<IPAddress>();

        private readonly Dictionary<string, string> names;
        internal IPAddress[] Peers => allowed.ToArray();
        internal string Name(IPAddress ip) =>
            names != null && names.TryGetValue(ip.ToString(), out var name) ? name : "Tailscale PC";

        private static uint Node(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            if (b.Length != 4 || b[0] != 100 || b[1] < 64 || b[1] > 127)
                throw new ArgumentException("Expected a Tailscale IPv4 address.");
            return (uint)(((b[1] - 64) << 16) | (b[2] << 8) | b[3]);
        }

        internal PrivateRoom(IPAddress bind, string addresses, Dictionary<string, string> names = null)
        {
            this.names = names;
            Node(bind);
            Bind = bind;
            foreach (var value in addresses.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var ip = IPAddress.Parse(value);
                if (ip.Equals(bind)) continue;
                peers[Node(ip)] = ip;
                allowed.Add(ip);
            }
            if (peers.Count == 0) throw new ArgumentException("No Tailscale peers.");
        }

        // Exercise the exact unicast discovery and filtering path without a VPN.
        private PrivateRoom()
        {
            Bind = IPAddress.Loopback;
            peers[1] = Bind;
            allowed.Add(Bind);
        }

        internal static PrivateRoom LoopbackTrial() => new PrivateRoom();
        internal bool Allows(IPAddress ip) => allowed.Contains(ip);

        internal string Code(uint selector)
        {
            if (selector < 10000 || selector > 99999) throw new ArgumentOutOfRangeException(nameof(selector));
            var node = IPAddress.IsLoopback(Bind) ? 1u : Node(Bind);
            return node.ToString("D7", CultureInfo.InvariantCulture) + selector.ToString("D5", CultureInfo.InvariantCulture);
        }

        internal bool Resolve(string digits, out IPAddress peer, out uint selector)
        {
            peer = null;
            selector = 0;
            return digits != null && digits.Length == 12 &&
                uint.TryParse(digits.Substring(0,7), NumberStyles.None, CultureInfo.InvariantCulture, out var node) &&
                uint.TryParse(digits.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out selector) &&
                selector >= 10000 && peers.TryGetValue(node, out peer);
        }

        internal static string Group(string code) => code.Substring(0,4) + " " + code.Substring(4,4) + " " + code.Substring(8);
    }
}
