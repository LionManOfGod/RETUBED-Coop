namespace RetubedCoop
{
    public sealed class RemoteTrack
    {
        internal long NextResume;
        internal uint? ResumedThrough;
        internal bool RestartingGuest;
        internal byte[] RestartReceipt;
        internal uint AcceptedRestartPose;
        internal long RestartUntil;
        internal ulong LastRotatedEnemy;
        internal uint? LastPing, LastPress;
        internal long PressedAt, WithdrewAt;
        internal uint? LastWithdrawal, LastScan;
        internal long ScanAt;
        internal long PingAt = -WorldPing.Cooldown;
        internal readonly VoiceWindow Voice = new VoiceWindow();
        internal readonly ShotWindow Shots = new ShotWindow();
        public const int TimeoutMs = 3000;
        public PoseFrame Latest { get; private set; }
        public long ReceivedAt { get; private set; }
        public bool Initialized { get; private set; }

        public bool Expired(long now) => Initialized && now - ReceivedAt >= TimeoutMs;

        public bool Accept(PoseFrame frame, long now)
        {
            if (!frame.IsValid) return false;
            if (Initialized)
            {
                // Half-range comparison handles sequence and millisecond rollover.
                int advance = unchecked((int)(frame.Sequence - Latest.Sequence));
                int elapsed = unchecked((int)(frame.TimeMilliseconds - Latest.TimeMilliseconds));
                if (advance <= 0 || elapsed < 0 || now < ReceivedAt) return false;
            }
            Latest = frame;
            ReceivedAt = now;
            Initialized = true;
            return true;
        }
    }
}
