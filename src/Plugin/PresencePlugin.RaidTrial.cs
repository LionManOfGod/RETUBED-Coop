using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two players enter a raid as enemies. One gets out through the last exit, or is
        // shot in the head. The host leaves later, and both meet in the Hub again.
        private static readonly string raidTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID");
        private int raidStep;
        private long raidAt;
        private float raidHealth;

        private void RaidPass(string text) => Debug.Log($"[OwnTrial] PASS {ownTrial} {text}");
        private void RaidNeed(bool good, string what) { if (!good) throw new InvalidOperationException("Raid trial: " + what); }

        private long raidSaidAt;
        private int raidFrames;
        private void UpdateRaidTrial(long now)
        {
            if (CensusTrial.On && !guest && session.Playing) CensusTrial.Tick(campaign?.Raid);
            if (raidTrial == "runs") { UpdateRunTrial(now); return; }
            if (raidTrial == "solo") return;
            if (raidTrial == "sounds") { UpdateSoundTrial(now); return; }
            if (raidTrial == "trio") { UpdateTrioTrial(now); return; }
            if (raidTrial == "triohub") { UpdateTrioHubTrial(); return; }
            if (raidTrial == "trioraid") { UpdateTrioRaidTrial(now); return; }
            if (raidTrial == "againsthost") { UpdateAgainstRaidTrial(now); return; }
            if (raidTrial is "impact" or "doors") { UpdateImpactTrial(now); return; }
            if (raidTrial == "outfits") { UpdateOutfitTrial(); return; }
            if (LevelHostTrial) { UpdateLevelHostTrial(); return; }
            if (MeetingTrial) { UpdateMeetingTrial(); return; }
            if (BestHostTrial) { UpdateBestHostTrial(); return; }
            if (raidTrial is "homes" or "homeschute" or "homesgrind") { UpdateHomeTrial(); return; }
            if (raidTrial == "modes") { UpdateModeTrial(); return; }
            if (ServerTrial) { UpdateServerTrial(); return; }
            if (raidTrial == "timmys") { UpdateTimmyTrial(now); return; }
            if (raidTrial == "goals") { UpdateGoalTrial(now); return; }
            if (guest && enemies != null) WoundsInTrial();
            raidFrames++;
            if (now > raidSaidAt + 10000)
            {
                if (raidStep > 0 && campaign?.Raid != null && session.CampaignSeed.HasValue)
                {
                    Debug.Log($"[Raid] step={raidStep} frame={(now - raidSaidAt) / (float)raidFrames:F0} ms alarm={session.ExitAlarm} door={campaign.Raid.TrialDoor.IsLocked} health={player.CurrentHealth} {(guest ? "" : local.Phase.ToString())}");
                    Debug.Log($"[Raid] exits: last {campaign.ExitState(campaign.Raid.TrialExit(true), player.Head.position)}; hidden {campaign.ExitState(campaign.Raid.TrialExit(false), player.Head.position)}");
                }
                if ((raidTrial == "bots" || raidTrial == "walk") && !guest && campaign?.Raid != null) foreach (var squad in campaign.Raid.Bots) Debug.Log($"[Bots] {squad.Squad} " + squad.State);
                raidSaidAt = now;
                raidFrames = 0;
            }
            bool hub = !session.CampaignSeed.HasValue;
            var raid = campaign.Raid;
            if (raidStep == 0)
            {
                if (hub)
                {
                    if (raidTrial == "rescue" && (guest || session.PartyReady) && session.HasPage && session.Tracks.Count == 1) PrepareRescues();
                    if (guest || !session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { raidAt = 0; return; }
                    if (raidAt == 0) raidAt = now + 14000;
                    if (now < raidAt) return;
                    raidAt = now + 60000;
                    // Everybody goes in with full health, however hurt they were in the Hub.
                    local.Damage(local.Maximum * .4f);
                    foreach (var target in targets.Values) target.Member.Damage(target.Member.Maximum * .5f);
                    Debug.Log($"[Raid] In the Hub: {local.Health} and {string.Join(" ", targets.Values.Select(t => t.Member.Health))} health.");
                    PoseSession.TrialTwelve = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TWELVE") == "1";
                    int? seed = int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID_SEED"), out int wanted) ? wanted : (int?)null;
                    // A shop that is bought empty, so that something can restock afterward.
                    storage.Stock.Save("trial shop", CampaignStock.Restock.AfterLevel, new CampaignStock.Box[0]);
                    Debug.Log($"[Trio] {storage.Stock.LevelStockCount} shops keep what is left in them.");
                    RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Alone, seed), "it did not start");
                    return;
                }
                if (!session.Playing || session.Tracks.Count != 1) { raidAt = now + 8000; return; }
                if (now < raidAt) return;
                var other = session.Tracks.First();
                float apart = (At(other.Value.Latest.Head) - player.Head.position).magnitude;
                RaidNeed(session.Raid && !session.Teammate(other.Key) && session.OwnSquad != session.SquadOf(other.Key), "the squads are wrong");
                RaidNeed(!TagColor(other.Key).Equals(NameTag.Squad), "the other player has the wrong tag");
                RaidNeed(apart > 25, $"the starts are only {apart:F0} m apart");
                RaidNeed(Mathf.Abs(Player.PlayerDamageScale - .35f) < .001f, "the difficulty is not Normal");
                RaidPass($"entered the raid as squad {session.OwnSquad}, {apart:F0} m from the other, headset {player.Head.position.y - player.transform.position.y:F2} m up, {session.RaidStarts} starts wanted");
                raidStep = 1;
                raidAt = now + 1500;
                if (guest) return;
                RaidNeed(local.Health == local.Maximum && targets.Values.All(t => t.Member.Health == t.Member.Maximum), $"not everybody is healthy: {local.Health} and {string.Join(" ", targets.Values.Select(t => t.Member.Health))}");
                RaidPass("starts with full health for everybody");
                Ammo();
                Debug.Log($"[Raid] Trial: {Singleton<AIManager>.I.sosigs.Count(s => s && s.isActiveAndEnabled)} enemies awake, {raid.Sleeping} things asleep, {shared.Count} shared items, {campaign.Doors.Count} doors.");
                RaidMode.UnlockMs = 15000;
                local.Damage(local.Health - local.Maximum * .1f); // Healing stops at 20%.
                raidHealth = local.Health;
                var victim = targets[other.Key];
                victim.RecordHit(player.AIEntity, victim.Member.Maximum * .02f);
                return;
            }
            if (now < raidAt) return;
            if (raidTrial == "rescue") { if (!hub) RescueInRaid(now, raid); return; }
            if (raidTrial == "rates") { if (!hub && raidStep == 1) UpdateRateTrial(now); return; }
            if (raidTrial == "sight") { if (!hub && raidStep == 1) UpdateSightTrial(now); return; }
            if (raidTrial == "cost") { if (!hub && raidStep == 1) UpdateCostTrial(now); return; }
            if (raidTrial == "squadcost") { if (!hub && raidStep == 1) UpdateSquadCost(now, raid); return; }
            if (raidTrial == "walk") { if (!hub) UpdateWalkTrial(now, raid); return; }
            if (raidTrial == "bots") { if (!hub) UpdateBotTrial(now, raid); return; }
            if (guest) RaidGuest(now, raid, hub); else RaidHost(now, raid, hub);
        }

        private void Ammo()
        {
            const string root = "extref://footlong.base/";
            RoundTypeDef Caliber(string round) => ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i && i.RefId.RefId == root + round).GetProperty<ItemRoundDef>().ParentType;
            string Given(string round, params string[] tray) => RaidLoot.Dispense(Caliber(round), tray.Select(t => root + t))?.Item.RefId.RefId.Substring(root.Length);
            string small = Given("Round_22Short_LRN", "SharpsPepperbox"), nine = Given("Round_9x19mm_FMJ_115gr", "G17"), mixed = Given("Round_32ACP_FMJ_71gr", "S9RDerringer", "Vz68Skorpion_Magazine_20rd");
            Debug.Log($"[Raid] Dispensers give {small}, {nine} and {mixed}.");
            RaidNeed(small == "Round_22Short_LRN" && nine?.IndexOf("Frang", StringComparison.OrdinalIgnoreCase) >= 0 && mixed != "Round_32ACP_FMJ_71gr", "the dispensers give the wrong rounds");
            RaidPass("gets standard rounds for a small derringer only");
        }

        private void StandAt(SosigGrinder grinder)
        {
            RaidNeed(UnityEngine.AI.NavMesh.SamplePosition(grinder.GetPosition(), out var floor, 4, UnityEngine.AI.NavMesh.AllAreas), "no floor at the exit");
            player.Teleport(floor.position + Vector3.up * .05f, Vector3.forward);
        }
        private void Pull(SosigGrinder grinder)
        {
            Debug.Log($"[Raid] Pulls exit {campaign.ExitState(grinder, player.Head.position)}");
            grinder.GrindPlayer();
        }

        private void RaidHost(long now, RaidMode raid, bool hub)
        {
            if (raidStep == 1)
            {
                if (now < raidAt + 5000) return;
                float gained = local.Health - raidHealth;
                RaidNeed(gained > local.Maximum * .015f && gained < local.Maximum * .09f, $"healed {gained} of {local.Maximum}");
                RaidPass($"heals slowly: {gained / local.Maximum:P1} in about five seconds");
                // One enemy falls to the guest, as the game sees it.
                var source = player.GetDamageSource();
                source.entity = targets.First().Value.Id;
                var fallen = Singleton<AIManager>.I.sosigs.First(s => s && s.body && !s.body.Dead && RaidBots.Of(s) == null && s.profile && !s.profile.IsCivilian);
                fallen.body.Die(new Footlong.Damage.DamageSummary { source = source, amount = 10 });
                var tally = session.TallyOf(targets.First().Key);
                RaidNeed(tally.Kills == 1 && tally.Points == fallen.profile.killPoints, $"the guest's kill does not count: {tally.Kills} {tally.Points}");
                RaidPass($"counts the guest's kill, {tally.Points} points");
                raidStep = 2;
                raidAt = now + 2000;
                if (raidTrial == "death")
                {
                    var victim = targets.First();
                    victim.Value.RecordHit(player.AIEntity, victim.Value.Member.Maximum * 2);
                }
                else RaidMode.Touched(raid.TrialDoor);
            }
            else if (raidStep == 2)
            {
                ulong other = session.Raiders.First(id => id != session.LocalId);
                var want = raidTrial == "death" ? PoseSession.RaidMark.Dead : PoseSession.RaidMark.Extracted;
                if ((session.MarkOf(other) & want) == 0) return;
                if (raidAt < now - 100000) throw new TimeoutException();
                RaidNeed(session.Playing && !session.Returning, "the raid ended for the host too");
                RaidPass(raidTrial == "death" ? "sees the other player dead and stays" : "sees the other player leave and stays");
                raidStep = 3;
                raidAt = now + 8000;
                StandAt(raid.TrialExit(false));
            }
            else if (raidStep == 3)
            {
                // Nobody gets out: the game does not count that as a finished level.
                if (raidTrial == "death") local.Damage(local.Maximum * 4); else Pull(raid.TrialExit(false));
                raidStep = 4;
            }
            else if (raidStep == 4 && hub && session.Tracks.Count == 1 && session.PartyReady)
            {
                RaidPass("is back in the Hub with the other player");
                RaidNeed(storage.Stock.LevelStockCount == 0 && (raidTrial != "death" || SharedStores.Restocked == 1), $"{storage.Stock.LevelStockCount} shops stay empty, {SharedStores.Restocked} restocked");
                RaidPass("finds the shops full again" + (raidTrial == "death" ? " although everybody died" : ""));
                raidStep = 5;
                raidAt = now + 6000;
            }
            else if (raidStep == 5) FinishAloneTrial();
        }

        private void RaidGuest(long now, RaidMode raid, bool hub)
        {
            if (raidStep == 1)
            {
                ulong leader = session.Tracks.Keys.First();
                if (!TagColor(leader).Equals(NameTag.Marked)) return;
                RaidPass("sees who hurt their squad in red");
                raidStep = 2;
            }
            else if (raidStep == 2)
            {
                if (hub || raidTrial == "death") { if (hub) { RaidPass("died and is back in the Hub before the raid ends"); raidStep = 5; } return; }
                if (session.ExitAlarm.State == 1 && raidHealth == 0)
                {
                    raidHealth = 1;
                    RaidNeed(raid.SirenPlays, "the exit has no siren");
                    RaidPass("hears the last exit");
                }
                if (session.ExitAlarm.State != 2 || raid.TrialDoor.IsLocked) return;
                StandAt(raid.TrialExit(true));
                raidStep = 3;
                raidAt = now + 3000;
            }
            else if (raidStep == 3)
            {
                RaidNeed(raid.GatesOpen == raid.Gates, $"{raid.Gates - raid.GatesOpen} of {raid.Gates} item destroyers are shut");
                RaidPass($"{raid.Gates} item destroyers stand open");
                Pull(raid.TrialExit(true));
                raidStep = 4;
            }
            else if (raidStep == 4 && hub) { RaidPass("got out alone and is back in the Hub"); raidStep = 5; }
            else if (raidStep == 5 && session.Tracks.Count == 1 && session.HasPage)
            {
                RaidPass("meets the host in the reopened room");
                raidStep = 6;
                raidAt = now + 2500;
            }
            else if (raidStep == 6) FinishAloneTrial();
        }
    }
}
