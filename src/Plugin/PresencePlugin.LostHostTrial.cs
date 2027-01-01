using System;
using System.IO;
using System.Linq;
using System.Net;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private bool lostHostTrial, lostWarning, lostGuestPublishing;
        private long lostActive, lostStarted, lastLostPose;
        private ulong lostPeer;
        private int lostDeaths;
        private byte[] lostTicket;
        private string lostAccount;
        private (int, int, int, int, int, int, Guid) lostTotals;

        private void PrepareLostHostTrial()
        {
            if (!smoke || !pair) return;
            var setting = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOST_HOST");
            if (string.IsNullOrEmpty(setting)) return;
            var host = Environment.GetEnvironmentVariable("RETUBED_COOP_HOST");
            if (setting != launchId.ToString("D") || !FieldVendos.TrialProfile(string.IsNullOrEmpty(host) ? "Host" : "Guest") ||
                !IPAddress.IsLoopback(IPAddress.Parse(Environment.GetEnvironmentVariable("RETUBED_COOP_BIND"))) ||
                (!string.IsNullOrEmpty(host) && !IPAddress.IsLoopback(IPAddress.Parse(host))) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" || !string.IsNullOrEmpty(RejoinTrial))
                throw new InvalidOperationException("Expected a fresh disposable host-loss pair.");
            lostHostTrial = true;
        }

        private void RequireLostGuest()
        {
            if (!player || player.CurrentHealth <= 0 || session.LocalHealth?.Phase != Life.Standing ||
                appliedPhase != Life.Standing || session.Returning || session.Extracted || lostDeaths != 0)
                throw new InvalidOperationException("Guest did not remain alive in the original facility.");
        }

        private (int, int, int, int, int, int, Guid) LostTotals() =>
            (session.LocalBalance,session.StashCount,session.EarnedXP,session.Earned.Meat,
                session.Earned.Metal,session.Earned.Mustard,session.RewardId);

        private string LostAccountHash()
        {
            var path = Directory.GetFiles(Path.Combine(CampaignFolder(),"slot-1","guests"),"*.account").Single();
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-","");
        }

        private void CheckLostHostTrial(long now)
        {
            if (session.Sandbox || session.StageNumber != 0 || session.Returning || session.Extracted)
                throw new InvalidOperationException("Unexpected host loss trial stage.");
            if (lostActive == 0)
            {
                if (session.Tracks.Count != 1 || !player || avatars.Count != 1 ||
                    (guest && (!session.LocalHealth.HasValue || session.HostStatus != HostLink.Online))) return;
                if (guest)
                {
                    RequireLostGuest();
                    if (ticketStage != 0 || GuestTicket.ForStation(CampaignFolder(),RoomFingerprint(),privateRoom,true)?.Player != session.LocalId)
                        throw new InvalidOperationException("No matching ticket before host silence.");
                    lostTicket = File.ReadAllBytes(Path.Combine(CampaignFolder(),"guest.ticket"));
                    player.OnDiePostFadeOut += CountLostDeath;
                }
                else if (local.Phase != Life.Standing || player.CurrentHealth <= 0)
                    throw new InvalidOperationException("Host did not start alive.");
                lostPeer = session.Tracks.Keys.Single();
                lostActive = now;
                Debug.Log($"[LostHost] Active role={(guest ? "Guest" : "Host")} stage=0 alive=True downed=False");
            }
            if (guest) { RequireLostGuest(); return; }
            bool abrupt = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ABRUPT_HOST") == launchId.ToString("D");
            if (lostStarted == 0)
            {
                if (now-lostActive < 6000 || !session.Tracks.TryGetValue(lostPeer,out var current) ||
                    now-current.ReceivedAt > 300) return;
                lostAccount = LostAccountHash();
                Debug.Log("[LostHost] Account sha256=" + lostAccount);
                lostStarted = now;
                if (abrupt)
                {
                    Debug.Log("[LostHost] Ready for abrupt host exit");
                    return;
                }
                session.SuppressHostTrafficForTrial = true;
                Debug.Log("[LostHost] Silence started");
                return;
            }
            if (abrupt)
            {
                if (now-lostStarted > 15000) throw new TimeoutException("No disposable host watcher.");
                return;
            }
            long elapsed = now-lostStarted;
            if (session.Tracks.TryGetValue(lostPeer,out var live))
            {
                lastLostPose = live.ReceivedAt - lostStarted;
            }
            // The guest renews its route after six seconds. Its new endpoint
            // cannot complete the challenge while the host stays silent.
            long attempt = session.LastRouteAttempt(lostPeer);
            if (attempt - lostStarted >= 55000 && now-attempt <= 500 && session.Parked(lostPeer))
                lostGuestPublishing = true;
            if (elapsed < 70000) return;
            if (elapsed >= 120000 || session.SuppressedHostPackets <= 0 || !lostGuestPublishing ||
                session.RouteChanges != 0 || lastLostPose < 3000 || !session.Parked(lostPeer) || session.Tracks.Count != 0 || LostAccountHash() != lostAccount)
                throw new InvalidOperationException($"Host silence failed elapsed={elapsed} suppressed={session.SuppressedHostPackets} lastPose={lastLostPose} parked={session.Parked(lostPeer)} tracks={session.Tracks.Count} unchanged={LostAccountHash()==lostAccount}");
            Debug.Log($"[LostHost] PASS host silent ms={elapsed} guests=1 retry=True accepted=False");
            StopSession();
            StartCoroutine(QuitAfterCleanup());
        }

        private void CountLostDeath(Footlong.Damage.DamageSummary summary) => lostDeaths++;

        private void ObserveLostWarning()
        {
            if (lostActive == 0 || lostWarning || !recoveryPrompt.HostNoticeVisible) return;
            RequireLostGuest();
            lostWarning = true;
            lostTotals = LostTotals();
            Debug.Log($"[LostHost] Reconnecting ms={session.HostSilenceMs} alive=True downed=False");
        }

        private void ObserveLostTimeout()
        {
            RequireLostGuest();
            if (!lostWarning || session.RouteChanges < 1 || session.HostSilenceMs < PoseSession.HostLossMs ||
                !lostTotals.Equals(LostTotals()) || session.Transferring)
                throw new InvalidOperationException("No warning or unexpected progress during host loss.");
            Debug.Log($"[LostHost] Timeout ms={session.HostSilenceMs} alive=True downed=False");
        }

        private void FinishLostGuest(long now)
        {
            if (session != null || campaign != null || !CanReturn(now) || lostDeaths != 0 ||
                recoveryPrompt.HostNoticeVisible || UnityEngine.Object.FindFirstObjectByType<FacilityScoreboard>() ||
                !lostTicket.SequenceEqual(File.ReadAllBytes(Path.Combine(CampaignFolder(),"guest.ticket"))))
                throw new InvalidOperationException("Guest return changed local progress or lost the original ticket.");
            if (message != "Host offline. Retry Rejoin level.")
                throw new InvalidOperationException("Missing reconnect offer in the Hub.");
            Debug.Log("[HostLink] PASS original ticket and Rejoin level offered");
            Debug.Log("[LostHost] PASS guest Hub ticket=True deaths=0 extraction=False rewards=0");
            enabled = false;
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
