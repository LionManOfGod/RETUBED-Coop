using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Budget per guest, independent of the number of native actors.
        private const int Nearby = 16;
        private const int RotationTicks = 10;
        internal static int EnemyBudget(int count) =>
            Math.Min(count, Nearby + Math.Max(16, (count - Nearby + RotationTicks - 1) / RotationTicks));

        private readonly struct Candidate
        {
            internal readonly EnemySnapshot State;
            internal readonly float Distance;
            internal Candidate(EnemySnapshot state, TrackedPose head)
            {
                State = state;
                Distance = state.Dead ? float.PositiveInfinity : ItemLease.DistanceSquared(head, state.Links[3]);
            }
        }

        private sealed class ByDistance : IComparer<Candidate>
        {
            public int Compare(Candidate a, Candidate b)
            {
                int distance = a.Distance.CompareTo(b.Distance);
                return distance != 0 ? distance : a.State.Id.CompareTo(b.State.Id);
            }
        }

        private sealed class ById : IComparer<Candidate>
        {
            public int Compare(Candidate a, Candidate b) => a.State.Id.CompareTo(b.State.Id);
        }

        private static readonly ByDistance nearest = new ByDistance();
        private static readonly ById byId = new ById();
        private readonly List<Candidate> candidates = new List<Candidate>();

        internal void PublishEnemies(List<EnemySnapshot> actors)
        {
            if (host != null || actors.Count == 0) return;
            int budget = EnemyBudget(actors.Count);
            if (budget == actors.Count)
            {
                foreach (var actor in actors) PublishEnemy(actor);
                return;
            }

            foreach (var route in routes)
            {
                var peer = tracks[route.Key];
                var head = peer.Latest.Head;
                foreach (var actor in actors) candidates.Add(new Candidate(actor, head));
                candidates.Sort(nearest);
                // Stable IDs prevent a moving crowd or a change of registry order
                // from keeping the same distant guard at the back of the queue.
                candidates.Sort(Nearby, candidates.Count - Nearby, byId);
                int cursor = Nearby;
                while (cursor < candidates.Count && candidates[cursor].State.Id <= peer.LastRotatedEnemy) cursor++;
                for (int i = 0; i < budget; i++)
                {
                    if (cursor == candidates.Count) cursor = Nearby;
                    var state = candidates[i < Nearby ? i : cursor++].State;
                    if (i >= Nearby) peer.LastRotatedEnemy = state.Id;
                    if (state.Encode(enemyBuffer, session, room)) Send(enemyBuffer, route.Value, EnemySnapshot.Size);
                }
                candidates.Clear();
            }
        }
    }
}
