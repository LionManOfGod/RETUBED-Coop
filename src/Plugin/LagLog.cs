using UnityEngine;

namespace RetubedCoop
{
    // How long each step of getting into a level took, in one line of the log.
    internal static class Loading
    {
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        private static readonly System.Text.StringBuilder steps = new System.Text.StringBuilder();
        private static string last;
        private static long since;

        internal static void Start() { watch.Restart(); steps.Clear(); last = null; since = 0; }
        internal static void Step(string name)
        {
            if (!watch.IsRunning || name == last) return;
            last = name;
            long now = watch.ElapsedMilliseconds;
            steps.Append($"{name} {(now - since) / 1000f:F1} s, ");
            since = now;
        }
        internal static void Done()
        {
            if (!watch.IsRunning) return;
            Step("the others");
            watch.Stop();
            Debug.Log($"[Loading] {steps}together {watch.ElapsedMilliseconds / 1000f:F1} s.");
        }
    }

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

        // What this mod did in the last picture, and which part of it took longest.
        private static double part, longest, spent;
        private static string slowest = "";
        private static int collected, told, steps, before;
        internal static bool Trial;

        internal static void Begin() { watch.Restart(); part = longest = 0; slowest = ""; }
        internal static void End() { spent = watch.Elapsed.TotalMilliseconds; own += spent; }
        internal static void Fixed() => before++;

        // Everything since the last call belongs to this part.
        internal static void Step(string name)
        {
            double now = watch.Elapsed.TotalMilliseconds;
            if (Trial && now - part > 15) Debug.Log($"[Hitch] {name} took {now - part:F0} ms.");
            if (now - part > longest) { longest = now - part; slowest = name; }
            part = now;
        }

        // Called before the parts of this picture begin, so it speaks about the one before.
        internal static void Hitch(bool playing)
        {
            float took = Time.unscaledDeltaTime * 1000;
            int now = System.GC.CollectionCount(0);
            if (playing && took > (Trial ? 60 : 150) && told < (Trial ? 200 : 40))
            {
                told++;
                Debug.Log($"[Hitch] {took:F0} ms, multiplayer {spent:F0} ms, most of it {slowest} {longest:F0} ms, memory cleaned {now - collected} times, {steps} physics steps.{(Trial ? HitchTrial.Tell() : "")}");
            }
            collected = now;
            steps = before;
            before = 0;
        }

        internal static void Frame(PoseSession session, bool guest, int enemies, long now)
        {
            if (session == null || !session.Playing) { next = 0; return; }
            float took = Time.unscaledDeltaTime * 1000;
            if (next == 0) { Loading.Done(); Clear(session, now); }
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
