using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace RetubedCoop
{
    // Finds a room and proves both sides know its code before the host hands
    // over the session key. The code itself never leaves either PC here.
    //   guest: hello (public value) -> host: offer (public value)
    //   guest: proof                -> host: accept (proof, hidden session key)
    // The guest proves itself first, so the host can count wrong guesses.
    internal sealed class HubDiscovery : IDisposable
    {
        public const int Port = 28762;
        internal const uint Magic = 0x32425548;
        internal const int MaxFailures = 100;
        private const uint Hello = 1, Offer = 2, Proof = 3, Accept = 4, Mismatch = 5;
        private const int Head = 28, Named = Head + RoomExchange.NonceSize, Retry = 600,
            MaxPending = 8, MaxWorking = 2, ExpiresMs = 15000;

        private sealed class Peer
        {
            internal IPEndPoint Address;
            internal byte[] GuestNonce, HostNonce, Reply;
            internal Task<(byte[] Public, RoomExchange.Keys Keys)> Work;
            internal long Started, Next;
            internal bool Accepted;
        }

        private readonly Socket socket;
        private readonly byte[] buffer = new byte[512], session;
        private readonly uint build, code;
        private readonly bool hosting;
        private readonly IPEndPoint destination;
        private readonly PrivateRoom network;
        private readonly List<Peer> peers = new List<Peer>();
        private readonly byte[] nonce;
        private readonly Task<RoomExchange> own;
        private long next;
        public bool BuildMismatch { get; private set; }
        internal int Players { get; set; } = 1;
        // Wrong codes received by this host. The room stops answering at the limit.
        internal int Failures { get; private set; }
        internal bool Locked => Failures >= MaxFailures;

        public HubDiscovery(IPAddress bind, uint build, uint code, Guid session, PrivateRoom network = null, IPAddress target = null)
        {
            hosting = session != Guid.Empty;
            this.network = network;
            this.build = build;
            this.code = code;
            if (network != null && (!network.Bind.Equals(bind) || (!hosting && !network.Allows(target))))
                throw new ArgumentException("Unknown private room endpoint.");
            destination = new IPEndPoint(network != null ? target ?? bind :
                IPAddress.IsLoopback(bind) ? IPAddress.Loopback : IPAddress.Broadcast, Port);
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Blocking = false;
                socket.EnableBroadcast = !hosting && network == null;
                socket.Bind(new IPEndPoint(bind, hosting ? Port : 0));
            }
            catch { socket.Dispose(); throw; }
            if (hosting) this.session = session.ToByteArray();
            else
            {
                nonce = RoomExchange.Random(RoomExchange.NonceSize);
                own = Task.Run(() => new RoomExchange(build, code, nonce));
            }
        }

        private void Send(byte[] bytes, IPEndPoint target)
        {
            // The guest repeats its last message, and the host answers again.
            try { socket.SendTo(bytes, target); }
            catch (SocketException error) when (DatagramErrors.Transient(error.SocketErrorCode)) { }
        }

        private byte[] Message(uint type, byte[] guest, params byte[][] parts)
        {
            int size = Head;
            foreach (var part in parts) size += part.Length;
            var bytes = new byte[size];
            PosePacket.Write(bytes, 0, Magic);
            PosePacket.Write(bytes, 4, build);
            PosePacket.Write(bytes, 8, type);
            guest.CopyTo(bytes, 12);
            size = Head;
            foreach (var part in parts) { part.CopyTo(bytes, size); size += part.Length; }
            return bytes;
        }

        private byte[] Slice(int offset, int length)
        {
            var part = new byte[length];
            Array.Copy(buffer, offset, part, 0, length);
            return part;
        }

        private static bool Ready(Peer peer) => peer.Work.Status == TaskStatus.RanToCompletion && peer.Work.Result.Keys != null;

        public IPEndPoint Poll(long now, out Guid id)
        {
            id = Guid.Empty;
            if (hosting) peers.RemoveAll(peer => now - peer.Started > ExpiresMs);
            else Ask(now);
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            for (int i = 0; i < 16 && socket.Poll(0, SelectMode.SelectRead); i++)
            {
                int n;
                try { n = socket.ReceiveFrom(buffer, ref sender); }
                catch (SocketException e) when (DatagramErrors.DroppableReceive(e.SocketErrorCode)) { continue; }
                var source = (IPEndPoint)sender;
                if (network != null && (!network.Allows(source.Address) ||
                    (!hosting && !source.Address.Equals(destination.Address)))) continue;
                // Only a Tailscale host lists its room, and only for its known peers.
                if (hosting && network != null && n == RoomBrowser.RequestSize && PosePacket.Read(buffer, 0) == RoomBrowser.Magic)
                {
                    if (!Locked) Send(RoomBrowser.Answer(buffer, build, code, Players), source);
                    continue;
                }
                if (n < Head || PosePacket.Read(buffer, 0) != Magic) continue;
                if (hosting) Answer(source, n, now);
                else if (source.Port == Port && RoomExchange.Same(nonce, buffer, 12, nonce.Length) && Receive(source, n, now, out id))
                    return new IPEndPoint(source.Address, 28761);
            }
            return null;
        }

        private void Answer(IPEndPoint source, int length, long now)
        {
            if (Locked) return;
            uint type = PosePacket.Read(buffer, 8);
            var guest = Slice(12, RoomExchange.NonceSize);
            if (type == Hello && length == Head + RoomExchange.PublicSize)
            {
                if (PosePacket.Read(buffer, 4) != build) { Send(Message(Mismatch, guest), source); return; }
                var peer = peers.Find(p => p.Address.Equals(source) && RoomExchange.Same(p.GuestNonce, guest, 0, guest.Length));
                if (peer != null)
                {
                    if (Ready(peer)) Send(Message(Offer, guest, peer.HostNonce, peer.Work.Result.Public), source);
                    return;
                }
                if (peers.Count >= MaxPending || peers.FindAll(p => !p.Work.IsCompleted).Count >= MaxWorking) return;
                var remote = Slice(Head, RoomExchange.PublicSize);
                var host = RoomExchange.Random(RoomExchange.NonceSize);
                peers.Add(new Peer {
                    Address = source, GuestNonce = guest, HostNonce = host, Started = now,
                    Work = Task.Run(() => {
                        var exchange = new RoomExchange(build, code, guest);
                        return (exchange.Public, exchange.Agree(remote, host, true));
                    })
                });
            }
            else if (type == Proof && length == Named + RoomExchange.TagSize && PosePacket.Read(buffer, 4) == build)
            {
                var peer = peers.Find(p => p.Address.Equals(source) && RoomExchange.Same(p.GuestNonce, guest, 0, guest.Length) &&
                    RoomExchange.Same(p.HostNonce, buffer, Head, RoomExchange.NonceSize));
                if (peer == null || !Ready(peer)) return;
                var keys = peer.Work.Result.Keys;
                if (!RoomExchange.Same(keys.GuestProof(), buffer, Named, RoomExchange.TagSize))
                {
                    // One guess per exchange. Another needs a fresh hello.
                    peers.Remove(peer);
                    Failures++;
                    return;
                }
                if (!peer.Accepted)
                {
                    var hidden = keys.Mask(session);
                    peer.Reply = Message(Accept, guest, peer.HostNonce, hidden, keys.HostProof(hidden));
                    peer.Accepted = true;
                }
                Send(peer.Reply, source);
            }
        }

        private void Ask(long now)
        {
            if (own.Status != TaskStatus.RanToCompletion) return;
            if (now >= next)
            {
                next = now + Retry;
                Send(Message(Hello, nonce, own.Result.Public), destination);
            }
            foreach (var peer in peers)
            {
                if (!Ready(peer) || now < peer.Next) continue;
                peer.Next = now + Retry;
                Send(Message(Proof, nonce, peer.HostNonce, peer.Work.Result.Keys.GuestProof()), peer.Address);
            }
        }

        private bool Receive(IPEndPoint source, int length, long now, out Guid id)
        {
            id = Guid.Empty;
            uint type = PosePacket.Read(buffer, 8);
            if (type == Mismatch && length == Head)
            {
                // LAN rooms share this port. Keep listening for a compatible host.
                BuildMismatch |= PosePacket.Read(buffer, 4) != build;
                return false;
            }
            if (PosePacket.Read(buffer, 4) != build || length < Named) return false;
            var peer = peers.Find(p => p.Address.Equals(source) && RoomExchange.Same(p.HostNonce, buffer, Head, RoomExchange.NonceSize));
            if (type == Offer && length == Named + RoomExchange.PublicSize)
            {
                // Each answer lets a stranger test one code, so allow only a few.
                if (peer != null || peers.Count >= MaxPending || own.Status != TaskStatus.RanToCompletion) return false;
                var host = Slice(Head, RoomExchange.NonceSize);
                var remote = Slice(Named, RoomExchange.PublicSize);
                var exchange = own.Result;
                peers.Add(new Peer {
                    Address = source, HostNonce = host, Started = now,
                    Work = Task.Run(() => (exchange.Public, exchange.Agree(remote, host, false)))
                });
                return false;
            }
            if (type != Accept || length != Named + 16 + RoomExchange.TagSize || peer == null || !Ready(peer)) return false;
            var hidden = Slice(Named, 16);
            var keys = peer.Work.Result.Keys;
            if (!RoomExchange.Same(keys.HostProof(hidden), buffer, Named + 16, RoomExchange.TagSize)) return false;
            id = new Guid(keys.Mask(hidden));
            return id != Guid.Empty;
        }

        public void Dispose() => socket.Dispose();
    }
}
