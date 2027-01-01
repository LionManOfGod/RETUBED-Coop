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
            if (now - matchAt > (MatchKind == "group" ? 280000 : 150000)) throw new TimeoutException($"Match trial step {matchStep}: {RaidProblem()} / {RaidStatus()} / {message} / {EpicNet.Problem}");
            if (MatchKind == "group") return MatchGroup(now);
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
                MatchNeed(!session.IsVoiceMuted(other), "a stranger starts muted");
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

        // Two friends in a room, and one player who waits alone. The friends move there together,
        // fight as one squad, and meet in a room of their own again.
        private static string LonerFile => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retubed-coop-loner-trial.txt");
        private bool Loner => ownTrial == "third-guest";
        private ulong groupFriend;
        private int groupTry;
        private bool trialJoins;

        private int MatchGroup(long now)
        {
            if (Loner)
            {
                if (matchStep == 0)
                {
                    playerName.Value = "Trial Loner";
                    if (now - matchAt < 8000) return -1;
                    raidKind.Value = RaidKind.Online;
                    raidWait.Value = 120;
                    if (RaidProblem() != null) return -1;
                    MatchLever();
                    MatchPass("pulled the lever and looks for players", now);
                }
                else if (matchStep == 1 && session != null && !guest && session.HasPage && now - matchAt > 5000 && groupTry++ == 0)
                    System.IO.File.WriteAllText(LonerFile, "ready");
                else if (matchStep == 3 && session == null && now - matchAt > 5000)
                {
                    MatchNeed(!matched && !soloMatch && !matching && !Regrouping, "the search goes on");
                    MatchPass("is alone in the Hub again: " + message, now);
                    FinishAloneTrial();
                }
                return -1;
            }
            if (matchStep == 0 && ownTrial == "host")
            {
                if (session == null) return internet && !entering && discovery == null && now - matchAt > 8000 ? station.HostPage ? HubStation.HostCode : HubStation.Host : -1;
                if (groupTry++ == 60) System.IO.File.WriteAllText(EpicFile, EpicNet.Code);
                if (session.Tracks.Count != 1 || !session.PartyReady || !System.IO.File.Exists(LonerFile)) return -1;
                if (session.ModsOf(session.Tracks.Keys.First()) != "") return -1;
                raidKind.Value = RaidKind.Online;
                raidWait.Value = 60;
                if (RaidProblem() != null) return -1;
                MatchLever();
                MatchNeed(matching, "the lever did nothing");
                MatchPass("pulled the lever with a friend in the room", now);
            }
            else if (matchStep == 0 && session == null)
            {
                if (!internet || entering || discovery != null || now - matchAt < 8000 || now < raidSaidAt || !System.IO.File.Exists(EpicFile)) return -1;
                raidSaidAt = now + 5000;
                groupCode = System.IO.File.ReadAllText(EpicFile).Trim();
                trialJoins = true;
                return -1;
            }
            else if (matchStep == 0 && session.Tracks.Count == 1) { groupCode = null; MatchPass("is in the friend's room", now); }
            else if (matchStep == 1 && guest && session != null && home != null && session.HeardMatch != null && session.Tracks.Count == 2)
            {
                if (session.Newcoming.Count(session.CameWith) != 1) return -1;
                groupFriend = session.Newcoming.First(session.CameWith);
                ulong other = session.Tracks.Keys.First(k => k != groupFriend);
                MatchNeed(!session.IsVoiceMuted(groupFriend) && !session.IsVoiceMuted(other), "somebody starts muted");
                MatchPass("went to the other room together with the friend", now);
            }
            else if (matchStep == 3 && session != null && !session.CampaignSeed.HasValue && !soloMatch && session.Tracks.Count == 1 && (guest || session.PartyReady) && now - matchAt > 5000)
            {
                MatchNeed(!matched && !matching && home == null && !RaidMods.Even, "the search goes on");
                MatchNeed(guest == (ownTrial == "guest"), "the wrong one hosts");
                MatchNeed(!session.IsVoiceMuted(session.Tracks.Keys.First()), "the friend is muted");
                MatchPass("is with the friend in their own room again", now);
            }
            else if (matchStep == 4 && now - matchAt > (guest ? 4000 : 9000)) FinishAloneTrial();
            return -1;
        }

        private void MatchGroupPlays(long now)
        {
            if (Loner && matchStep == 1) matchStep = 2;
            if (matchStep == 3)
            {
                // The squad falls, and the loner a little later. Only the host's game deals damage.
                if (!Loner || now - matchAt < 2000 || now < raidSaidAt) return;
                raidSaidAt = now + 3000;
                foreach (var pair in targets) if (!session.Released(pair.Key)) pair.Value.Member.Damage(9999);
                if (now - matchAt > 25000 && !session.ReleasesPending(now)) local.Damage(9999);
                return;
            }
            if (matchStep != 2 || matchPlays == 0 && session.Tracks.Count != 2) return;
            if (matchPlays == 0) matchPlays = now;
            if (now - matchPlays < 15000) return;
            MatchNeed(session.Raid && matched && RaidMods.Even, "this is the wrong kind of raid");
            var mates = session.Tracks.Keys.Where(session.Teammate).ToArray();
            if (Loner)
            {
                MatchNeed(mates.Length == 0, "a stranger is in the squad");
                MatchNeed(campaign.Raid.Bots.Count == campaign.Raid.SquadsHere, $"{campaign.Raid.Bots.Count} squads of bots instead of all");
                foreach (var pair in motions) MatchNeed(pair.Value.Strikes == 0, "an honest player is suspected");
            }
            else MatchNeed(mates.Length == 1 && mates[0] == groupFriend, "the friends are not one squad");
            MatchPass($"is in the raid as squad {session.OwnSquad} with {mates.Length} friends", now);
        }

        private FacilityPanel MatchLever()
        {
            var panel = FindObjectsByType<FacilityPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
            for (var part = panel.transform; part; part = part.parent) part.gameObject.SetActive(true);
            RaidScreen.Attach(panel).Choose();
            RaidScreen.Shown.TrialSelect();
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
            MatchNeed(campaign.Raid.Bots.Count == campaign.Raid.SquadsHere, $"{campaign.Raid.Bots.Count} squads of bots instead of all");
            MatchPass(matchStep == 1 ? "plays against bots because nobody came" : "is in a raid against bots", now);
            if (matchStep == 4) FinishAloneTrial(); else local.Damage(9999);
        }

        private void UpdateMatchTrial(long now)
        {
            if (session == null || !session.CampaignSeed.HasValue || !session.Playing || !player) { if (matchStep == 2 || matchStep == 3) RaidTrialClock(now); return; }
            RaidTrialClock(now);
            if (MatchKind == "group") { MatchGroupPlays(now); return; }
            if (ownTrial == "solo") { MatchAlonePlays(now); return; }
            if (matchStep == 2)
            {
                if (session.Tracks.Count != 1) return;
                if (matchPlays == 0) matchPlays = now;
                ulong other = session.Tracks.Keys.First();
                MatchNeed(session.Raid && matched && !session.Teammate(other), "they are not enemies");
                MatchNeed(!session.IsVoiceMuted(other), "the stranger is muted");
                MatchNeed(RaidMods.Even, "Sprint Bob still runs");
                if (now - matchPlays < 20000) return;
                if (!guest)
                {
                    MatchNeed(campaign.Raid.Bots.Count == campaign.Raid.SquadsHere, $"{campaign.Raid.Bots.Count} squads of bots instead of all");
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
            if (matchStep == 2 && now - matchAt > (MatchKind == "group" ? 330000 : 240000) || matchStep == 3 && now - matchAt > 120000) throw new TimeoutException("Match trial stalled at " + matchStep);
        }
    }
}
