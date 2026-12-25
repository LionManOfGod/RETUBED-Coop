using System;
using System.IO;
using System.Net;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private long rejoinedAt, nextTicketCheck;
        private int ticketStage = -1;
        private bool ticketAvailable, returningAfterFailure;
        private bool TicketsEnabled => !smoke ? menu : RejoinTrial != null || lostHostTrial;

        private bool CanReturn(long now)
        {
            if (!TicketsEnabled || session != null || discovery != null || internet) return false;
            if (now >= nextTicketCheck)
            {
                nextTicketCheck = now + 5000;
                ticketAvailable = GuestTicket.ForStation(CampaignFolder(),RoomFingerprint(),privateRoom,smoke) is { } kept && !EpicNet.Invented(IPAddress.Parse(kept.Host));
            }
            return ticketAvailable;
        }

        private void RetireGuestReturn()
        {
            ticketStage = -1;
            nextTicketCheck = 0;
            ticketAvailable = false;
            try { GuestTicket.Clear(CampaignFolder()); }
            catch (Exception error) when (!smoke && (error is IOException || error is UnauthorizedAccessException))
            {
                Logger.LogWarning("Could not remove the old co-op ticket.");
            }
        }

        private void UpdateGuestReturn()
        {
            if (!TicketsEnabled || !guest || ticketStage < 0) return;
            if (session.Returning || ticketStage != session.StageNumber) RetireGuestReturn();
        }

        private void AbortGuestReturn()
        {
            bool loaded = session.RejoinConfirmed, fresh = campaign?.Newcomer == true;
            StopSession();
            message = fresh ? "They moved on. Join again." : "Level unavailable. Check host or retry.";
            nextTicketCheck = 0;
            if (loaded && (FLSceneManager.IsLoadingNewScene || !UnityEngine.Object.FindFirstObjectByType<HubManager>()))
                StartCoroutine(ReturnAfterFailedLoad(fresh));
        }

        private System.Collections.IEnumerator ReturnAfterFailedLoad(bool keepGear)
        {
            returningAfterFailure = true;
            while (FLSceneManager.IsLoadingNewScene) yield return null;
            // The game saves what a player carries only once that player stands in the level.
            for (float end = Time.realtimeSinceStartup + 60; keepGear && Time.realtimeSinceStartup < end &&
                UnityEngine.Object.FindFirstObjectByType<Facility>() is { } level && level && level.State != Facility.GameState.Playing;) yield return null;
            if (!UnityEngine.Object.FindFirstObjectByType<HubManager>())
                FLSceneManager.SceneTransitionAsync(CommonSceneDefs.Hub,keepGear,false);
            returningAfterFailure = false;
        }
        private bool AdvanceBeforeRestart => RejoinTrial == "write" && session.StageNumber == 0 &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_SECOND") == "1";
        private bool ParkedRewardTrial => RejoinTrial != null &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PARKED_REWARD") == "1";
        private bool parkedRewardPaid;
        private bool injuredGuest;
        private bool gridStored;
        private bool GridRestartTrial => RejoinTrial == "write" && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_GRID") == "1";
        private bool KeepTrial => RejoinTrial != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_KEEP") == "1";
        private readonly System.Collections.Generic.HashSet<uint> trialDrops = new();
        private string RejoinTrial => smoke && pair ? Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN") : null;

        private string CampaignFolder()
        {
            if (OwnSaves.Active) return OwnSaves.CampaignFolder();
            var folder = new DirectoryInfo(profileFolder);
            if (folder.Parent?.Name != "profiles" || !Guid.TryParse(folder.Name, out var folderId) ||
                folderId != launchId) throw new InvalidOperationException("Unexpected campaign data path.");
            return Path.Combine(smoke ? folder.FullName : folder.Parent.Parent.FullName, "coop");
        }

        private void SaveGuestReturn()
        {
            if (internet) return; // Epic's players have no address to come back to.
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var ticket = session.CaptureGuestTicket(RoomFingerprint(),run.currentStage.biome,run.currentStage.stage,
                level.level.RefId.ToString(),level.seed);
            if (ticket == null) throw new InvalidOperationException("Cannot capture guest facility.");
            try { ticket.Save(CampaignFolder()); }
            catch (Exception error) when (!smoke && (error is IOException || error is UnauthorizedAccessException))
            {
                Logger.LogWarning("Unable to save guest return ticket. This level cannot be rejoined after quitting.");
                return;
            }
            ticketStage = ticket.Stage;
            Logger.LogInfo("[Rejoin] Saved guest return ticket.");
        }

        private void StartGuestReturn(IPAddress bind,long now)
        {
            var folder = CampaignFolder();
            var ticket = GuestTicket.ForStation(folder,RoomFingerprint(),privateRoom,smoke);
            if (ticket == null)
            {
                nextTicketCheck = 0;
                message = "Return ticket unavailable";
                return;
            }
            if (!OwnSaves.Active && beforeGuest == null) beforeGuest = CampaignOrders.Snapshot(Singleton<WorkOrderManager>.I);
            Connect(bind,new IPEndPoint(IPAddress.Parse(ticket.Host),ticket.Port),ticket.Session,true);
            session.BeginRejoin(ticket,now);
            RememberTradePeer(ticket);
            campaign.Rejoining = ticket;
            if (RejoinTrial == "read") campaign.PrepareInfectedStarterReader();
            if (ColdRescueTrial) campaign.PrepareColdRescueReader();
            arrived = true;
            Logger.LogInfo("[Rejoin] Checking parked guest.");
        }

        private void RecoverGuestPose(long now)
        {
            var actor = Singleton<Player>.I;
            if (!actor || !actor.Head || !actor.LeftInteractionHand || !actor.RightInteractionHand) return;
            var left = actor.LeftInteractionHand.ControllerRefTransform();
            var right = actor.RightInteractionHand.ControllerRefTransform();
            if (!left || !right) return;
            // Count confirmed tokens only in the disposable restart trial.
            if (RejoinTrial == "read") session.RemoveWearable = (token,sequence) => trialDrops.Add(token);
            session.TrackRejoin(now,Capture(actor.Head),Capture(left),Capture(right));
        }
    }
}
