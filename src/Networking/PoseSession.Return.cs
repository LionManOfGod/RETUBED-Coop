using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // The new Hub session isolates the next run from delayed facility and Hub packets.
        private readonly HashSet<ulong> returnReceipts = new HashSet<ulong>();
        private long nextReturn, returnDeadline;
        public Guid ReturnSession { get; private set; }
        public bool Returning => ReturnSession != Guid.Empty;
        public IPEndPoint HostEndpoint => host;

        public bool Extracted { get; private set; }

        public bool EndWipedRun(long now) => EndRun(now, false);

        private bool EndRun(long now, bool extracted)
        {
            if (host != null || !Playing || Returning) return false;
            foreach (ulong id in party.Keys) TellTally(id);
            BeginReturn(raidKey != Guid.Empty && Raid ? raidKey : Guid.NewGuid(), now, extracted);
            TickReturn(now);
            return true;
        }

        private void BeginReturn(Guid key, long now, bool extracted)
        {
            ClearConversation();
            RemoveAbsentAtExit(now);
            Extracted = extracted;
            ReturnSession = key;
            Playing = false;
            ForgetTransfers();
            // A guest who is still running answers from the scoreboard. Do not
            // keep the room closed for one who has gone.
            returnDeadline = now + 30000;
            nextReturn = 0;
            exitUntil = 0;
            pending.Clear();
            ResetRest();
            finals.Clear();
            foreach (var member in party) finals[member.Key] = member.Value;
            foreach (var member in released) finals[member.Key] = member.Value.To;
        }

        public bool CanReopenHub(long now) => Returning &&
            (host != null || returnReceipts.Count == party.Count || now >= returnDeadline);

        private void TickReturn(long now)
        {
            if (now < nextReturn) return;
            nextReturn = now + 200;
            PosePacket.WriteHeader(travel, session, room, host != null ? (byte)24 : Extracted ? (byte)26 : (byte)23, LocalId);
            ReturnSession.ToByteArray().CopyTo(travel, 32);
            if (host != null) Send(travel, host, TravelSize);
            else foreach (var peer in party)
                if (!returnReceipts.Contains(peer.Key)) Send(travel, peer.Value, TravelSize);
        }

        private bool ReceiveReturn(IPEndPoint source, int length, long now)
        {
            // The last Play datagram can be lost even though this guest confirmed the map.
            bool awaitingPlay = host != null && CampaignSeed.HasValue && layout != 0 && !TravelFailed;
            bool extracted = incoming[3] == 26;
            if ((!Playing && !Returning && !awaitingPlay) || !PosePacket.ReadHeader(incoming, length, session, room,
                host == null ? (byte)24 : extracted ? (byte)26 : (byte)23, TravelSize, out var senderId)) return false;
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            var key = new Guid(bytes);
            if (host == null)
            {
                if (ConfirmRelease(senderId, source, key)) return true;
                if (!Returning || key != ReturnSession || !party.TryGetValue(senderId, out var endpoint) ||
                    !endpoint.Equals(source)) return false;
                returnReceipts.Add(senderId);
                return true;
            }
            if (senderId != leader || key == Guid.Empty || (Returning && (key != ReturnSession || extracted != Extracted))) return false;
            if (!Returning) BeginReturn(key, now, extracted);
            TickReturn(now);
            return true;
        }
    }
}
