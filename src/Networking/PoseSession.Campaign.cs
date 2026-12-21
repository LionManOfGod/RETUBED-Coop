using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // An opt-in, single departure from the Hub. Keep the original control
        // room and the admitted endpoints alive through long Unity loads.
        private const int TravelSize = 48;
        private enum Travel : uint { Load = 1, Ready, Play, Reject }
        private readonly byte[] travel = new byte[TravelSize];
        private readonly Dictionary<ulong, IPEndPoint> party = new Dictionary<ulong, IPEndPoint>();
        private readonly Dictionary<ulong, uint> layouts = new Dictionary<ulong, uint>();
        private readonly HashSet<ulong> entered = new HashSet<ulong>();
        private ulong leader;
        private uint hub, layout;
        private long nextTravel, deadline;
        public bool CampaignEnabled { get; set; }
        public int? CampaignSeed { get; private set; }
        public bool Playing { get; private set; }
        public bool TravelFailed { get; private set; }

        public void StartCampaign(int seed, long now)
        {
            if (!CampaignEnabled || host != null || CampaignSeed.HasValue || routes.Count == 0 || !ProfilesReady)
                throw new InvalidOperationException("Campaign departure requires a host and connected guests.");
            foreach (var route in routes) party.Add(route.Key, route.Value);
            BeginTravel(LocalId, seed, now);
            TickTravel(now);
        }

        private void BeginTravel(ulong owner, int seed, long now)
        {
            leader = owner;
            CampaignSeed = seed;
            hub = room;
            deadline = now + 120000;
            room ^= 0x43414D50;
            tracks.Clear();
            inactive.Clear();
            routes.Clear();
            requestUntil = 0;
            pending.Clear();
            enemies.Clear();
            healthStates.Clear();
            LocalHealth = null;
            pings.Clear();
            awaitingPing = false;
            localFrame = default;
        }

        public void ConfirmLayout(uint fingerprint)
        {
            if (!CampaignSeed.HasValue || layout != 0 || fingerprint == 0)
                throw new InvalidOperationException("Unexpected campaign layout.");
            layout = fingerprint;
            nextTravel = 0;
        }

        private bool TravelPacket(IPEndPoint source, int length, long now)
        {
            if (!CampaignEnabled || !PosePacket.ReadHeader(incoming, length, session,
                CampaignSeed.HasValue ? hub : room, 9, TravelSize, out ulong id) || id == LocalId) return false;
            var phase = (Travel)PosePacket.Read(incoming, 32);
            int seed = unchecked((int)PosePacket.Read(incoming, 36));
            uint fingerprint = PosePacket.Read(incoming, 40);
            if (PosePacket.Read(incoming, 44) != 0 || (CampaignSeed.HasValue && seed != CampaignSeed.Value))
                return false;
            if (host != null)
            {
                if (CampaignSeed.HasValue && id != leader) return false;
                if (phase == Travel.Load && fingerprint == 0)
                {
                    if (!CampaignSeed.HasValue) BeginTravel(id, seed, now);
                    return true;
                }
                if (!CampaignSeed.HasValue || TravelFailed) return false;
                if (phase == Travel.Reject && !Playing) { TravelFailed = true; return true; }
                if (phase != Travel.Play || layout == 0 || fingerprint != layout) return false;
                Playing = true;
                return true;
            }
            if (!party.TryGetValue(id, out var endpoint) || !endpoint.Equals(source) ||
                phase != Travel.Ready || fingerprint == 0) return false;
            if (layouts.TryGetValue(id, out uint prior)) return prior == fingerprint;
            layouts.Add(id, fingerprint);
            nextTravel = 0;
            return true;
        }

        private void SendTravel(Travel phase, IPEndPoint endpoint)
        {
            PosePacket.WriteHeader(travel, session, hub, 9, LocalId);
            PosePacket.Write(travel, 32, (uint)phase);
            PosePacket.Write(travel, 36, unchecked((uint)CampaignSeed.Value));
            PosePacket.Write(travel, 40, phase == Travel.Load ? 0 : layout);
            Send(travel, endpoint, TravelSize);
        }

        private void TickTravel(long now)
        {
            if (!CampaignSeed.HasValue || now < nextTravel || TravelFailed) return;
            nextTravel = now + 200;
            if (!Playing && now >= deadline) TravelFailed = true;
            if (host != null)
            {
                if (!Playing && !TravelFailed && layout != 0) SendTravel(Travel.Ready, host);
                return;
            }
            if (Playing && (entered.Count == party.Count || now >= deadline)) return;
            if (layout != 0)
            {
                foreach (uint report in layouts.Values)
                    if (report != layout) TravelFailed = true;
                if (!TravelFailed && layouts.Count == party.Count) Playing = true;
            }
            foreach (var member in party)
            {
                if (entered.Contains(member.Key)) continue;
                if (TravelFailed) SendTravel(Travel.Reject, member.Value);
                else if (Playing) SendTravel(Travel.Play, member.Value);
                else if (!layouts.ContainsKey(member.Key)) SendTravel(Travel.Load, member.Value);
            }
        }
    }
}
