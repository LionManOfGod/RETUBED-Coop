using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PortCompat;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The Timmies walk about and go through a door while nobody is near. Then the host
        // comes close and fights them, and two of them fall. The guest looks on.
        private float botClosest = float.MaxValue;
        private long botMoved;
        private int botShots, botScares, botPictures;
        // A short tone for every line of every bot, in a zip as the recorder page makes it.
        internal static void VoicesInTrial()
        {
            using var zip = new System.IO.Compression.ZipArchive(System.IO.File.Create(System.IO.Path.Combine(VoiceBank.Folder, "trial (1).zip")), System.IO.Compression.ZipArchiveMode.Create);
            for (int kind = 0; kind < RaidBots.Kinds; kind++)
                for (int number = 1; number <= RaidBots.StyleOf(kind).Most; number++)
                    // Who has real recordings keeps them.
                    if (!VoiceBank.Own().Any(f => System.IO.Path.GetFileName(f) == BotVoice.Character(kind, number) + ".zip")) foreach (string line in BotVoice.Moments.Keys)
                    {
                        // One that falls back to another moment.
                        if (line == "cut") continue;
                        using var to = new System.IO.BinaryWriter(zip.CreateEntry("voices/" + BotVoice.Character(kind, number) + "/" + line + "-2.wav").Open());
                        int count = 12000;
                        to.Write(0x46464952); to.Write(36 + count * 2); to.Write(0x45564157);
                        to.Write(0x20746d66); to.Write(16); to.Write((short)1); to.Write((short)1); to.Write(24000); to.Write(48000); to.Write((short)2); to.Write((short)16);
                        to.Write(0x61746164); to.Write(count * 2);
                        for (int i = 0; i < count; i++) to.Write((short)(8000 * Mathf.Sin(i * .1f)));
                    }
        }

        private void VoicesHeard(int least)
        {
            RaidNeed(BotVoice.Heard.Count >= least, $"only {BotVoice.Heard.Count} recordings were played");
            RaidPass($"heard {BotVoice.Said} recorded lines, {BotVoice.Heard.Count} different: {string.Join(" ", BotVoice.Heard)}");
        }

        // Nobody goes near them. They have to walk about anyway.
        private void UpdateWalkTrial(long now, RaidMode raid)
        {
            if (raidStep == 1) { raidStep = 2; raidAt = now; }
            if (raidStep != 2) return;
            if (local.Health < local.Maximum * .6f) local.Heal(local.Maximum);
            if (now < raidAt + 200000) return;
            raidStep = 3;
            if (guest) { FinishAloneTrial(); return; }
            RaidNeed(raid.Bots.Count == raid.SquadsHere, "squads are missing");
            foreach (var squad in raid.Bots)
            {
                Debug.Log($"[Bots] {squad.Squad} walked {squad.Walked:F0} m, up to {squad.Strayed:F0} m from their start.");
                RaidNeed(squad.Strayed > 12 || squad.Members.All(m => !m.Alive), $"the {squad.Squad} squad stays where it began: " + squad.State);
            }
            RaidPass("saw every squad walk away from its start");
            FinishAloneTrial();
        }

        // Breakers: a civilian 9 m away, with a guard who stands still right in between. The guard does not save anybody.
        private Sosig botCivilian, botShield;
        private bool civiliansDone;
        private bool CivilianTrial(long now, RaidBots bots)
        {
            if (civiliansDone) return true;
            var manager = Singleton<AIManager>.I;
            var one = bots.Members.FirstOrDefault(b => b.Alive && b.Body.isActiveAndEnabled)?.Body;
            if (!botCivilian && one && now > raidAt + 4000)
            {
                var guard = manager.sosigs.First(a => a && a.profile && a.team == AIManager.Team.Hostile && RaidBots.Of(a) == null && !a.profile.IsCivilian).profile;
                var kind = ContentLoadManager.GetAssetsOfType<SosigProfile>().First(p => p && p.IsCivilian);
                Debug.Log($"[Bots] Civilians in this map: {manager.sosigs.Count(s => s && s.profile && s.profile.IsCivilian)}, on the side of {string.Join(" ", manager.sosigs.Where(s => s && s.profile && s.profile.IsCivilian).Select(s => s.team).Distinct())}. Kind {kind.name}.");
                for (int i = 0; i < 48 && !botCivilian; i++)
                {
                    var way = Quaternion.Euler(0, i * 15, 0) * one.transform.forward;
                    float far = i < 24 ? 9 : 6;
                    if (!NavMesh.SamplePosition(one.transform.position + way * far, out var there, .5f, NavMesh.AllAreas) || NavMesh.Raycast(one.transform.position, there.position, out _, NavMesh.AllAreas) ||
                        !NavMesh.SamplePosition(one.transform.position + way * (far - 2), out var between, .3f, NavMesh.AllAreas)) continue;
                    botCivilian = manager.SpawnSosig(kind, there.position, Quaternion.LookRotation(way), AIManager.Team.Hostile, true, 78);
                    botCivilian.brain.neutralSecurity = true;
                    botShield = manager.SpawnSosig(guard, between.position, Quaternion.LookRotation(way), AIManager.Team.Hostile, true, 79);
                    botShield.brain.enabled = false;
                }
                RaidNeed(botCivilian || now < raidAt + 60000, "no room for a civilian near the Breakers");
                if (botCivilian) raidAt = now;
                return false;
            }
            if (!botCivilian && raidAt + 60000 > now) return false;
            RaidNeed(botCivilian == null ? false : botCivilian.body.Dead || now < raidAt + 60000, "the civilian lives: " + bots.State);
            if (!botCivilian.body.Dead) return false;
            RaidPass($"saw the Breakers kill a civilian behind a guard after {(now - raidAt) / 1000} s, {RaidBots.ShotsPast} shots with a guard in the way, guard alive {!botShield.body.Dead}");
            RaidNeed(RaidBots.ShotsPast > 0, "no Breaker fired with a guard in the way");
            civiliansDone = true;
            raidAt = now;
            return true;
        }

        // A guard that is awake beside the squad: they are on one side.
        private Sosig botFriend;
        private int botQuarrels;

        private void UpdateBotTrial(long now, RaidMode raid)
        {
            if (guest) { BotGuest(now); return; }
            var bots = raid.Bots.FirstOrDefault();
            if (raidStep == 1)
            {
                if (bots == null || !raid.BotsReady) { RaidNeed(now < raidAt + 20000, "no bots came"); return; }
                RaidNeed(raid.Bots.Select(b => b.Squad).Distinct().Count() == raid.SquadsHere && raid.Bots.Count == raid.SquadsHere, $"{raid.Bots.Count} squads instead of all");
                Debug.Log("[Bots] Squads: " + string.Join(", ", raid.Bots.Select(b => $"{b.Members.Count} {b.Squad}")));
                RaidNeed(bots.Members.All(b => b.Figure != null && b.Figure.Meshes > 0 && b.Figure.Hands == (b.Second != null ? 1 : 2) && (b.Second == null || b.Second.Figure?.Meshes > 0 && b.Second.Figure.Hands == 1)), "a bot has no gun or hands");
                var spot = bots.Members[0].Body.transform.position;
                float apart = Mathf.Min((spot - player.Head.position).magnitude, targets.Values.Min(t => (t.HeadPosition - spot).magnitude));
                RaidPass($"has {bots.Members.Count} {bots.Squad} with guns in their hands, {apart:F0} m away");
                // The other squads would come and end it early.
                foreach (var other in raid.Bots.Skip(1).SelectMany(b => b.Members)) if (other.Alive) other.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                raidStep = bots.Squad == RaidBots.Kind.Stalker ? 10 : 2;
                raidAt = now;
            }
            else if (raidStep >= 10) StalkerTrial(now, bots);
            else if (raidStep == 2)
            {
                if (bots.Squad == RaidBots.Kind.Breaker && !CivilianTrial(now, bots)) return;
                if (bots.Breached == 0 && now < raidAt + 110000) return;
                // Whether they come to a closed door depends on the map.
                if (bots.Breached > 0) RaidPass($"saw them breach a door after {(now - raidAt) / 1000} s"); else Debug.Log("[Bots] They came to no closed door: " + bots.State);
                raidStep = 3;
                raidAt = now;
                botShots = 0;
            }
            else if (raidStep == 3 || raidStep == 4 && botShots == 0 && now > botMoved + 4000)
            {
                botMoved = now;
                // Ends up where they can see the host.
                var one = (bots.Members.FirstOrDefault(b => b.Alive && b.Body.isActiveAndEnabled) ?? bots.Members.First(b => b.Alive)).Body;
                var chest = one.body.links[2].transform.position;
                string Mind(Sosig a) => $"{a.name} threat={a.brain.HasMainThreat} seen={a.brain.MainThreatSeeDuration:F1} armed={a.brain.Armed} fear={a.brain.IsDemoralized} neutral={a.brain.neutralSecurity} team={a.team} {a.brain.CurrentBehavior?.GetType().Name} {(a.body.HeadLink.transform.position - player.Head.position).magnitude:F1} m clear={!Physics.Linecast(a.body.HeadLink.transform.position, player.Head.position, out var hit, ~0, QueryTriggerInteraction.Ignore)} {(hit.collider ? hit.collider.name : "")}";
                foreach (var a in Singleton<AIManager>.I.sosigs.Where(s => s && s.isActiveAndEnabled && s.brain).OrderBy(s => (s.transform.position - player.Head.position).sqrMagnitude).Take(5)) Debug.Log("[Bots] mind " + Mind(a));
                for (int i = 0; i < 96; i++)
                {
                    var at = one.transform.position + Quaternion.Euler(0, i * 15, 0) * one.transform.forward * (new[] { 6, 3.5f, 9, 2 }[i / 24] + (bots.Squad == RaidBots.Kind.Breaker ? 4.5f : 0));
                    if (!NavMesh.SamplePosition(at, out var floor, 1, NavMesh.AllAreas) || NavMesh.Raycast(one.transform.position, floor.position, out _, NavMesh.AllAreas) ||
                        Singleton<AIManager>.I.EnvironmentLineCast(chest, floor.position + Vector3.up * 1.5f)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(chest - floor.position, Vector3.up));
                    break;
                }
                if (raidStep == 4) return;
                var guard = Singleton<AIManager>.I.sosigs.First(a => a && a.profile && a.team == AIManager.Team.Hostile && RaidBots.Of(a) == null && !a.profile.IsCivilian).profile;
                for (int i = 0; i < 24 && !botFriend; i++)
                    if (NavMesh.SamplePosition(one.transform.position + Quaternion.Euler(0, i * 15, 0) * Vector3.forward * 2.5f, out var beside, 1, NavMesh.AllAreas) && !NavMesh.Raycast(one.transform.position, beside.position, out _, NavMesh.AllAreas))
                        botFriend = Singleton<AIManager>.I.SpawnSosig(guard, beside.position, one.transform.rotation, AIManager.Team.Hostile, true, 77);
                RaidNeed(botFriend, "no room for a guard beside them");
                PortGameEvents.Shot += CountBotShot;
                raidStep = 4;
                raidAt = now;
            }
            else if (raidStep == 4)
            {
                if (local.Health < local.Maximum * .6f) local.Heal(local.Maximum);
                foreach (var (item, from) in bots.Flying) if (item) flown = Mathf.Max(flown, (item.transform.position - from).magnitude);
                if (botFriend)
                    foreach (var one in bots.Members.Where(m => m.Alive).Select(m => m.Body))
                        if (one.brain.HasMainThreat && one.brain.MainThreat.entity == botFriend.AIEntity || botFriend.brain.HasMainThreat && botFriend.brain.MainThreat.entity == one.AIEntity) botQuarrels++;
                // Away before the first one goes off.
                if (bots.Squad == RaidBots.Kind.Breaker && (bots.Thrown < 2 || TwinGuns.Together < 6) && now < raidAt + 60000) return;
                if (now < raidAt + 25000 && botShots < 40 && bots.Thrown < 2) return;
                RaidNeed(botShots > 5, "they did not shoot: " + bots.State);
                RaidNeed(botQuarrels == 0 && bots.Members.All(m => m.Body.team == AIManager.Team.Hostile), $"they and the guard went for each other {botQuarrels} times");
                RaidPass($"saw them leave the guard beside them alone, alive {botFriend && !botFriend.Dead}");
                RaidPass($"was shot at {botShots} times in {(now - raidAt) / 1000} s");
                Debug.Log($"[Bots] Threw {bots.Thrown}, kept: {bots.Kept}.");
                botScares = bots.Members.Sum(b => b.Mind.Scares);
                var hurt = bots.Members.Last(b => b.Alive).Body.body;
                foreach (int part in new[] { 2, 1 }) ShootInTrial(hurt.links[part], -hurt.links[part].transform.forward);
                Debug.Log($"[Wounds] Host passed on {WoundRelay.Sent}.");
                bots.Members.First(b => b.Alive).Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                raidStep = 5;
                raidAt = now;
                grenadeSeen = false;
                // The host stands close, and Breaker 1 leaves something behind.
                if (bots.Squad == RaidBots.Kind.Breaker)
                    for (int i = 0; i < 72; i++)
                    {
                        var far = chestSpot(bots) + Quaternion.Euler(0, i * 25, 0) * Vector3.forward * (16 - i % 6);
                        if (!NavMesh.SamplePosition(far, out var floor, 1, NavMesh.AllAreas) || !Singleton<AIManager>.I.EnvironmentLineCast(floor.position + Vector3.up * 1.6f, chestSpot(bots))) continue;
                        player.Teleport(floor.position + Vector3.up * .05f, player.Head.forward);
                        break;
                    }
            }
            else if (raidStep == 5)
            {
                if (local.Health < local.Maximum * .8f) local.Heal(local.Maximum);
                grenadeSeen |= bots.LastGrenade && bots.LastGrenade.PinPulled();
                if (now < raidAt + 3000) return;
                bool nervous = bots.Squad == RaidBots.Kind.Timmy || bots.Squad == RaidBots.Kind.Magpie;
                RaidNeed(nervous == (bots.Members.Sum(b => b.Mind.Scares) > botScares || bots.Members.Any(b => b.Mind.Scared)), "fear is wrong for " + bots.Squad);
                RaidNeed(bots.Drops > 0, "no gun was dropped");
                var dropped = bots.Members.First(b => !b.Alive && b.Dropped).Dropped;
                var gun = dropped.GetComponentInChildren<FirearmBase>();
                var mag = gun.GetMagazineWell(0).CurrentMagazine;
                RaidNeed(mag, "the dropped gun has no magazine");
                RaidNeed(shared.RegisteredItem(SharedItems.Primary(gun.GetComponent<Interactable>())), "the dropped gun is not shared");
                RaidPass($"found a real {gun.itemDef.name} with {mag.RoundCount()} rounds, and the others {(nervous ? "ran" : "stayed")}");
                PortGameEvents.Shot -= CountBotShot;
                raidStep = 6;
                raidAt = now + 12000;
            }
            else if (raidStep == 6)
            {
                if (local.Health < local.Maximum * .8f) local.Heal(local.Maximum);
                foreach (var (item, from) in bots.Flying) if (item) flown = Mathf.Max(flown, (item.transform.position - from).magnitude);
                if (now < raidAt) return;
                raidStep = 7;
                bool joker = bots.Squad == RaidBots.Kind.Breaker;
                RaidNeed(bots.Grenades == (joker ? 1 : 0) && (!joker || grenadeSeen && !bots.LastGrenade), $"the last grenade is wrong: {bots.Grenades}, seen={grenadeSeen}, gone={!bots.LastGrenade}");
                if (joker) RaidPass("saw Breaker 1 drop a live grenade, and it went off");
                RaidNeed(!joker || bots.Thrown > 1, "Breaker 2 hardly threw anything");
                RaidNeed(!joker || flown > 4, $"the grenades flew only {flown:F1} m");
                RaidNeed(!joker || TwinGuns.Together > 5 && GrenadeSense.Dodges > 0, $"two guns fired {TwinGuns.Single} and {TwinGuns.Together}, dodged {GrenadeSense.Dodges}");
                if (joker) RaidPass($"saw {TwinGuns.Together} shots from second guns, {TwinGuns.Reloads} double reloads and {GrenadeSense.Dodges} dodges");
                if (joker) RaidPass($"saw Breaker 2 throw {bots.Thrown} grenades, up to {flown:F0} m");
                Debug.Log("[Bots] " + bots.State); VoicesHeard(5); FinishAloneTrial(); }
        }

        private bool grenadeSeen;
        private float flown;
        private static Vector3 chestSpot(RaidBots bots) => bots.Members[0].Body.body.links[2].transform.position;

        private bool crewDone;
        private float crewFast, crewHurt;
        private int crewStage;
        private Vector3 crewAt;
        private float crewTime;
        // The Berserker beats the host and then the guest, and the Sniper shoots at the host from far away.
        private void CrewTrial(long now, RaidBots bots)
        {
            var brute = bots.Members[1];
            var sniper = bots.Members[2];
            bool Stand(Vector3 from, float least, float most, bool seen)
            {
                for (int i = 0; i < 300; i++)
                {
                    var spot = from + Quaternion.Euler(0, i * 37, 0) * Vector3.forward * (least + (most - least) * (i % 17) / 16f);
                    if (!NavMesh.SamplePosition(spot, out var floor, 1.5f, NavMesh.AllAreas) || (floor.position - from).magnitude < least * .8f ||
                        !NavMesh.CalculatePath(from, floor.position, NavMesh.AllAreas, stalkerWay) || stalkerWay.status != NavMeshPathStatus.PathComplete ||
                        seen == Physics.Linecast(floor.position + Vector3.up * 1.6f, from + Vector3.up * 1.6f)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(from - floor.position, Vector3.up));
                    return true;
                }
                return false;
            }
            // Both at the ends of a clear line.
            bool Range()
            {
                var from = sniper.Body.transform.position;
                for (int i = 0; i < 400; i++)
                {
                    var one = from + Quaternion.Euler(0, UnityEngine.Random.value * 360, 0) * Vector3.forward * UnityEngine.Random.value * 70;
                    if (!NavMesh.SamplePosition(one, out var a, 2, NavMesh.AllAreas)) continue;
                    var two = a.position + Quaternion.Euler(0, UnityEngine.Random.value * 360, 0) * Vector3.forward * UnityEngine.Random.Range(20, 40);
                    if (!NavMesh.SamplePosition(two, out var b, 2, NavMesh.AllAreas) || Physics.Linecast(a.position + Vector3.up * 1.5f, b.position + Vector3.up * 1.5f) ||
                        !NavMesh.CalculatePath(from, a.position, NavMesh.AllAreas, stalkerWay) || stalkerWay.status != NavMeshPathStatus.PathComplete) continue;
                    sniper.Body.brain.Locomotor.nav.Warp(a.position);
                    sniper.Body.body.Teleport(from, sniper.Body.transform.position);
                    player.Teleport(b.position + Vector3.up * .05f, Vector3.ProjectOnPlane(a.position - b.position, Vector3.up));
                    return true;
                }
                return false;
            }
            // The guards would shoot everybody here.
            if (raidStep == 23 && now > raidAt + 1500) foreach (var other in Singleton<AIManager>.I.sosigs.ToArray()) if (other && other.body && !other.body.Dead && RaidBots.Of(other) == null && (other.transform.position - sniper.Body.transform.position).sqrMagnitude < 60 * 60) other.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
            if (raidStep == 20)
            {
                foreach (var other in Singleton<AIManager>.I.sosigs.ToArray()) if (other && other.body && !other.body.Dead && RaidBots.Of(other) == null && (other.transform.position - brute.Body.transform.position).sqrMagnitude < 40 * 40) other.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                RaidNeed(bots.Members.Count == 3 && brute.Second?.Figure?.Meshes > 0 && brute.Figure.Hands == 1 && sniper.Held && brute.Body.body.wearing.Count(w => w && w.name.Contains("Headwear")) >= 2, "the crew is not complete");
                if (!Stand(brute.Body.transform.position, 11, 18, true) && !Stand(brute.Body.transform.position, 5, 11, true) && !Stand(brute.Body.transform.position, 8, 20, false)) { RaidNeed(now < raidAt + 20000, "nowhere to meet the Berserker"); return; }
                if (local.Phase == Life.Standing) local.Heal(local.Maximum);
                crewHurt = 0;
                crewAt = brute.Body.transform.position;
                crewTime = Time.time;
                Thrown = 0;
                raidStep = 21;
                raidAt = now;
                return;
            }
            if (raidStep == 21 || raidStep == 22)
            {
                if (Time.time > crewTime + .3f)
                {
                    float step = (brute.Body.transform.position - crewAt).magnitude / (Time.time - crewTime);
                    if (step < 15) crewFast = Mathf.Max(crewFast, step);
                    crewAt = brute.Body.transform.position;
                    crewTime = Time.time;
                }
                crewHurt = Mathf.Max(crewHurt, local.Maximum - local.Health);
                // The Stalker helps him. The host has to live through both.
                if (raidStep == 21 && local.Phase == Life.Standing && local.Health < local.Maximum * .7f) local.Heal(local.Maximum);
            }
            if (raidStep == 21)
            {
                // He waits near the Stalker until he sees somebody.
                if (brute.Fury.State == RaidBots.Rage.Wait && now > botMoved + 3000) { botMoved = now; if (!Stand(brute.Body.transform.position, 8, 18, true)) Stand(brute.Body.transform.position, 4, 11, true); }
                if (brute.Fury.Landed < 2 || Thrown == 0) { RaidNeed(now < raidAt + 60000, "the Berserker did not hit the host: " + brute.Fury.State + " " + bots.State); return; }
                if (local.Phase == Life.Standing) local.Heal(local.Maximum);
                RaidPass(FormattableString.Invariant($"was beaten by the Berserker: {brute.Fury.Landed} blows, {crewHurt:F0} health, thrown at {TrialGained:F1} m/s, he ran {crewFast:F1} m/s"));
                RaidNeed(crewFast > 4.2f, "the Berserker is too slow");
                // Out of his sight, and he goes to the guest.
                var there = targets.First();
                if (there.Value.Member.Phase == Life.Standing) there.Value.Member.Heal(there.Value.Member.Maximum);
                crewStage = brute.Fury.Landed;
                crewHurt = there.Value.Member.Health;
                NavMesh.SamplePosition(there.Value.HeadPosition + Vector3.down * 1.5f, out var beside, 6, NavMesh.AllAreas);
                var was = brute.Body.transform.position;
                brute.Body.brain.Locomotor.nav.Warp(beside.position);
                brute.Body.body.Teleport(was, brute.Body.transform.position);
                raidStep = 22;
                raidAt = now;
            }
            else if (raidStep == 22)
            {
                var one = targets.First().Value.Member;
                if (local.Phase == Life.Standing) local.Heal(local.Maximum);
                if (one.Health >= crewHurt || brute.Fury.Landed == crewStage) { RaidNeed(now < raidAt + 40000, "the Berserker did not hit the guest: " + brute.Fury.State); return; }
                if (now < raidAt + 1500) return;
                RaidPass($"saw the guest beaten: {brute.Fury.Landed - crewStage} blows, health {crewHurt:F0} to {one.Health:F0}");
                int drops = bots.Drops;
                brute.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                crewStage = drops;
                raidStep = 23;
                raidAt = now;
            }
            else if (raidStep == 23 && now > raidAt + 1500)
            {
                if (bots.Drops < crewStage + 2) { RaidNeed(false, "the brass knuckles were not dropped"); return; }
                if (local.Phase == Life.Standing) local.Heal(local.Maximum);
                if (!Range()) { RaidNeed(now < raidAt + 60000, "nowhere to be seen by the Sniper"); return; }
                crewStage = sniper.Scope.Shots;
                raidStep = 24;
                raidAt = now;
            }
            else if (raidStep == 24)
            {
                if (local.Maximum - local.Health > 1) Debug.Log($"[Bots] Trial: a shot took {local.Maximum - local.Health:F0} health.");
                if (local.Phase == Life.Standing) local.Heal(local.Maximum);
                // He goes on with the Stalker when he has lost his man.
                if (now > System.Math.Max(raidAt, rangeAt) + 15000) { rangeAt = now; Range(); }
                if (sniper.Scope.Shots < crewStage + 2 || RaidBots.Snipes == 0) { RaidNeed(now < raidAt + 90000, $"the Sniper did not shoot, laser {BotGear.Beams} times: " + bots.State); return; }
                RaidNeed(BotGear.Beams > 0, "no laser was shown");
                RaidPass($"was shot at by the Sniper {sniper.Scope.Shots} times, {(sniper.Body.transform.position - player.Head.position).magnitude:F0} m away, laser {BotGear.Beams} times");
                sniper.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                crewDone = true;
                raidStep = 10;
                raidAt = now;
            }
        }

        // The host turns his back until he is shot at, and then looks at the Stalker.
        private float stalkerNearest = float.MaxValue;
        private NavMeshPath stalkerWay;
        private Door hushDoor;
        private int hushMotors, hushButtons;
        private long clearedAt, rangeAt;
        // Guards and the facility's robots would end this trial. A detonator once blew the host up.
        private void ClearForTrial(long now)
        {
            if (now < clearedAt + 1000) return;
            clearedAt = now;
            foreach (var robot in FindObjectsByType<Weenie>(FindObjectsSortMode.None)) robot.gameObject.SetActive(false);
            foreach (var other in Singleton<AIManager>.I.sosigs.ToArray()) if (other && other.body && !other.body.Dead && RaidBots.Of(other) == null && (other.transform.position - player.Head.position).sqrMagnitude < 60 * 60) other.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
        }

        private void StalkerTrial(long now, RaidBots bots)
        {
            if (raidStep is >= 10 and <= 13 or >= 20 and <= 24) { ClearForTrial(now); bots.TrialSpot(session.LocalId); }
            stalkerWay ??= new NavMeshPath();
            if (raidStep >= 20) { CrewTrial(now, bots); return; }
            var one = bots.Members[0];
            // The other two have their own turn first.
            if (raidStep == 10 && !crewDone) { raidStep = 20; raidAt = now; return; }
            var way = Vector3.ProjectOnPlane(one.Body.body.HeadLink.transform.position - player.Head.position, Vector3.up);
            stalkerNearest = Mathf.Min(stalkerNearest, way.magnitude);
            void Turn(Vector3 to) => player.Teleport(player.transform.position, to);
            if (local.Health < local.Maximum * .6f) local.Heal(local.Maximum);
            if (raidStep == 10)
            {
                // Nobody else may end it.
                foreach (var other in Singleton<AIManager>.I.sosigs.ToArray()) if (other && other.body && !other.body.Dead && RaidBots.Of(other) == null && (other.transform.position - one.Body.transform.position).sqrMagnitude < 120 * 120) other.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                PortGameEvents.Shot += CountBotShot;
                // He follows whoever is nearest. That should be the host, around some corner.
                for (int i = 0; i < 200; i++)
                {
                    var spot = one.Body.transform.position + Quaternion.Euler(0, i * 37, 0) * Vector3.forward * (18 + i % 12);
                    if (!NavMesh.SamplePosition(spot, out var floor, 1, NavMesh.AllAreas) || NavMesh.CalculatePath(one.Body.transform.position, floor.position, NavMesh.AllAreas, stalkerWay) == false ||
                        stalkerWay.status != NavMeshPathStatus.PathComplete || !Physics.Linecast(floor.position + Vector3.up * 1.6f, one.Body.body.HeadLink.transform.position)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, -way);
                    break;
                }
                raidStep = 11;
            }
            if (raidStep == 11)
            {
                if (now > botMoved + 2000) { botMoved = now; Turn(-way); }
                if (botShots < 3) { RaidNeed(now < raidAt + 150000, $"the Stalker did not strike, nearest {stalkerNearest:F0} m: " + bots.State); return; }
                RaidPass($"was ambushed from behind after {(now - raidAt) / 1000} s, {way.magnitude:F0} m away");
                botPictures = bots.Flights;
                raidStep = 12;
                raidAt = now;
            }
            else if (raidStep == 12)
            {
                if (now > botMoved + 300) { botMoved = now; Turn(way); }
                if (bots.Hunting != RaidBots.Hunt.Flee) { RaidNeed(now < raidAt + 45000, "the Stalker did not flee: " + bots.State); return; }
                RaidPass($"saw the Stalker flee {(bots.Flights > botPictures ? "when looked at" : "after his shots")}");
                stalkerNearest = way.magnitude;
                botShots = 0;
                raidStep = 13;
                raidAt = now;
            }
            else if (raidStep == 13 && now > raidAt + 7000)
            {
                Debug.Log($"[Bots] The Stalker ran from {stalkerNearest:F0} m to {way.magnitude:F0} m and fired {botShots} times on the way.");
                foreach (int part in new[] { 2, 1 }) ShootInTrial(one.Body.body.links[part], -one.Body.body.links[part].transform.forward);
                one.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                raidStep = 14;
                raidAt = now;
            }
            else if (raidStep == 14 && now > raidAt + 3000)
            {
                RaidNeed(one.Dropped, "no gun was dropped");
                PortGameEvents.Shot -= CountBotShot;
                raidStep = 15;
                Debug.Log($"[Hush] On his own: {Hush.Motors} motors, {Hush.Buttons} buttons.");
                hushDoor = bots.TrialDoor(player.Head.position);
                RaidNeed(hushDoor, "no closed door to try");
                hushMotors = Hush.Motors;
                hushButtons = Hush.Buttons;
                Hush.Open(hushDoor, true);
                raidAt = now;
            }
            else if (raidStep == 15 && now > raidAt + 3000)
            {
                if (hushDoor.IsNotOpen && now < raidAt + 10000) return;
                RaidNeed(!hushDoor.IsNotOpen && Hush.Is(hushDoor) && Hush.Motors > hushMotors && Hush.Buttons > hushButtons,
                    $"his door is not quiet: open={!hushDoor.IsNotOpen} quiet={Hush.Is(hushDoor)} motors={Hush.Motors} buttons={Hush.Buttons}");
                // A player presses the button.
                ((DoorControlButton)HarmonyLib.AccessTools.Field(typeof(Door), "controlButton").GetValue(hushDoor)).Press();
                RaidNeed(!Hush.Is(hushDoor), "a door stays quiet for others");
                RaidPass("opened a door without a sound, and it sounds again for others");
                raidStep = 16;
                Debug.Log("[Bots] " + bots.State);
                VoicesHeard(3);
                FinishAloneTrial();
            }
        }

        private void CountBotShot(Vector3 at, UnityEngine.Object source)
        {
            if (source is SosigGun gun && gun.Holdable && gun.Holdable.heldBy != null && RaidBots.Of(gun.Holdable.heldBy.hands.sosig) != null) botShots++;
        }

        private void BotGuest(long now)
        {
            // The host ends the other squads at once.
            Enum.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BOTS"), true, out RaidBots.Kind tried);
            var seen = enemies.Bots.Where(b => b.BotKind == (int)tried).ToArray();
            // This guest is far away from them.
            BlastDisplay.Reach = 1000;
            grenadeSeen |= seen.Any(b => b.BotKind == (int)RaidBots.Kind.Breaker);
            if (raidStep == 1)
            {
                if (seen.Length < 1 || now < raidAt + 6000 || seen.Any(b => b.Figure == null)) return;
                RaidNeed(seen.All(b => (b.OwnShirt || b.BotKind == (int)RaidBots.Kind.Stalker && b.BotNumber > 1) && b.Figure.Hands == (RaidBots.HasTwo(b.BotKind, b.BotNumber) ? 1 : 2) && (b.Second != null) == (RaidBots.HasTwo(b.BotKind, b.BotNumber) || RaidBots.HasBlade(b.BotKind, b.BotNumber))), "a bot looks wrong here");
                OwnBodyInTrial("raid");
                RaidPass($"sees {seen.Length} bots in their shirts with hands on their guns");
                raidStep = 2;
                raidAt = now + 4000;
            }
            else if (raidStep == 2)
            {
                if (now >= raidAt && botPictures < 8)
                {
                    var one = seen.OrderBy(b => b.BotKind).ThenBy(b => b.BotNumber).ElementAtOrDefault(botPictures % Mathf.Max(1, seen.Length));
                    if (one != null && one.Figure != null && one.Limb(2))
                    {
                        var chest = one.Limb(2);
                        StashPanel.Capture(chest.position + chest.forward * 1.7f + chest.right * (botPictures % 2 == 0 ? .3f : -.8f) + Vector3.up * .15f, chest, $"bot-{botPictures}.png");
                    }
                    botPictures++;
                    raidAt = now + 6000;
                }
                if (!seen.Any(b => b.FiredWithWeapon)) return;
                RaidPass("sees them shoot");
                raidStep = 3;
                raidAt = now + 45000;
            }
            else if (raidStep == 3 && now > raidAt) {
                raidStep = 4;
                if (seen.Any(b => b.BotKind == (int)RaidBots.Kind.Stalker)) { RaidNeed(BotGear.Beams > 0 && Thrown > 0, $"no laser or no blow here: {BotGear.Beams}, {Thrown}"); RaidPass($"saw the laser {BotGear.Beams} times and was thrown {Thrown} times"); }
                RaidNeed(woundMarks > 0, $"no wounds are shown, heard of {EnemyReplication.Gashes}");
                RaidPass($"sees wounds: {EnemyReplication.Gashes} heard, {WoundPainter.Painted} painted, {WoundPainter.Bleeding} bleeding, {woundMarks:F0} on one body");
                if (seen.Any(b => b.BotKind == (int)RaidBots.Kind.Stalker) || Hush.Steps > 0)
                {
                    RaidNeed(Hush.Steps > 0 && Hush.Motors > 0, $"the Stalker is heard: silent steps={Hush.Steps} doors={Hush.Motors}");
                    RaidPass($"did not hear {Hush.Steps} steps and {Hush.Motors} doors of the Stalker");
                }
                if (grenadeSeen)
                {
                    RaidNeed(BlastDisplay.Natives > 0 && BlastDisplay.StandIns == 0, $"the grenade's blast is not shown: {BlastDisplay.Natives}, {BlastDisplay.StandIns} stand-ins");
                    RaidPass($"saw {BlastDisplay.Natives} grenades go off");
                }
                VoicesHeard(3); FinishAloneTrial(); }
        }
    }
}
