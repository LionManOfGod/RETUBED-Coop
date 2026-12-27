using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // One squad after the other in the first level, each until it has done what it is after.
        private int goalStep;
        private long goalAt, goalSaid, goalSwept;
        private Vector3 goalHome;
        private float goalFar;

        private RaidBots Only(RaidBots.Kind kind)
        {
            RunSquads.TrialClear();
            var rooms = Singleton<Facility>.I.levelGen.level.layout.rooms.Where(r => r.instance).Select(r => r.instance.transform.position).ToList();
            RunSquads.Spawn(kind, "the trial", new List<Vector3> { goalHome }, rooms, new System.Random(7), 7);
            RaidNeed(RunSquads.Bots.Count == 1, "no " + kind);
            return RunSquads.Bots[0];
        }

        private void GoalNext(int step, long now, int seconds) { goalStep = step; goalAt = now + seconds * 1000; }

        private void UpdateGoalTrial(long now)
        {
            if (!session.CampaignSeed.HasValue)
            {
                if (!session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { rescueAt = 0; return; }
                PrepareRescues();
                if (guest) return;
                if (rescueAt == 0) rescueAt = now + 14000;
                if (now < rescueAt) return;
                rescueAt = now + 60000;
                campaign.StartOwnTrial();
                return;
            }
            if (!session.Playing) return;
            if (local.Phase == Life.Standing && local.Health < local.Maximum * .9f) local.Heal(local.Maximum);
            if (guest)
            {
                if (goalAt == 0) goalAt = now + 60000;
                if (now >= goalSaid) { goalSaid = now + 5000; Debug.Log($"[Goal] guest shares {shared.States().Count()} things and sees {enemies.Bots.Count()} bots."); }
                if (enemies.Bots.Any()) { goalStep = 1; goalAt = now + 12000; }
                else if (goalStep == 1 && now > goalAt) { RaidPass("saw the squads go"); goalStep = 2; FinishAloneTrial(); }
                return;
            }
            var bots = RunSquads.Bots.FirstOrDefault();
            if (bots != null && now >= goalSaid) { goalSaid = now + 5000; Debug.Log($"[Goal] step={goalStep} shares={shared.States().Count()} goal={bots.Goal:F0} post={bots.Post:F0} chase={bots.Chasing} stolen={bots.Stolen} escaped={bots.Escaped} {bots.State}"); }
            if (goalStep == 0)
            {
                if (goalAt == 0) goalAt = now + 7000;
                if (now < goalAt) return;
                goalHome = player.Head.position;
                RunSquads.Far = 9999;
                RaidPass("has squads " + string.Join(", ", RunSquads.Bots.Select(b => b.Squad)));
                RaidNeed(RunSquads.Bots.Count == RaidBots.Kinds && RunSquads.Bots.Select(b => b.Squad).Distinct().Count() == RaidBots.Kinds, "not all five squads");
                // Nobody else fights them now.
                foreach (var body in Singleton<AIManager>.I.sosigs.ToArray())
                    if (body && RaidBots.Of(body) == null && !SosigNPCSpawner.All.Any(s => s && s.Sosig == body)) Destroy(body.gameObject);
                bots = Only(RaidBots.Kind.Timmy);
                RaidNeed(bots.Members.All(m => m.Arm.Gun.name == new[] { "G17Gen3", "Model37_Stakeout", "HPoint380", "PPC" }[m.Number - 1]), "a Timmy has another gun");
                GoalNext(1, now, 150);
                return;
            }
            // The level sends new ones.
            if (now >= goalSwept && (goalSwept = now + 500) > 0) foreach (var body in Singleton<AIManager>.I.sosigs.ToArray())
                if (body && RaidBots.Of(body) == null && !SosigNPCSpawner.All.Any(s => s && s.Sosig == body)) Destroy(body.gameObject);
            RaidNeed(now < goalAt, $"step {goalStep} takes too long: {bots?.State}");
            switch (goalStep)
            {
                case 1:
                    if (bots.LostOnes == 0) return;
                    RaidPass("saw a Timmy get lost");
                    Only(RaidBots.Kind.Magpie);
                    GoalNext(2, now, 150);
                    break;
                case 2:
                    if (bots.Stolen == 0) return;
                    RaidPass($"saw the Magpies steal, shares={shared.States().Count()}");
                    var thief = bots.Members.First(m => m.Loot.Count > 0);
                    int had = bots.Members.Sum(m => m.Loot.Count);
                    foreach (var one in bots.Members) one.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                    goalFar = had;
                    GoalNext(3, now, 20);
                    break;
                case 3:
                    if (bots.Spilled < goalFar) return;
                    RaidPass($"got {bots.Spilled} of {goalFar} stolen things back, shares={shared.States().Count()}");
                    Only(RaidBots.Kind.Magpie);
                    GoalNext(4, now, 150);
                    break;
                case 4:
                    if (bots.Stolen == 0) return;
                    bots.TrialPack();
                    GoalNext(5, now, 150);
                    break;
                case 5:
                    if (bots.Escaped == 0) return;
                    RaidPass($"saw a Magpie get away, {Hush.Spared} presses spared, {Hush.Freed} doors freed");
                    Only(RaidBots.Kind.Warden);
                    GoalNext(6, now, 150);
                    break;
                case 6:
                    if (bots.Post is not { } post || (bots.Members[0].Body.transform.position - post).magnitude > 4) return;
                    RaidPass($"sees the Wardens at their post {post:F0}");
                    GoalNext(7, now, 40);
                    break;
                case 7:
                    if (!bots.Chasing)
                    {
                        if (now < goalMoved) return;
                        goalMoved = now + 5000;
                        var guard = bots.Members[0].Body.transform;
                        for (int i = 0; i < 96; i++)
                            if (NavMesh.SamplePosition(guard.position + guard.rotation * Quaternion.Euler(0, i * 15, 0) * Vector3.forward * (6 - i / 24 * 1.3f), out var floor, 1, NavMesh.AllAreas) && !NavMesh.Raycast(guard.position, floor.position, out _, NavMesh.AllAreas))
                            { player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(guard.position - floor.position, Vector3.up)); Debug.Log($"[Goal] stands {(floor.position - guard.position).magnitude:F1} m before {bots.Members[0].Name} at {floor.position:F0}, threat={bots.Members[0].Body.brain.HasMainThreat}"); break; }
                        return;
                    }
                    player.Teleport(goalHome + Vector3.down * (goalHome.y - Mathf.Floor(goalHome.y)) + Vector3.up * .05f, Vector3.forward);
                    goalFar = (bots.Members[0].Body.transform.position - goalHome).magnitude;
                    RaidPass($"was seen by the Wardens and is {goalFar:F0} m away now");
                    GoalNext(8, now, 120);
                    break;
                case 8:
                    float near = bots.Members.Where(m => m.Alive).Min(m => (m.Body.transform.position - goalHome).magnitude);
                    if (near > Mathf.Max(8, goalFar * .3f)) return;
                    RaidPass($"was hunted, {near:F0} m away");
                    Only(RaidBots.Kind.Breaker);
                    GoalNext(9, now, 170);
                    goalFar = 0;
                    break;
                case 9:
                    var at = bots.Members[0].Body.transform.position;
                    if (goalFar == 0)
                    {
                        var room = Singleton<Facility>.I.levelGen.level.layout.rooms.Where(r => r.instance).Select(r => r.instance.transform.position).Where(r => (r - at).magnitude > 18).OrderBy(r => (r - at).magnitude).First(r => bots.TrialReach(r + Vector3.up));
                        goalShot = room + Vector3.up;
                        goalFar = (goalShot - at).magnitude;
                    }
                    if (now >= goalMoved) { goalMoved = now + 5000; var loud = Singleton<AIManager>.I.defaultSounds; Debug.Log($"[Goal] shot at {goalShot:F0}, a shot reaches {loud.GetGunshot(false, false).GetAsset().MaxDistance:F0} m, a silenced one {loud.GetGunshot(true, true).GetAsset().MaxDistance:F0} m, known={Gunfire.Shots.Count}"); }
                    if (bots.Alarms == 0 && now % 1500 < 40) Footlong.PortCompat.PortGameEvents.RaiseShot(goalShot, Resources.FindObjectsOfTypeAll<SosigGun>().First());
                    if (bots.Alarms == 0 || (at - goalShot).magnitude > 9 && (at - bots.Goal).magnitude > 9) return;
                    RaidPass($"saw the Breakers come to the shots from {goalFar:F0} m");
                    RaidPass("saw every squad do what it is after");
                    RunSquads.TrialClear();
                    GoalNext(10, now, 60);
                    break;
                case 10:
                    if (now < goalAt - 40000) return;
                    FinishAloneTrial();
                    break;
            }
        }
        private Vector3 goalShot;
        private long goalMoved;
    }
}
