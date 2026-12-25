namespace RetubedCoop
{
    // Host, in a raid against strangers: does a player move in a way the game allows?
    // Sprinting is 5 m/s, and slowness of the network must never look like cheating, so
    // the limits are wide. They catch flying across the map, not a slightly faster walk.
    internal sealed class MotionCheck
    {
        internal const float MostJump = 25, MostRun = 80;
        private const long WindowMs = 4000, ForgiveMs = 60000;
        internal const int Most = 3;
        private float x, y, z, run;
        private long at, windowAt, struckAt;
        internal int Strikes { get; private set; }
        internal float Worst { get; private set; }

        internal void Reset() { at = windowAt = 0; run = 0; }

        // True when this step is impossible.
        internal bool Step(float nx, float ny, float nz, long now)
        {
            if (Strikes > 0 && now - struckAt > ForgiveMs) { Strikes--; struckAt = now; }
            if (at == 0) { Remember(nx, ny, nz, now); windowAt = now; return false; }
            float dx = nx - x, dy = ny > y ? ny - y : 0, dz = nz - z; // Falling is quick.
            float moved = (float)System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
            // Nothing was heard for a while: it may have walked all that time.
            float allowed = MostJump + 12 * System.Math.Min(30, (now - at) / 1000f);
            if (now - windowAt > WindowMs) { windowAt = now; run = 0; }
            if (now - at < 1000) run += moved; else run = 0;
            Remember(nx, ny, nz, now);
            if (!(moved > allowed) && !(run > MostRun)) return false;
            Worst = moved > Worst ? moved : Worst;
            Strikes++;
            struckAt = now;
            run = 0;
            return true;
        }

        private void Remember(float nx, float ny, float nz, long now) { x = nx; y = ny; z = nz; at = now; }
    }
}
