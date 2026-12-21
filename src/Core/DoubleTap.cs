namespace RetubedCoop
{
    public sealed class DoubleTap
    {
        private long first = -1000;
        private bool held;

        public bool Update(bool pressed, bool free, long now)
        {
            bool edge = pressed && !held;
            held = pressed;
            if (!free) first = -1000;
            if (!free || !edge) return false;
            long delay = now - first;
            if (delay < 70) return false;
            if (delay <= 350)
            {
                first = -1000;
                return true;
            }
            first = now;
            return false;
        }
    }
}
