using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace RetubedCoop
{
    // Lists joinable rooms on the PCs that Tailscale already lets this one see.
    // Asks each peer directly. Nothing is broadcast or sent outside that list.
    internal sealed class RoomBrowser : IDisposable
    {
        internal sealed class Room
        {
            internal IPAddress Address;
            internal string Name;
            // Internet rooms only.
            internal string Lobby = null, Place = null;
            internal bool Open = false, Friend = false, Modded = false;
            internal string Where => string.IsNullOrEmpty(Place) ? "" : Modded ? Place + ", modded" : Place;
            internal uint Selector;
            internal int Players;
            // A server counts as one of the four, but is no player.
            internal string Count => Place != null && Place.StartsWith("Server") ? $"{Math.Max(0, Players - 1)} of {PoseSession.MaxPeers}" : $"{Players} of {PoseSession.MaxPeers + 1}";
            internal bool Compatible;
            // Why not, in a few words.
            internal string Other;
            internal uint Theirs = 0;
            internal long Seen;
        }

        internal const uint Magic = 0x314C5548;
        internal const int RequestSize = 16, ReplySize = 20;
        private const int Batch = 32, Step = 250;
        internal readonly PrivateRoom Network;
        internal readonly List<Room> Rooms = new List<Room>();
        private readonly Socket socket;
        private readonly byte[] request = new byte[RequestSize], buffer = new byte[64];
        private readonly IPAddress[] peers;
        private readonly long interval;
        private int index;
        private long next;

        internal RoomBrowser(PrivateRoom network, uint build)
        {
            Network = network;
            peers = network.Peers;
            // Large networks take several steps. Never forget a room before asking again.
            interval = Math.Max(1000, (peers.Length + Batch - 1) / Batch * Step);
            PosePacket.Write(request, 0, Magic);
            PosePacket.Write(request, 4, build);
            Array.Copy(Guid.NewGuid().ToByteArray(), 0, request, 12, 4);
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Blocking = false;
                socket.Bind(new IPEndPoint(network.Bind, 0));
            }
            catch { socket.Dispose(); throw; }
        }

        internal void Poll(long now)
        {
            if (now >= next)
            {
                int end = Math.Min(peers.Length, index + Batch);
                for (; index < end; index++)
                    try { socket.SendTo(request, new IPEndPoint(peers[index], HubDiscovery.Port)); }
                    catch (SocketException error) when (DatagramErrors.Transient(error.SocketErrorCode)) { }
                next = now + Step;
                if (index == peers.Length)
                {
                    index = 0;
                    next = now + Math.Max(Step, interval - (peers.Length - 1) / Batch * Step);
                }
            }
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            // Closed ports answer too, so allow for a full batch of them.
            for (int i = 0; i < 2 * Batch && socket.Poll(0, SelectMode.SelectRead); i++)
            {
                int n;
                try { n = socket.ReceiveFrom(buffer, ref sender); }
                catch (SocketException e) when (DatagramErrors.DroppableReceive(e.SocketErrorCode)) { continue; }
                var peer = (IPEndPoint)sender;
                if (n != ReplySize || peer.Port != HubDiscovery.Port || !Network.Allows(peer.Address) ||
                    PosePacket.Read(buffer, 0) != Magic || PosePacket.Read(buffer, 12) != PosePacket.Read(request, 12)) continue;
                bool compatible = PosePacket.Read(buffer, 4) == PosePacket.Read(request, 4);
                uint selector = PosePacket.Read(buffer, 8), players = PosePacket.Read(buffer, 16);
                if (compatible && (selector < 10000 || selector > 99999 || players < 1 || players > PoseSession.MaxPeers)) continue;
                var room = Rooms.Find(r => r.Address.Equals(peer.Address));
                if (room == null) Rooms.Add(room = new Room { Address = peer.Address, Name = Network.Name(peer.Address) });
                room.Selector = compatible ? selector : 0;
                room.Players = compatible ? (int)players : 0;
                room.Compatible = compatible;
                room.Other = compatible ? null : Differs(PosePacket.Read(request, 4), PosePacket.Read(buffer, 4), false);
                room.Seen = now;
            }
            Rooms.RemoveAll(r => now - r.Seen > 3 * interval + 500);
        }

        // Versions of this mod with the same number here and the same protocol can play together. Raise it when they cannot
        // although no packet changed: maps, loot or squads that every PC works out by itself, or what is written into a
        // word channel. The release script asks each time.
        internal const int Together = 1;

        // The mod in the lower half, the game in the upper one.
        internal static uint Build(string mod, string game)
        {
            uint Half(string text)
            {
                uint hash = 2166136261;
                foreach (char ch in text) hash = unchecked((hash ^ ch) * 16777619);
                return (hash ^ hash >> 16) & 0xFFFF;
            }
            return Half(game) << 16 | Half(mod);
        }

        internal static string Differs(uint own, uint theirs, bool whole)
        {
            bool mod = (own & 0xFFFF) != (theirs & 0xFFFF);
            return mod ? whole ? "They have another Multiplayer version. Update both and restart RETUBED." : "Other Multiplayer version" :
                whole ? "They have another RETUBED version. Update RETUBED on both PCs." : "Other RETUBED version";
        }

        // Host side. Another build learns only that it cannot join.
        internal static byte[] Answer(byte[] query, uint build, uint selector, int players)
        {
            var reply = new byte[ReplySize];
            PosePacket.Write(reply, 0, Magic);
            PosePacket.Write(reply, 4, build);
            Array.Copy(query, 12, reply, 12, 4);
            if (PosePacket.Read(query, 4) != build) return reply;
            PosePacket.Write(reply, 8, selector);
            PosePacket.Write(reply, 16, (uint)players);
            return reply;
        }

        public void Dispose() => socket.Dispose();
    }
}
