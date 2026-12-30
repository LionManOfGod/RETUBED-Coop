using System;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private int aloneStep;
        private long aloneAt;
        // Starts as if Tailscale were signed out, then with the real one on this PC.
        private static readonly bool NetworkTrial = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_NETWORK") == "1";
        private bool networkPassed;
        private bool AloneTrial => ownTrial == "solo" || ownTrial == "leaver-host";

        // A guest process that dies on the loading screen, without a goodbye.
        private void CrashLeaver()
        {
            if (ownTrial != "leaver-guest" || session?.CampaignSeed == null) return;
            Debug.Log("[OwnTrial] PASS leaver-guest quit while loading.");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        private bool hubProbed;
        private void UpdateAloneTrial(long now)
        {
            if (HubProbe.On && !hubProbed && session != null && session.HasPage) { hubProbed = true; HubProbe.Write(); }
            if (NetworkTrial)
            {
                if (networkPassed || discovery == null || !session.HasPage) return;
                if (privateRoom == null || System.Net.IPAddress.IsLoopback(privateRoom.Bind) || message.Replace(" ","").Length < 12 || !char.IsDigit(message[0])) return;
                networkPassed = true;
                Debug.Log("[OwnTrial] PASS solo hosts on Tailscale by default.");
                FinishAloneTrial();
                return;
            }
            bool hub = !session.CampaignSeed.HasValue;
            if (aloneStep == 0 || aloneStep == 3)
            {
                bool company = aloneStep == 0 && ownTrial == "leaver-host";
                if (!hub || !session.PartyReady || !session.HasPage || session.Tracks.Count != (company ? 1 : 0)) { aloneAt = 0; return; }
                if (aloneAt == 0) aloneAt = now + 14000; // Let the stash screen finish filling.
                if (now < aloneAt) return;
                if (aloneStep == 3)
                {
                    if (discovery == null) throw new InvalidOperationException("The room did not reopen.");
                    Debug.Log($"[OwnTrial] PASS {ownTrial} returned to an open room alone.");
                    if (ownTrial == "solo") { FinishAloneTrial(); return; }
                }
                campaign.StartOwnTrial();
                aloneStep++;
                return;
            }
            if (!session.Playing) return;
            if (aloneStep == 1)
            {
                if (session.StageNumber == 0)
                {
                    if (session.Tracks.Count != 0) throw new InvalidOperationException("The guest did not leave.");
                    if (aloneAt != -1) Debug.Log($"[OwnTrial] PASS {ownTrial} started a level alone.");
                    aloneAt = -1;
                    campaign.AdvanceRestartTrial();
                    return;
                }
                Debug.Log($"[OwnTrial] PASS {ownTrial} reached the next level alone.");
                aloneStep = 2;
                aloneAt = now + 6000;
            }
            else if (aloneStep == 2 && now >= aloneAt)
            {
                if ((ReticleTrial || FoldTrial) && !reticlesDone)
                {
                    if (!reticlesBegun) { reticlesBegun = true; StartCoroutine(FoldTrial ? FoldGuns() : LookThroughSights()); }
                    return;
                }
                bool left = ownTrial == "leaver-host" && campaign.PullTrialHub();
                if (!left) local.Damage(local.Maximum);
                Debug.Log($"[OwnTrial] {ownTrial} {(left ? "pulled the Hub exit" : "went down")}.");
                aloneAt = 0;
                aloneStep = 3;
            }
            else if (aloneStep == 4)
            {
                Debug.Log($"[OwnTrial] PASS {ownTrial} started again alone.");
                FinishAloneTrial();
            }
        }

        private void FinishAloneTrial()
        {
            aloneStep = 5;
            ownStep = 5;
            StopSession();
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
