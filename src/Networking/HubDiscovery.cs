using System;
using System.Net;
using System.Net.Sockets;

namespace RetubedCoop
{
    // Room codes select a session on a trusted IPv4 LAN. They do not authenticate peers.
    internal sealed class HubDiscovery : IDisposable
    {
        private readonly Socket socket;
        private readonly byte[] request = new byte[16], reply = new byte[32], buffer = new byte[64];
        private readonly byte[] incompatible = new byte[32];
        public bool BuildMismatch { get; private set; }
        internal int Players { get; set; } = 1;
        private readonly bool hosting;
        private readonly IPEndPoint destination;
        private long next;
        private readonly PrivateRoom network;
        public const int Port = 28762;
        public HubDiscovery(IPAddress bind, uint build, uint code, Guid session, PrivateRoom network = null, IPAddress target = null)
        {
            hosting = session != Guid.Empty;
            this.network = network;
            if (network != null && (!network.Bind.Equals(bind) || (!hosting && !network.Allows(target))))
                throw new ArgumentException("Unknown private room endpoint.");
            destination = new IPEndPoint(network != null ? target ?? bind :
                IPAddress.IsLoopback(bind) ? IPAddress.Loopback : IPAddress.Broadcast, Port);
            PosePacket.Write(request, 0, 0x31425548);
            PosePacket.Write(request, 4, build);
            PosePacket.Write(request, 8, code);
            if (hosting) session.ToByteArray().CopyTo(reply, 16);
            else Array.Copy(Guid.NewGuid().ToByteArray(), 0, request, 12, 4);
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Blocking = false;
                socket.EnableBroadcast = !hosting && network == null;
                socket.Bind(new IPEndPoint(bind, hosting ? Port : 0));
            }
            catch { socket.Dispose(); throw; }
        }

        private void Send(byte[] bytes, IPEndPoint target)
        {
            // The guest probes again at the existing 600 ms interval.
            try { socket.SendTo(bytes, target); }
            catch (SocketException error) when (DatagramErrors.Transient(error.SocketErrorCode)) { }
        }

        public IPEndPoint Poll(long now, out Guid id)
        {
            id = Guid.Empty;
            if (!hosting && now >= next)
            {
                next = now + 600;
                Send(request, destination);
            }
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            for (int i = 0; i < 16 && socket.Poll(0, SelectMode.SelectRead); i++)
            {
                int n;
                try { n = socket.ReceiveFrom(buffer, ref sender); }
                catch (SocketException e) when (DatagramErrors.DroppableReceive(e.SocketErrorCode)) { continue; }
                var peer = (IPEndPoint)sender;
                if (network != null && (!network.Allows(peer.Address) ||
                    (!hosting && !peer.Address.Equals(destination.Address)))) continue;
                // Only a Tailscale host lists its room, and only for its known peers.
                if (hosting && network != null && n == RoomBrowser.RequestSize && PosePacket.Read(buffer, 0) == RoomBrowser.Magic)
                {
                    Send(RoomBrowser.Answer(buffer, PosePacket.Read(request, 4), PosePacket.Read(request, 8), Players), peer);
                    continue;
                }
                if (n != (hosting ? request.Length : reply.Length) ||
                    PosePacket.Read(buffer, 0) != PosePacket.Read(request, 0) ||
                    PosePacket.Read(buffer, 8) != PosePacket.Read(request, 8)) continue;
                bool compatible = PosePacket.Read(buffer, 4) == PosePacket.Read(request, 4);
                if (hosting)
                {
                    // Echo the probe nonce with our build. Only compatible peers get the session ID.
                    var response = compatible ? reply : incompatible;
                    Array.Copy(request, response, 12);
                    Array.Copy(buffer, 12, response, 12, 4);
                    Send(response, peer);
                }
                else if (peer.Port == Port && PosePacket.Read(buffer, 12) == PosePacket.Read(request, 12))
                {
                    if (!compatible)
                    {
                        // LAN room codes can collide. Keep listening for a compatible host.
                        BuildMismatch = true;
                        continue;
                    }
                    var key = new byte[16];
                    Array.Copy(buffer, 16, key, 0, 16);
                    id = new Guid(key);
                    if (id != Guid.Empty) return new IPEndPoint(peer.Address, 28761);
                }
            }
            return null;
        }
        public void Dispose() => socket.Dispose();
    }
}
