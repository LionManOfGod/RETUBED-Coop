using UnityEngine;

namespace RetubedCoop
{
    // Where lag comes from, in this PC's own log and nowhere else: a line every ten seconds while people play together.
    // Slow pictures here, or packets from the host that come late.
    internal static class LagLog
    {
        private const long Every = 10000;
        private static long next;
        private static int frames, slow;
        private static float total, worst;
        private static double own;
        private static long silence, dropped;
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        internal static void Begin() => watch.Restart();
        internal static void End() => own += watch.Elapsed.TotalMilliseconds;

        internal static void Frame(PoseSession session, bool guest, int enemies, long now)
        {
            if (session == null || !session.Playing) { next = 0; return; }
            float took = Time.unscaledDeltaTime * 1000;
            if (next == 0) Clear(session, now);
            frames++;
            total += took;
            worst = Mathf.Max(worst, took);
            if (took > 25) slow++;
            if (guest) silence = System.Math.Max(silence, session.HostSilenceMs);
            if (now < next || total <= 0) return;
            Debug.Log($"[Lag] {(guest ? "guest" : "host")}: {frames * 1000 / total:F0} pictures/s, slowest {worst:F0} ms, {slow} over 25 ms, multiplayer {own / frames:F1} ms each, {enemies} enemies, {session.Tracks.Count + 1} players, " +
                (guest ? $"longest wait for the host {silence} ms, " : "") + $"lost {session.Dropped - dropped}");
            Clear(session, now);
        }

        private static void Clear(PoseSession session, long now)
        {
            next = now + Every;
            frames = slow = 0;
            total = worst = 0;
            own = 0;
            silence = 0;
            dropped = session.Dropped;
        }
    }
}
