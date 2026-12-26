using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The Timmies' plain guns: each fires, reloads, is lost and picked up again, and lies there loaded in the end.
        private static readonly string[] timmyGuns = { "G17Gen3", "Model37_Stakeout", "HPoint380", "PPC" };
        private readonly int[] timmyLeft = new int[4], timmyShots = new int[4], timmyLoads = new int[4], timmyLost = new int[4];
        private readonly bool[] timmyBack = new bool[4];
        private readonly List<Sosig> timmyFoes = new List<Sosig>();
        private readonly HashSet<string> timmySeen = new HashSet<string>();
        private SosigProfile timmyFoe;

        private void UpdateTimmyTrial(long now)
        {
            if (!session.CampaignSeed.HasValue)
            {
                if (!session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { rescueAt = 0; return; }
                PrepareRescues();
                RunSquads.Others.Value = 0;
                if (guest) return;
                if (rescueAt == 0) rescueAt = now + 14000;
                if (now < rescueAt) return;
                rescueAt = now + 60000;
                campaign.StartOwnTrial();
                return;
            }
            if (!session.Playing) return;
            if (guest)
            {
                foreach (var view in enemies.Bots)
                    if (view.Figure != null && view.Figure.Meshes > 0) timmySeen.Add(view.BotNumber.ToString());
                if (goalStep == 0 && timmySeen.Count == 4) { goalStep = 1; goalAt = now + 30000; RaidPass("sees all four guns"); }
                if (goalStep == 1 && now > goalAt && !enemies.Bots.Any()) { goalStep = 2; FinishAloneTrial(); }
                return;
            }
            if (goalAt == 0) goalAt = now + 7000;
            if (now < goalAt) return;
            if (goalStep == 0)
            {
                goalHome = player.Head.position;
                RunSquads.Far = 9999;
                timmyFoe = Singleton<AIManager>.I.sosigs.First(a => a && a.isActiveAndEnabled && a.profile && a.team == AIManager.Team.Hostile && RaidBots.Of(a) == null).profile;
                var squad = Only(RaidBots.Kind.Timmy);
                RaidNeed(squad.Members.Select(m => m.Arm.Gun.name).SequenceEqual(timmyGuns), "a Timmy has another gun");
                RaidNeed(squad.Members.All(m => m.Held && m.Held.Gun), "a Timmy has no gun");
                foreach (var m in squad.Members) timmyLeft[m.Number - 1] = m.Held.Gun.RoundsLeft;
                GoalNext(1, now + 1000, 0);
                goalSaid = now + 200000;
                goalMoved = 0;
                return;
            }
            goalAt = now;
            var bots = RunSquads.Bots.FirstOrDefault();
            if (goalStep == 2 && now >= goalMoved)
            {
                goalMoved = now + 5000;
                foreach (var m in bots.Members.Where(m => !m.Held))
                    Debug.Log($"[Goal] {m.Name} at {m.Body.transform.position:F1} wants {(m.Dropped ? m.Dropped.transform.position.ToString("F1") : "nothing")}, goal {m.Mind.Goal:F1}, hand free={m.Body.hands.DominantHand.Available}, does {m.Body.brain.CurrentBehavior?.GetType().Name}");
            }
            RaidNeed(now < goalSaid, $"step {goalStep} takes too long: shots {string.Join(" ", timmyShots)} reloads {string.Join(" ", timmyLoads)}");
            if (goalStep is 1 or 2)
                foreach (var body in Singleton<AIManager>.I.sosigs.ToArray())
                    if (body && !timmyFoes.Contains(body) && RaidBots.Of(body) == null && !SosigNPCSpawner.All.Any(s => s && s.Sosig == body)) Destroy(body.gameObject);
            if (goalStep == 1)
            {
                timmyFoes.RemoveAll(f => !f || f.Dead);
                foreach (var m in bots.Members)
                {
                    int n = m.Number - 1;
                    RaidNeed(m.Alive, m.Name + " died");
                    if (!m.Held || !m.Held.Gun) continue;
                    int left = m.Held.Gun.RoundsLeft;
                    if (left < timmyLeft[n]) timmyShots[n] += timmyLeft[n] - left;
                    if (left > timmyLeft[n]) timmyLoads[n]++;
                    timmyLeft[n] = left;
                    // Something to shoot at, that does not shoot back.
                    if (now >= goalMoved && timmyFoes.Count < 4 && timmyLoads[n] == 0)
                    {
                        var at = m.Body.transform.position;
                        for (int i = 0; i < 48; i++)
                            if (NavMesh.SamplePosition(at + m.Body.transform.rotation * Quaternion.Euler(0, i * 15, 0) * Vector3.forward * (5 - i / 24 * 2), out var floor, 1, NavMesh.AllAreas) && !NavMesh.Raycast(at, floor.position, out _, NavMesh.AllAreas))
                            {
                                var foe = Singleton<AIManager>.I.SpawnSosig(timmyFoe, floor.position, Quaternion.LookRotation(floor.position - at), AIManager.Team.Hostile, true, 77);
                                foe.brain.enabled = false;
                                timmyFoes.Add(foe);
                                break;
                            }
                    }
                }
                if (now >= goalMoved) { goalMoved = now + 4000; Debug.Log($"[Goal] shots {string.Join(" ", timmyShots)} reloads {string.Join(" ", timmyLoads)} foes={timmyFoes.Count}"); }
                if (timmyLoads.Any(l => l == 0)) return;
                RaidPass($"saw every Timmy fire and reload: {string.Join(", ", timmyGuns.Select((g, i) => $"{g} {timmyShots[i]} shots"))}");
                foreach (var foe in timmyFoes) if (foe) Destroy(foe.gameObject);
                foreach (var m in bots.Members)
                {
                    // One has lost his by himself.
                    if (!m.Held) { timmyLost[m.Number - 1] = m.Dropped ? TimmyRounds(m) : 0; continue; }
                    timmyLost[m.Number - 1] = m.Held.Gun.RoundsLeft;
                    m.Held.ForceDrop();
                }
                GoalNext(2, now + 1500, 0);
                goalSaid = now + 60000;
            }
            else if (goalStep == 2)
            {
                foreach (var m in bots.Members)
                {
                    int n = m.Number - 1;
                    if (timmyBack[n] || !m.Held || !m.Held.Gun) continue;
                    timmyBack[n] = true;
                    RaidNeed(m.Held.Gun.RoundsLeft == System.Math.Max(1, timmyLost[n]), $"{m.Name} lost {timmyLost[n]} rounds and has {m.Held.Gun.RoundsLeft}");
                }
                if (timmyBack.Any(b => !b) || bots.Members.Any(m => !m.Held || !m.Held.Gun)) return;
                RaidPass("saw every Timmy pick up his gun again with " + string.Join(", ", timmyLost));
                foreach (var m in bots.Members)
                {
                    timmyLost[m.Number - 1] = m.Held.Gun.RoundsLeft;
                    m.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                }
                GoalNext(3, now + 2500, 0);
                goalSaid = now + 30000;
            }
            else if (goalStep == 3)
            {
                if (bots.Members.Any(m => !m.Dropped)) return;
                foreach (var m in bots.Members)
                {
                    int had = TimmyRounds(m);
                    Debug.Log($"[Goal] {m.Arm.Gun.name} lies there with {had} of {timmyLost[m.Number - 1]} rounds.");
                    RaidNeed(had == timmyLost[m.Number - 1], $"{m.Arm.Gun.name} has {had} of {timmyLost[m.Number - 1]} rounds");
                }
                RaidPass("found all four guns with the rounds that were left");
                GoalNext(4, now + 35000, 0);
                goalSaid = now + 90000;
                RunSquads.TrialClear();
            }
            else FinishAloneTrial();
        }

        private static int TimmyRounds(RaidBots.Bot bot)
        {
            var gun = bot.Dropped.GetComponentInChildren<FirearmBase>();
            var mag = bot.Arm.Mag ? gun.GetMagazineWell(0)?.CurrentMagazine : RaidBots.Tube(bot.Dropped);
            return (mag ? mag.RoundCount() : 0) + (gun.GetBarrel(0).chamber.LoadedRound() is { } round && !round.fired ? 1 : 0);
        }
    }
}
