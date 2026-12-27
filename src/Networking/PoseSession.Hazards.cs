using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // The sender can only report its own scripted death. The host owns
        // the life transition and acknowledges it via normal health snapshots.
        private readonly byte[] hazard = new byte[36];
        private long hazardUntil, nextHazard;
        internal Func<ulong,uint,bool> ApplyHazard;
        internal bool AwaitingHazard => hazardUntil != 0;

        internal void ReportHazard(long now)
        {
            if (host == null || Returning || AwaitingHazard || (CampaignSeed.HasValue && !Playing) ||
                (LocalHealth.HasValue && LocalHealth.Value.Phase != Life.Standing)) return;
            hazardUntil = now + 2500;
            nextHazard = now;
            RetryHazard(now);
        }

        // Guest, down in the Hub or on a range: the host makes them stand again, and they come out of a spawner.
        private const uint RespawnMark = uint.MaxValue;
        internal Func<ulong,bool> RespawnAsked;
        private long nextRespawn;
        internal void AskRespawn(long now)
        {
            if (host == null || CampaignSeed.HasValue && !(Sandbox && Playing) || LocalHealth?.Phase != Life.Down || now < nextRespawn) return;
            nextRespawn = now + 100;
            PosePacket.WriteHeader(hazard, session, room, 43, LocalId);
            PosePacket.Write(hazard, 32, RespawnMark);
            Send(hazard, host, hazard.Length);
        }

        private void RetryHazard(long now)
        {
            if (!AwaitingHazard) return;
            if (now >= hazardUntil || (LocalHealth.HasValue && LocalHealth.Value.Phase != Life.Standing))
            {
                hazardUntil = 0;
                return;
            }
            if (!LocalHealth.HasValue || now < nextHazard) return;
            PosePacket.WriteHeader(hazard, session, room, 43, LocalId);
            PosePacket.Write(hazard, 32, LocalHealth.Value.Revision);
            Send(hazard, host, hazard.Length);
            nextHazard = now + 100;
        }

        private bool ReceiveHazard(IPEndPoint source, int length, long now)
        {
            if (host != null || !PosePacket.ReadHeader(incoming, length, session, room, 43, hazard.Length, out var id) ||
                !routes.TryGetValue(id, out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 500) return false;
            uint revision = PosePacket.Read(incoming, 32);
            if (revision == RespawnMark) return (!CampaignSeed.HasValue || Sandbox && Playing) && RespawnAsked?.Invoke(id) == true;
            return ApplyHazard?.Invoke(id, revision) == true;
        }
    }
}
