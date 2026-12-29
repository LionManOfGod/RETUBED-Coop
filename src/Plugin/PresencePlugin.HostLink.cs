using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private long lostHubAt;
        private string leftOnPurpose;

        // Run after Pump and before any live campaign actions. A transient
        // interruption keeps normal pose publication and route recovery alive.
        private bool CheckHostLink(long now, bool gearTrial)
        {
            bool reconnecting = session.HostStatus == HostLink.Reconnecting;
            recoveryPrompt.Update(player,session.WaitingForGear,gearTrial || lostHostTrial,reconnecting);
            if (lostHostTrial && reconnecting) ObserveLostWarning();
            bool left = session.HostLeft;
            if ((session.HostStatus != HostLink.Lost || session.Sandbox) && !left || !session.Playing ||
                session.Returning || session.TravelFailed || !session.CampaignSeed.HasValue) return false;

            if (lostHostTrial) ObserveLostTimeout();
            // Keep the existing guest ticket. The host alone decides what was
            // committed. This path must never invoke scoring, death or extraction.
            try
            {
                if (!LostHostGuard.Begin() && lostHostTrial)
                    throw new System.InvalidOperationException("No outgoing facility for the host loss guard.");
            }
            catch (System.Exception error) when (!smoke)
            {
                // Do not strand the guest in the old level if a native hook is unavailable.
                Logger.LogWarning("Could not guard the outgoing facility. " + error.Message);
            }
            // A room that somebody else leads goes on at the leader's, once everybody is back in the Hub.
            // In a raid one of the players goes on as the host.
            if (TakeOver(now, left ? "The host left." : "The host is gone.")) return true;
            bool home = RoomGoesHome();
            try { StopSession(); }
            catch { LostHostGuard.End(); throw; }
            message = home ? "The host left. The room opens again in the Hub." : left ? "The host left. The room is closed." : "Host offline. Check connection.";
            leftOnPurpose = left ? message : null;
            lostHubAt = now;
            Logger.LogInfo("Host unavailable. Returning to the Hub.");
            StartCoroutine(ReturnAfterFailedLoad(false));
            return true;
        }

        private void VerifyLostHub(long now)
        {
            // Do not resume station input on the old player during scene activation.
            if (lostHostTrial && now-lostHubAt > 90000)
                throw new System.TimeoutException("Guest failed to return to the Hub after host loss.");
            if (returningAfterFailure || FLSceneManager.IsLoadingNewScene || !Singleton<Player>.I ||
                !UnityEngine.Object.FindFirstObjectByType<HubManager>()) return;
            LostHostGuard.End();
            lostHubAt = 0;
            nextTicketCheck = 0;
            if (leftOnPurpose != null) message = leftOnPurpose;
            else if (CanReturn(now)) message = "Host offline. Retry Rejoin level.";
            leftOnPurpose = null;
            if (lostHostTrial) FinishLostGuest(now);
        }
    }
}
