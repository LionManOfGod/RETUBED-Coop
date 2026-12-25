using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two games that know nothing of each other pull the lever at about the same time.
        // They find each other through Epic, enter one raid as enemies, and end up alone again.
        private static readonly string MatchKind = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MATCH");
        private static bool MatchTrial => MatchKind != null;
        // "room": the host already has a room with a code and takes the stranger into it.
        private bool MatchRoom => MatchKind == "room" && ownTrial == "host";
        private int matchStep;
        private long matchAt, matchPlays;
        private void MatchPass(string what, long now) { Debug.Log($"[OwnTrial] PASS {ownTrial} {what}"); matchStep++; matchAt = now; }
        private void MatchNeed(bool good, string what) { if (!good) throw new InvalidOperationException("Match trial: " + what); }

        private int MatchPress(long now)
        {
            if (matchAt == 0) { matchAt = now; Config.SaveOnConfigSet = false; playerName.Value = ownTrial == "host" ? "Trial One" : "Trial Two"; }
            if (now - matchAt > 150000) throw new TimeoutException($"Match trial step {matchStep}: {RaidProblem()} / {RaidStatus()} / {message} / {EpicNet.Problem}");
            if (ownTrial == "solo") return MatchAlone(now);
            if (matchStep == 0 && MatchRoom && session == null) return internet && !entering && discovery == null && now - matchAt > 8000 ? station.HostPage ? HubStation.HostCode : HubStation.Host : -1;
            if (matchStep == 0)
            {
                if (now - matchAt < 8000 || RaidProblem() != null && raidKind.Value != RaidKind.Room) return -1;
                raidKind.Value = RaidKind.Online;
                raidWait.Value = 60;
                if (RaidProblem() != null) return -1;
                var panel = MatchLever();
                MatchNeed(matching, "the lever did nothing");
                ShareRaidPicture(panel, "match-looking.png");
                MatchPass("pulled the lever and looks for players", now);
            }
            else if (matchStep == 1 && session != null && session.Tracks.Count == 1 && (guest ? session.HeardMatch != null : session.ModsOf(session.Tracks.Keys.First()) == ""))
            {
                ulong other = session.Tracks.Keys.First();
                ShareRaidPicture(FindFirstObjectByType<FacilityPanel>(), "match-found.png");
                Debug.Log($"[Match] Trial screen: {RaidStatus()}");
                if (!session.IsVoiceMuted(other)) { if (now - matchAt > 140000) MatchNeed(false, "a stranger can talk at once"); return -1; }
                MatchPass(guest ? "found the other's room" : "was found by the other", now);
            }
            else if (matchStep == 3 && guest) { matchStep = 4; matchAt = now; }
            else if (matchStep == 4)
            {
                if (MatchRoom != (session != null) || now - matchAt < 9000) return -1;
                if (MatchRoom) MatchNeed(EpicNet.Hosting && session.Tracks.Count == 0 && session.Matching == null && !EpicNet.Listed, "the room did not go back to what it was");
                MatchNeed(!matched && !soloMatch && !matching && !RaidMods.Even, "the search goes on");
                MatchPass("is alone in the Hub again: " + message, now);
                FinishAloneTrial();
            }
            return -1;
        }

        private FacilityPanel MatchLever()
        {
            var panel = FindObjectsByType<FacilityPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
            for (var part = panel.transform; part; part = part.parent) part.gameObject.SetActive(true);
            RaidScreen.Attach(panel).Choose();
            panel.GoToFacility();
            return panel;
        }

        // One game: an unknown mod, a search nobody answers, and a raid against bots without a room.
        private int MatchAlone(long now)
        {
            if (matchStep == 0)
            {
                if (now - matchAt < 8000 || !NetworkIdle) return -1;
                raidKind.Value = RaidKind.Online;
                raidWait.Value = 15;
                RaidMods.Trial("Fly Mod");
                if (RaidProblem()?.StartsWith("Turn these") != true) return -1;
                var panel = MatchLever();
                MatchNeed(!matching, "an unknown mod may play");
                RaidMods.Trial("");
                panel.GoToFacility();
                MatchNeed(matching, "the lever did nothing");
                panel.GoToFacility();
                MatchNeed(!matching && session == null, "the second pull does not cancel");
                panel.GoToFacility();
                MatchPass("was refused with an unknown mod, cancelled, and looks for players", now);
            }
            else if (matchStep == 2 && session == null && now - matchAt > 6000)
            {
                MatchNeed(!matched && !soloMatch && !RaidMods.Even, "the search goes on");
                raidKind.Value = RaidKind.PvE;
                if (RaidProblem() != null) return -1;
                MatchLever();
                MatchNeed(autoHost, "PvE needs a room");
                MatchPass("pulled the lever for a raid against bots", now);
                matchPlays = 0;
            }
            return -1;
        }

        private void MatchAlonePlays(long now)
        {
            if (matchStep != 1 && matchStep != 3) return;
            if (matchPlays == 0) matchPlays = now;
            if (now - matchPlays < 15000) return;
            MatchNeed(session.Raid && matched == (matchStep == 1) && RaidMods.Even == matched, "this is the wrong kind of raid");
            MatchNeed(campaign.Raid.Bots.Count == 2, $"{campaign.Raid.Bots.Count} squads of bots");
            MatchPass(matchStep == 1 ? "plays against bots because nobody came" : "is in a raid against bots", now);
            if (matchStep == 4) FinishAloneTrial(); else local.Damage(9999);
        }

        private void UpdateMatchTrial(long now)
        {
            if (session == null || !session.CampaignSeed.HasValue || !session.Playing || !player) { if (matchStep == 2 || matchStep == 3) RaidTrialClock(now); return; }
            RaidTrialClock(now);
            if (ownTrial == "solo") { MatchAlonePlays(now); return; }
            if (matchStep == 2)
            {
                if (session.Tracks.Count != 1) return;
                if (matchPlays == 0) matchPlays = now;
                ulong other = session.Tracks.Keys.First();
                MatchNeed(session.Raid && matched && !session.Teammate(other), "they are not enemies");
                MatchNeed(session.IsVoiceMuted(other), "the stranger's voice is on");
                MatchNeed(RaidMods.Even, "Sprint Bob still runs");
                if (now - matchPlays < 20000) return;
                if (!guest)
                {
                    MatchNeed(campaign.Raid.Bots.Count == 1, $"{campaign.Raid.Bots.Count} squads of bots for one empty place");
                    MatchNeed(motions.TryGetValue(other, out var check) && check.Strikes == 0, "an honest player is suspected");
                }
                MatchPass($"is in the raid as squad {session.OwnSquad} against a stranger", now);
                return;
            }
            if (matchStep == 3)
            {
                // The guest flies across the map until the host has seen enough.
                if (guest)
                {
                    if (now - matchAt < 3000 || now < raidSaidAt) return;
                    raidSaidAt = now + 1200;
                    player.Teleport(player.Head.position + Vector3.right * (raidFrames++ % 2 == 0 ? 90 : -90), Vector3.forward);
                    if (now - matchAt > 60000) MatchNeed(false, "flying across the map was allowed");
                    return;
                }
                ulong other = targets.Keys.First();
                if (!session.Released(other)) { MatchNeed(now - matchAt < 60000, "flying across the map was not noticed"); return; }
                if (now - matchAt < 12000 || session.ReleasesPending(now)) return;
                Debug.Log("[OwnTrial] PASS host put out the player who flew.");
                local.Damage(9999);
                matchAt = now;
                matchStep = 4;
            }
        }

        // The guest's session ends when it is put out.
        private void RaidTrialClock(long now)
        {
            if (matchStep == 2 && now - matchAt > 240000 || matchStep == 3 && now - matchAt > 120000) throw new TimeoutException("Match trial stalled at " + matchStep);
        }
    }
}
