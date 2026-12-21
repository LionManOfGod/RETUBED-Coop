using System;
using System.Net;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // This exchange authorizes loading only. It cannot replace a route,
        // activate a player or reset any of the host's replay windows.
        private const int ProbeSize = 88;
        private byte[] probe;
        private long retryProbe, probeDeadline;
        internal bool RejoinConfirmed { get; private set; }
        private bool layoutLoaded;
        internal bool RejoinLayoutVerified { get; private set; }
        internal uint AnchorSequence { get; private set; }
        internal uint AnchorTime { get; private set; }

        internal void BeginRejoin(GuestTicket ticket, long now)
        {
            if (ticket == null || host == null || !CampaignEnabled || CampaignSeed.HasValue ||
                tracks.Count != 0 || localFrame.Head.IsValid || ticket.Session != new Guid(session) ||
                ticket.Host != host.Address.ToString() || ticket.Port != host.Port ||
                ticket.Build != (room ^ 0x434F4F50u) || ticket.Layout == 0 || ticket.Room == 0 ||
                ticket.Player == 0 || ticket.Leader == 0 || ticket.Player == ticket.Leader ||
                ticket.RouteKey?.Length != 32 || (ticket.Options & SandboxOption) != 0 ||
                !profiles.TryGetValue(LocalId, out var profile) || profile != ticket.Profile)
                throw new InvalidOperationException("Guest ticket does not match this connection.");

            routeKeys.Remove(LocalId);
            profiles.Remove(LocalId);
            LocalId = ticket.Player;
            profiles.Add(LocalId, profile);
            routeKeys.Add(LocalId, (byte[])ticket.RouteKey.Clone());
            leader = ticket.Leader;
            CampaignOptions = ticket.Options;
            CampaignSeed = ticket.Seed;
            StageNumber = ticket.Stage;
            room = ticket.Room;
            layout = ticket.Layout;
            StartProbe(now);
        }

        // Loading can outlast the original level. Require a new reply for the
        // same parked pose before reconciling the guest's possessions.
        internal void CheckLoadedFacility(uint fingerprint, long now)
        {
            if (!RejoinConfirmed || layoutLoaded || TravelFailed || probe == null)
                throw new InvalidOperationException("Unexpected guest facility check.");
            if (fingerprint != layout || now >= probeDeadline)
            {
                TravelFailed = true;
                return;
            }
            layoutLoaded = true;
            StartProbe(now);
        }

        private void StartProbe(long now)
        {
            probe = new byte[ProbeSize];
            PosePacket.WriteHeader(probe, session, room, 52, LocalId);
            RandomKey(16).CopyTo(probe, 32);
            ProbeMac(probe, LocalId, leader).CopyTo(probe, 56);
            retryProbe = now;
            probeDeadline = now + 15000;
        }

        // Bind both directions to the registered profile and exact game state
        // without sending persistent profile identifiers in another datagram.
        private byte[] ProbeMac(byte[] message, ulong guest, ulong owner)
        {
            byte[] data = new byte[96];
            Buffer.BlockCopy(message, 0, data, 0, 56);
            profiles[guest].ToByteArray().CopyTo(data, 56);
            PosePacket.Write(data, 72, (uint)owner);
            PosePacket.Write(data, 76, (uint)(owner >> 32));
            PosePacket.Write(data, 80, layout);
            PosePacket.Write(data, 84, (uint)StageNumber);
            PosePacket.Write(data, 88, unchecked((uint)CampaignSeed.Value));
            PosePacket.Write(data, 92, CampaignOptions);
            using var mac = new HMACSHA256(routeKeys[guest]);
            return mac.ComputeHash(data);
        }

        private bool ProbeMatches(ulong guest, ulong owner)
        {
            byte[] expected = ProbeMac(incoming, guest, owner);
            int difference = 0;
            for (int i = 0; i < expected.Length; i++) difference |= expected[i] ^ incoming[56+i];
            return difference == 0;
        }

        private bool ProbeAnswered => layoutLoaded ? RejoinLayoutVerified : RejoinConfirmed;

        private void TickProbe(long now)
        {
            if (now >= probeDeadline) TravelFailed = true;
            if (TravelFailed || ProbeAnswered || now < retryProbe) return;
            Send(probe, host, ProbeSize);
            retryProbe = now + 500;
        }

        private bool ReceiveProbe(IPEndPoint source, int length, long now)
        {
            if (TravelFailed || Returning || Sandbox || !CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, host == null ? (byte)52 : (byte)53,
                    ProbeSize, out ulong id)) return false;
            if (host != null)
            {
                if (probe == null || ProbeAnswered || now >= probeDeadline || id != LocalId) return false;
                for (int i = 32; i < 48; i++) if (incoming[i] != probe[i]) return false;
                if (!ProbeMatches(id, leader)) return false;
                if (layoutLoaded)
                {
                    if (PosePacket.Read(incoming, 48) != AnchorSequence || PosePacket.Read(incoming, 52) != AnchorTime)
                        TravelFailed = true;
                    else RejoinLayoutVerified = true;
                    probeDeadline = now + 15000;
                    return true;
                }
                AnchorSequence = PosePacket.Read(incoming, 48);
                AnchorTime = PosePacket.Read(incoming, 52);
                RejoinConfirmed = true;
                probeDeadline = now + 120000;
                return true;
            }
            if (!Playing || !inactive.TryGetValue(id, out var track) || !party.TryGetValue(id, out var prior) ||
                (!prior.Equals(source) && !AvailableRoute(source)) || !profiles.ContainsKey(id) ||
                !routeKeys.ContainsKey(id) || !ProbeMatches(id, LocalId)) return false;
            incoming[3] = 53;
            PosePacket.Write(incoming, 48, track.Latest.Sequence);
            PosePacket.Write(incoming, 52, track.Latest.TimeMilliseconds);
            ProbeMac(incoming, id, LocalId).CopyTo(incoming, 56);
            Send(incoming, source, ProbeSize);
            return true;
        }
    }
}
