using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal long ParkedTrialTime(ulong id) => inactive[id].ReceivedAt;
    }

    public sealed partial class PresencePlugin
    {
        private bool ColdReturnTrial => RejoinTrial != null &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_COLD_RETURN") == "1";

        private void MeasureColdReturn(ulong id)
        {
            long gap = session.Tracks[id].ReceivedAt - earlyLastPose;
            Logger.LogInfo($"[Rejoin] fresh process gapMs={gap} routes={session.RouteChanges}");
        }

        private bool EarlyReturnTrial => RejoinTrial == "write" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EARLY_RETURN") == "1";
        private bool earlyCaptured, earlyResumed;
        private long earlyLastPose, earlyAnchorAt;

        private void CheckEarlyGuest(long now)
        {
            if (!earlyCaptured)
            {
                appearance.CaptureEarlyReturn();
                earlyCaptured = true;
            }
            if (now < resumeAt + 1000 || earlyAnchorAt < resumeAt || now < earlyAnchorAt + 1000) return;
            if (trialDrops.Count != 0 || player.CurrentHealth != player.MaxHealth - 27 ||
                session.LocalHealth?.Health != player.CurrentHealth)
                throw new InvalidOperationException("Early return lost damage or transferred equipment.");
            appearance.VerifyEarlyReturn();
            Logger.LogInfo("[Rejoin] PASS early anchor restored with damage and no drops.");
            earlyResumed = true;
            resumeAt = 0;
            pauseAt = now + 1500;
        }

        private void CheckEarlyHost(ulong id)
        {
            long gap = session.Tracks[id].ReceivedAt - earlyLastPose;
            if (session.RouteChanges != 0 || gap < RemoteTrack.TimeoutMs || gap >= PoseSession.EquipmentGraceMs)
                throw new InvalidOperationException("Expected an early same-route return, gap=" + gap);
            Logger.LogInfo($"[Rejoin] PASS early same-route return gapMs={gap}");
            earlyResumed = true;
        }
    }
}
