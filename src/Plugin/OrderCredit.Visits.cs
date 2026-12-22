using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class OrderCredit
    {
        private readonly Dictionary<ulong,VisitHistory> visits = new();

        private static Vector3 VisitHead(PoseFrame frame) =>
            new Vector3(frame.Head.X,frame.Head.Y,frame.Head.Z);

        internal sealed class VisitHistory
        {
            private RemoteTrack previous;
            private uint sequence, revision;
            private long received;
            private AreaDef last;

            // Joining, reconnecting and reviving establish a baseline. Only a
            // transition between two fresh standing poses is a cooperative visit.
            internal AreaDef Observe(RemoteTrack track, long now, uint life, bool eligible)
            {
                if (!eligible || track == null || !track.Initialized || track.RestartingGuest ||
                    now - track.ReceivedAt > 250)
                {
                    previous = null;
                    return null;
                }
                bool continuous = ReferenceEquals(previous,track) && revision == life &&
                    track.ReceivedAt - received <= 250;
                if (continuous && sequence == track.Latest.Sequence) return null;
                var area = AreaController.GetAreaDef(VisitHead(track.Latest));
                bool entered = continuous && last && area && last != area;
                previous = track;
                sequence = track.Latest.Sequence;
                received = track.ReceivedAt;
                revision = life;
                last = area;
                return entered ? area : null;
            }
        }

        internal void VisitAreas(Player player, PoseSession session, long now)
        {
            if (!player || !Singleton<EventTracker>.I) return;
            foreach (var pair in squad)
            {
                var actor = pair.Value;
                if (!visits.TryGetValue(pair.Key,out var history))
                    visits.Add(pair.Key,history = new VisitHistory());
                bool eligible = !session.Parked(pair.Key) && session.CanInteract(pair.Key) &&
                    session.Tracks.TryGetValue(pair.Key,out var live) && ReferenceEquals(actor.OrderTrack,live);
                var area = history.Observe(actor.OrderTrack,now,actor.Member.InteractionRevision,eligible);
                if (area) TrackGuest(pair.Key,EventTracker.EventType.Visit,player,area);
            }
        }
    }
}
