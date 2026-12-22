using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Private Hub registration supplies an ephemeral key, never relayed to
        // the other guests. The initial registration assumes a trusted LAN.
        private readonly Dictionary<ulong,byte[]> routeKeys = new();
        private readonly Dictionary<ulong,RouteCheck> checks = new();
        private readonly byte[] routePacket = new byte[64];
        private long nextRenewal;
        internal int RouteChanges { get; private set; }

        // Capture only a confirmed facility. A ticket identifies a candidate for
        // rejoin and never authorizes a route change on its own.
        internal GuestTicket CaptureGuestTicket(uint build, int biome, int floor, string level, int levelSeed)
        {
            if (host == null || !Playing || Returning || Sandbox || TravelFailed || !CampaignSeed.HasValue ||
                layout == 0 || !profiles.TryGetValue(LocalId, out var profile) ||
                !routeKeys.TryGetValue(LocalId, out var key)) return null;
            return new GuestTicket {
                PrivateNetwork = network != null,
                Profile = profile, Session = new Guid(session), Player = LocalId, Leader = leader,
                RouteKey = (byte[])key.Clone(), Host = host.Address.ToString(), Port = host.Port,
                Room = room, Layout = layout, Options = CampaignOptions, Build = build,
                Stage = StageNumber, Seed = CampaignSeed.Value, Biome = biome, Floor = floor,
                Level = level, LevelSeed = levelSeed
            };
        }

        private sealed class RouteCheck
        {
            internal IPEndPoint Candidate;
            internal byte[] Expected;
            internal long Sent;
        }

        private static byte[] RandomKey(int length)
        {
            var bytes = new byte[length];
            using var generator = RandomNumberGenerator.Create();
            generator.GetBytes(bytes);
            return bytes;
        }

        private static byte[] RouteProof(byte[] key, byte[] challenge)
        {
            using var mac = new HMACSHA256(key);
            return mac.ComputeHash(challenge,0,48);
        }

        private bool AvailableRoute(IPEndPoint source) =>
            !party.ContainsValue(source) && !routes.ContainsValue(source);

        internal long LastRouteAttempt(ulong id) => checks.TryGetValue(id,out var check) ? check.Sent : 0;

        private void ChallengeRoute(ulong id, IPEndPoint source, uint sequence, long now)
        {
            if (!inactive.TryGetValue(id,out var track) || !routeKeys.TryGetValue(id,out var key) ||
                unchecked((int)(sequence-track.Latest.Sequence)) <= 0 || !AvailableRoute(source) ||
                (checks.TryGetValue(id,out var pending) && now-pending.Sent < 750)) return;
            PosePacket.WriteHeader(routePacket,session,room,48,id);
            RandomKey(16).CopyTo(routePacket,32);
            checks[id] = new RouteCheck { Candidate=source, Expected=RouteProof(key,routePacket), Sent=now };
            Send(routePacket,source,48);
        }

        private bool ReceiveRoute(IPEndPoint source, int length, long now)
        {
            if (!Playing && !restoringAnchor) return false;
            if (host != null)
            {
                if (!PosePacket.ReadHeader(incoming,length,session,room,48,48,out var owner) ||
                    owner != LocalId || !routeKeys.TryGetValue(owner,out var key)) return false;
                PosePacket.WriteHeader(routePacket,session,room,49,owner);
                RouteProof(key,incoming).CopyTo(routePacket,32);
                Send(routePacket,host,routePacket.Length);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming,length,session,room,49,routePacket.Length,out var id) ||
                !checks.TryGetValue(id,out var check) || !source.Equals(check.Candidate) ||
                now-check.Sent >= 750 || !inactive.TryGetValue(id,out var track) || !AvailableRoute(source)) return false;
            int difference = 0;
            for (int i=0; i<check.Expected.Length; i++) difference |= check.Expected[i] ^ incoming[32+i];
            if (difference != 0) return false;
            checks.Remove(id);
            party[id] = source;
            RouteChanges++;
            track.NextResume = 0;
            track.ResumedThrough = null;
            track.RestartingGuest = false;
            track.RestartReceipt = null;
            return true;
        }

        // Reopen a stalled guest socket without discarding session, tracking,
        // extraction or wallet state. Keep the old socket if binding fails.
        private bool RenewRoute(long now)
        {
            if (host == null || !Playing || !routeKeys.ContainsKey(LocalId) || now < nextRenewal ||
                !inactive.TryGetValue(leader,out var track) || now-track.ReceivedAt < 6000) return false;
            nextRenewal = now + 15000;
            Socket replacement = null;
            try
            {
                replacement = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                replacement.Blocking = false;
                replacement.Bind(new IPEndPoint(LocalEndpoint.Address,0));
            }
            catch (SocketException)
            {
                replacement?.Dispose();
                return false;
            }
            var previous = socket;
            socket = replacement;
            previous.Dispose();
            RouteChanges++;
            return true;
        }
    }
}
