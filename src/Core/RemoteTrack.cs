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

        // TrackRejoin sends only head and hands while awaiting confirmation.
        // Keep the last real sample for equipment validation if the new
        // process dies in that window. Never reuse it for input or position.
        private (PoseFrame Frame,long Time)? restartEquipment;
        internal PoseFrame EquipmentFrame => restartEquipment?.Frame ?? Latest;
        internal long EquipmentTime => restartEquipment?.Time ?? ReceivedAt;
        internal void OutfitReceived() => restartEquipment = null;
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
            if (RestartingGuest && Initialized) restartEquipment ??= (Latest,ReceivedAt);
            if (restartEquipment.HasValue && ((!RestartingGuest && now >= RestartUntil) ||
                frame.Movement != 0 || frame.Patient != 0 || frame.LeftGrip.Id != 0 || frame.RightGrip.Id != 0 ||
                frame.LeftGun.Item != 0 || frame.RightGun.Item != 0))
                restartEquipment = null;
            Latest = frame;
            ReceivedAt = now;
            Initialized = true;
            return true;
        }
    }
}
