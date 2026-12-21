using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // The new Hub session isolates the next run from delayed facility and Hub packets.
        private readonly HashSet<ulong> wipeReceipts = new HashSet<ulong>();
        private long nextWipe, wipeDeadline;
        public Guid ReturnSession { get; private set; }
        public bool Returning => ReturnSession != Guid.Empty;
        public IPEndPoint HostEndpoint => host;

        public bool EndWipedRun(long now)
        {
            if (host != null || !Playing || Returning) return false;
            BeginWipe(Guid.NewGuid(), now);
            TickWipe(now);
            return true;
        }

        private void BeginWipe(Guid key, long now)
        {
            ReturnSession = key;
            Playing = false;
            wipeDeadline = now + 120000;
            nextWipe = 0;
            exitUntil = 0;
            pending.Clear();
        }

        public bool CanReopenHub(long now) => Returning &&
            (host != null || wipeReceipts.Count == party.Count || now >= wipeDeadline);

        private void TickWipe(long now)
        {
            if (now < nextWipe) return;
            nextWipe = now + 200;
            PosePacket.WriteHeader(travel, session, room, host == null ? (byte)23 : (byte)24, LocalId);
            ReturnSession.ToByteArray().CopyTo(travel, 32);
            if (host != null) Send(travel, host, TravelSize);
            else foreach (var peer in party)
                if (!wipeReceipts.Contains(peer.Key)) Send(travel, peer.Value, TravelSize);
        }

        private bool ReceiveWipe(IPEndPoint source, int length, long now)
        {
            // The last Play datagram can be lost even though this guest confirmed the map.
            bool awaitingPlay = host != null && CampaignSeed.HasValue && layout != 0 && !TravelFailed;
            if ((!Playing && !Returning && !awaitingPlay) || !PosePacket.ReadHeader(incoming, length, session, room,
                host == null ? (byte)24 : (byte)23, TravelSize, out var senderId)) return false;
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            var key = new Guid(bytes);
            if (host == null)
            {
                if (!Returning || key != ReturnSession || !party.TryGetValue(senderId, out var endpoint) ||
                    !endpoint.Equals(source)) return false;
                wipeReceipts.Add(senderId);
                return true;
            }
            if (senderId != leader || key == Guid.Empty || (Returning && key != ReturnSession)) return false;
            if (!Returning) BeginWipe(key, now);
            TickWipe(now);
            return true;
        }
    }
}
