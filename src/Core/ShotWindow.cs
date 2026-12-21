namespace RetubedCoop
{
    // Keep the last 64 decision bits across tracking stalls. A reordered shot
    // can still land once, even when a later shot arrived first.
    internal sealed class ShotWindow
    {
        private uint newest;
        internal uint Newest => newest;
        private ulong seen;
        private long refillAt;
        private int budget = 4;

        public bool Admit(ShotRequest shot, PoseFrame pose, long now)
        {
            int age = unchecked((int)(pose.TimeMilliseconds - shot.TimeMilliseconds));
            if (age < -250 || age > 750) return false;
            int step = unchecked((int)(shot.Sequence - newest));
            if (seen == 0 || step > 0)
            {
                seen = step >= 64 ? 1 : (seen << step) | 1;
                newest = shot.Sequence;
            }
            else
            {
                if (step <= -64) return false;
                ulong bit = 1UL << -step;
                if ((seen & bit) != 0) return false;
                seen |= bit;
            }

            long credits = (now - refillAt) / 25;
            if (credits > 0)
            {
                budget = (int)System.Math.Min(4, budget + credits);
                refillAt += credits * 25;
            }
            if (budget == 0) return false;
            budget--;
            return true;
        }
    }
}
