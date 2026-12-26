using System;
using System.Collections.Generic;
using System.Net;
using System.IO;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Encrypted by SecureLink. Keep persistent identifiers out of relayed pose traffic.
        private readonly byte[] profilePacket = new byte[92];
        // Money in this player's own save, and how much of this host's running
        // total that save has already applied. Null keeps host-only accounts.
        internal Func<Guid,(int Money,int Applied)> OwnCash;
        internal (int Money,int Applied)? JoiningCash { get; private set; }
        private readonly Dictionary<ulong, Guid> profiles = new Dictionary<ulong, Guid>();
        // Hub routes expire before profile bindings. A pose alone must not move
        // someone else's account to a new endpoint during that interval.
        private readonly Dictionary<ulong, IPEndPoint> profileRoutes = new();
        private bool AllowsHubProfileRoute(ulong id, IPEndPoint source) =>
            host != null || CampaignSeed.HasValue || !profileRoutes.TryGetValue(id, out var bound) ||
            bound.Equals(source);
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

        // Everyone who joined is present and known. True for a host on their own.
        internal bool PartyReady => routes.Count == tracks.Count && ProfilesReady;

        public bool ProfilesReady
        {
            get
            {
                if (profiles.Count == 0) return true;
                foreach (var player in routes.Keys) if (!profiles.ContainsKey(player)) return false;
                return true;
            }
        }

        // A restarted guest gets a new stream ID. Recover the same room key
        // from a local secret kept outside co-op exports and rejoin tickets.
        private byte[] HubKey(string folder, Guid profile)
        {
            string path = Path.Combine(folder,"guest.ticket.hub");
            if (!File.Exists(path))
            {
                using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                output.Write(RandomKey(32),0,32);
                output.Flush(true);
            }
            var secret = File.ReadAllBytes(path);
            if (secret.Length != 32 || Array.TrueForAll(secret,b => b == 0))
                throw new InvalidDataException("Invalid local Hub credential.");
            using var mac = new HMACSHA256(secret);
            using var input = new MemoryStream();
            using var writer = new BinaryWriter(input);
            writer.Write("RETUBED-Coop Hub registration");
            writer.Write(session);
            writer.Write(room);
            writer.Write(profile.ToByteArray());
            writer.Write(host.Address.GetAddressBytes());
            writer.Write(host.Port);
            return mac.ComputeHash(input.ToArray());
        }

        public void SetProfile(Guid profile, string folder = null)
        {
            if (profile == Guid.Empty || profiles.Count != 0 || CampaignSeed.HasValue)
                throw new InvalidOperationException("Invalid campaign profile.");
            if (host != null) routeKeys.Add(LocalId, folder == null ? RandomKey(32) : HubKey(folder,profile));
            profiles.Add(LocalId, profile);
            if (host == null)
            {
                JoiningCash = OwnCash?.Invoke(UploadScope);
                ProfileJoined?.Invoke(LocalId, profile);
            }
        }

        private void PublishProfile(long now)
        {
            if (host == null || CampaignSeed.HasValue || now < nextProfile ||
                !profiles.TryGetValue(LocalId, out var profile)) return;
            // The applied total belongs to one host save. Learn which one first.
            if (OwnCash != null && UploadScope == Guid.Empty) return;
            var cash = OwnCash?.Invoke(UploadScope);
            PosePacket.WriteHeader(profilePacket, session, room, 18, LocalId);
            profile.ToByteArray().CopyTo(profilePacket, 32);
            routeKeys[LocalId].CopyTo(profilePacket,48);
            PosePacket.Write(profilePacket,80,cash.HasValue ? 1u : 0u);
            PosePacket.Write(profilePacket,84,(uint)(cash?.Money ?? 0));
            PosePacket.Write(profilePacket,88,unchecked((uint)(cash?.Applied ?? 0)));
            Send(profilePacket, host, profilePacket.Length);
            nextProfile = now + 350;
        }

        private readonly HashSet<ulong> departed = new HashSet<ulong>();
        public bool HubClosed { get; private set; }

        // The host has left in the middle of a level.
        internal bool HostLeft { get; private set; }

        public void DisconnectHub()
        {
            if (CampaignSeed.HasValue && !Resting && host != null) return;
            ClearConversation();
            var packet = new byte[32];
            PosePacket.WriteHeader(packet, session, room, 22, LocalId);
            for (int i = 0; i < 3; i++)
                if (host == null) Broadcast(packet, 0, packet.Length);
                else Send(packet, host, packet.Length);
        }

        private bool ReceiveDisconnect(IPEndPoint source, int length)
        {
            if (!PosePacket.ReadHeader(incoming, length, session, room, 22, 32, out var id)) return false;
            if (CampaignSeed.HasValue) return host != null && id == leader && source.Equals(host) && (HostLeft = true);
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
            profileRoutes.Remove(id);
            routeKeys.Remove(id);
            plans.Remove(id);
            return true;
        }

        private bool SameHubKey(ulong id)
        {
            if (!routeKeys.TryGetValue(id,out var expected)) return false;
            int difference = 0;
            for (int i=0; i<expected.Length; i++) difference |= expected[i] ^ incoming[48+i];
            return difference == 0;
        }

        private bool ReceiveProfile(IPEndPoint source, int length)
        {
            if (host != null || profiles.Count == 0 || CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, 18, profilePacket.Length, out ulong id)) return false;
            bool active = routes.TryGetValue(id, out var endpoint);
            if (active ? !endpoint.Equals(source) : !inactive.ContainsKey(id) || !AvailableRoute(source)) return false;
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            Guid profile = new Guid(bytes);
            if (profiles.TryGetValue(id, out var current))
            {
                // The normal periodic registration can restore a timed-out Hub
                // route. Do not replace its key or re-run the account callback.
                if (profile != current || !SameHubKey(id)) return false;
                if (!active) profileRoutes[id] = source;
                return true;
            }
            if (!active || profile == Guid.Empty || profiles.Count >= 257) return false;
            var key = new byte[32];
            Array.Copy(incoming,48,key,0,key.Length);
            if (Array.TrueForAll(key, b => b == 0)) return false;
            // Allow the same campaign account back after a lost disconnect datagram.
            ulong previous = 0;
            foreach (var pair in profiles)
                if (pair.Value == profile) previous = pair.Key;
            if (previous != 0)
            {
                if (previous == LocalId || routes.ContainsKey(previous) || departed.Count >= 256 ||
                    !SameHubKey(previous)) return false;
                departed.Add(previous);
                inactive.Remove(previous);
                profiles.Remove(previous);
                profileRoutes.Remove(previous);
                routeKeys.Remove(previous);
                plans.Remove(previous);
            }
            uint own = PosePacket.Read(incoming,80), money = PosePacket.Read(incoming,84);
            if (own > 1 || money > int.MaxValue) return false;
            JoiningCash = own == 1 ? ((int)money,unchecked((int)PosePacket.Read(incoming,88))) : ((int,int)?)null;
            ProfileJoined?.Invoke(id, profile);
            routeKeys.Add(id,key);
            profileRoutes.Add(id,source);
            profiles.Add(id, profile);
            return true;
        }
    }
}
