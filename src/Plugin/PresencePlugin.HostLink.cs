using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private long lostHubAt;

        // Run after Pump and before any live campaign actions. A transient
        // interruption keeps normal pose publication and route recovery alive.
        private bool CheckHostLink(long now, bool gearTrial)
        {
            bool reconnecting = session.HostStatus == HostLink.Reconnecting;
            recoveryPrompt.Update(player,session.WaitingForGear,gearTrial || lostHostTrial,reconnecting);
            if (lostHostTrial && reconnecting) ObserveLostWarning();
            if (session.HostStatus != HostLink.Lost || !session.Playing || session.Sandbox ||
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
            try { StopSession(); }
            catch { LostHostGuard.End(); throw; }
            message = "Host offline. Check connection.";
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
            if (CanReturn(now)) message = "Host offline. Retry Rejoin level.";
            if (lostHostTrial) FinishLostGuest(now);
        }
    }
}
