using System.Collections.Generic;
using System.Linq;

namespace RetubedCoop
{
    // Most items lie still. The host repeats their place quickly a few times, so that a lost
    // message does no harm, and then only now and then. In return it says when one is gone.
    internal sealed partial class SharedItems
    {
        private const int QuickRests = 3, QuickMs = 350, SlowMs = 1700, ForgetMs = 6000, GoneAfterMs = 250;
        private readonly Dictionary<uint, long> told = new Dictionary<uint, long>();
        private readonly List<(uint Id, long At, int Left)> vanished = new List<(uint, long, int)>();
        private readonly HashSet<uint> alive = new HashSet<uint>();
        private int listeners;
        internal static int Vanished;

        // Somebody new sees everything soon, and not all of it in one moment.
        private void Greet(long now)
        {
            int count = session.Tracks.Count;
            if (count > listeners)
                foreach (var body in bodies.Values)
                {
                    body.Rests = 0;
                    body.Refresh = System.Math.Min(body.Refresh, now + body.Lease.Id * 37 % 350);
                }
            listeners = count;
        }

        private static long NextRest(Body body, long now) =>
            now + (body.Rests++ < QuickRests ? QuickMs : SlowMs) + body.Lease.Id * 37 % 100;

        // Whatever was shown and is not here any more: stored, sold, inside something else.
        private void TellGone(long now)
        {
            if (!session.Playing) { told.Clear(); vanished.Clear(); return; }
            alive.Clear();
            foreach (var body in bodies.Values)
                if (!body.Suspended && !body.Away) { alive.Add(body.Lease.Id); if (told.ContainsKey(body.Lease.Id)) told[body.Lease.Id] = now; }
            foreach (uint id in told.Where(t => now - t.Value > GoneAfterMs).Select(t => t.Key).ToArray())
            {
                told.Remove(id);
                vanished.Add((id, now, 4));
            }
            for (int i = vanished.Count - 1; i >= 0; i--)
            {
                var entry = vanished[i];
                if (now < entry.At) continue;
                if (alive.Contains(entry.Id) || entry.Left == 0) { vanished.RemoveAt(i); continue; }
                session.PublishVanished(entry.Id);
                vanished[i] = (entry.Id, now + 150, entry.Left - 1);
            }
        }

        // An older word than the last state of the item must not take it away.
        private void Vanish(uint id, long now)
        {
            if (!session.Playing || !views.TryGetValue(id, out var view) || now - view.Seen < 100) return;
            view.Dispose();
            views.Remove(id);
            Vanished++;
        }
    }
}
