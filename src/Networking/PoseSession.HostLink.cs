namespace RetubedCoop
{
    internal enum HostLink { Online, Reconnecting, Lost }

    public sealed partial class PoseSession
    {
        // Allow a live guest to recover beyond the 30 s equipment deadline.
        internal const int HostLossMs = 60000;
        internal HostLink HostStatus { get; private set; }
        internal long HostSilenceMs { get; private set; }
        private int linkStage = -1;
        private long lastLeaderPose;

        // Sample after draining incoming packets, including Play and rejoin acknowledgements.
        // A forwarded teammate pose or a duplicate cannot refresh the leader's track.
        private void TickHostLink(long now)
        {
            if (host == null || !Playing || Returning || Sandbox || TravelFailed || !CampaignSeed.HasValue)
            {
                linkStage = -1;
                HostSilenceMs = 0;
                HostStatus = HostLink.Online;
                return;
            }
            if (linkStage != StageNumber)
            {
                linkStage = StageNumber;
                lastLeaderPose = now;
            }
            if (tracks.TryGetValue(leader, out var track)) lastLeaderPose = track.ReceivedAt;
            HostSilenceMs = now - lastLeaderPose;
            HostStatus = HostSilenceMs >= HostLossMs ? HostLink.Lost :
                HostSilenceMs >= RemoteTrack.TimeoutMs ? HostLink.Reconnecting : HostLink.Online;
        }
    }
}
