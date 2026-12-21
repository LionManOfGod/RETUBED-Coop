using System;
using System.IO;
using System.Net;
using Footlong;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private long rejoinedAt;
        private bool injuredGuest;
        private bool gridStored;
        private bool GridRestartTrial => RejoinTrial == "write" && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_GRID") == "1";
        private bool KeepTrial => RejoinTrial != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_KEEP") == "1";
        private readonly System.Collections.Generic.HashSet<uint> trialDrops = new();
        private string RejoinTrial => smoke && pair ? Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN") : null;

        private string CampaignFolder()
        {
            var folder = new DirectoryInfo(profileFolder);
            if (folder.Parent?.Name != "profiles" || !Guid.TryParse(folder.Name, out var folderId) ||
                folderId != launchId) throw new InvalidOperationException("Unexpected campaign data path.");
            return Path.Combine(smoke ? folder.FullName : folder.Parent.Parent.FullName, "coop");
        }

        private void SaveGuestReturn()
        {
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var ticket = session.CaptureGuestTicket(RoomFingerprint(),run.currentStage.biome,run.currentStage.stage,
                level.level.RefId.ToString(),level.seed);
            if (ticket == null) throw new InvalidOperationException("Cannot capture guest facility.");
            ticket.Save(CampaignFolder());
            Logger.LogInfo("[Rejoin] Saved guest return ticket.");
        }

        private void StartGuestReturn(IPAddress bind,long now)
        {
            var folder = CampaignFolder();
            var ticket = GuestTicket.Read(folder,CampaignAccount.Profile(folder),RoomFingerprint());
            if (ticket == null) throw new InvalidOperationException("Missing or expired guest ticket.");
            Connect(bind,new IPEndPoint(IPAddress.Parse(ticket.Host),ticket.Port),ticket.Session,true);
            session.BeginRejoin(ticket,now);
            campaign.Rejoining = ticket;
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
            // Fresh isolated trial profiles have no previous physical objects.
            // Never acknowledge drops this way for a restored inventory.
            if (RejoinTrial == "read") session.RemoveWearable = token => trialDrops.Add(token);
            session.TrackRejoin(now,Capture(actor.Head),Capture(left),Capture(right));
        }
    }
}
