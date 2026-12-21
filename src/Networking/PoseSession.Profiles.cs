using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Trusted LAN only. Keep persistent identifiers out of relayed pose traffic.
        private readonly byte[] profilePacket = new byte[80];
        private readonly Dictionary<ulong, Guid> profiles = new Dictionary<ulong, Guid>();
        private long nextProfile;
        public event Action<ulong, Guid> ProfileJoined;
        internal IEnumerable<ulong> RewardGuests()
        {
            if (CampaignSeed.HasValue) return party.Keys;
            var joined = new List<ulong>();
            foreach (var id in routes.Keys)
                if (profiles.ContainsKey(id)) joined.Add(id);
            return joined;
        }

        public bool ProfilesReady
        {
            get
            {
                if (profiles.Count == 0) return true;
                foreach (var player in routes.Keys) if (!profiles.ContainsKey(player)) return false;
                return true;
            }
        }

        public void SetProfile(Guid profile)
        {
            if (profile == Guid.Empty || profiles.Count != 0 || CampaignSeed.HasValue)
                throw new InvalidOperationException("Invalid campaign profile.");
            if (host != null) routeKeys.Add(LocalId, RandomKey(32));
            profiles.Add(LocalId, profile);
            if (host == null) ProfileJoined?.Invoke(LocalId, profile);
        }

        private void PublishProfile(long now)
        {
            if (host == null || CampaignSeed.HasValue || now < nextProfile ||
                !profiles.TryGetValue(LocalId, out var profile)) return;
            PosePacket.WriteHeader(profilePacket, session, room, 18, LocalId);
            profile.ToByteArray().CopyTo(profilePacket, 32);
            routeKeys[LocalId].CopyTo(profilePacket,48);
            Send(profilePacket, host, profilePacket.Length);
            nextProfile = now + 350;
        }

        private readonly HashSet<ulong> departed = new HashSet<ulong>();
        public bool HubClosed { get; private set; }

        public void DisconnectHub()
        {
            if (CampaignSeed.HasValue) return;
            var packet = new byte[32];
            PosePacket.WriteHeader(packet, session, room, 22, LocalId);
            for (int i = 0; i < 3; i++)
                if (host == null) Broadcast(packet, 0, packet.Length);
                else Send(packet, host, packet.Length);
        }

        private bool ReceiveDisconnect(IPEndPoint source, int length)
        {
            if (CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, 22, 32, out var id)) return false;
            if (host != null) return HubClosed = true;
            if (!routes.TryGetValue(id, out var peer) || !peer.Equals(source)) return false;
            if (departed.Count >= 256) return false;
            departed.Add(id);
            routes.Remove(id);
            looks.Remove(id);
            tracks.Remove(id);
            healthStates.Remove(id);
            pings.Remove(id);
            profiles.Remove(id);
            routeKeys.Remove(id);
            plans.Remove(id);
            return true;
        }

        private bool ReceiveProfile(IPEndPoint source, int length)
        {
            if (host != null || profiles.Count == 0 || CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, 18, profilePacket.Length, out ulong id) ||
                !routes.TryGetValue(id, out var endpoint) || !endpoint.Equals(source)) return false;
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            Guid profile = new Guid(bytes);
            if (profiles.TryGetValue(id, out var current)) return current == profile;
            if (profile == Guid.Empty || profiles.Count >= 257) return false;
            // Allow the same campaign account back after a lost disconnect datagram.
            ulong previous = 0;
            foreach (var pair in profiles)
                if (pair.Value == profile) previous = pair.Key;
            if (previous != 0)
            {
                if (previous == LocalId || routes.ContainsKey(previous) || departed.Count >= 256) return false;
                departed.Add(previous);
                inactive.Remove(previous);
                profiles.Remove(previous);
                routeKeys.Remove(previous);
                plans.Remove(previous);
            }
            ProfileJoined?.Invoke(id, profile);
            var key = new byte[32];
            Array.Copy(incoming,48,key,0,key.Length);
            routeKeys.Add(id,key);
            profiles.Add(id, profile);
            return true;
        }
    }
}
