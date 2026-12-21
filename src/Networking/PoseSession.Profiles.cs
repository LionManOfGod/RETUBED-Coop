using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Trusted LAN only. Keep persistent identifiers out of relayed pose traffic.
        private readonly byte[] profilePacket = new byte[49];
        private readonly Dictionary<ulong, Guid> profiles = new Dictionary<ulong, Guid>();
        private long nextProfile;
        public event Action<ulong, Guid> ProfileJoined;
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
            profiles.Add(LocalId, profile);
            if (host == null) ProfileJoined?.Invoke(LocalId, profile);
        }

        private void PublishProfile(long now)
        {
            if (host == null || CampaignSeed.HasValue || now < nextProfile ||
                !profiles.TryGetValue(LocalId, out var profile)) return;
            PosePacket.WriteHeader(profilePacket, session, room, 18, LocalId);
            profile.ToByteArray().CopyTo(profilePacket, 32);
            Send(profilePacket, host, profilePacket.Length);
            nextProfile = now + 350;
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
            if (profile == Guid.Empty || profiles.ContainsValue(profile) || profiles.Count >= 257) return false;
            ProfileJoined?.Invoke(id, profile);
            profiles.Add(id, profile);
            return true;
        }
    }
}
