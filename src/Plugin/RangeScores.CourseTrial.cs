using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private bool courseDone, shotPaper, shotSteel, checkedPaperBoundary;
        private long approached;
        private long preparedAt, courseEnd;
        private ChallengeDefinition oldScene;
        private MeshCollider zone;
        private ComplexTarget sheet;
        private static Vector3 Center(MeshCollider m) => m.transform.TransformPoint(m.sharedMesh.bounds.center);

        private readonly bool trialPenalties =
            System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PENALTIES") == "1";

        // Keep the same physical paper collider and guest aim, but remove its
        // scoring zones so the native hit handler sees a no-shoot. The second
        // shot follows a teleport to steel, outside the initial firing box.
        private void PreparePenaltyTrial()
        {
            var target = sheet;
            var zones = target.scoreColliders;
            var challenge = course;
            var field = HarmonyLib.AccessTools.Field(typeof(PracticalShootingChallenge), "bounds");
            var original = field.GetValue(challenge);
            var box = new GameObject("Trial firing box");
            restoreCourse.Push(() => {
                if (challenge) field.SetValue(challenge, original);
                if (target)
                {
                    target.isNoShoot = false;
                    target.scoreColliders = zones;
                }
                Object.Destroy(box);
            });
            var head = session.Tracks.Values.Single().Latest.Head;
            box.transform.position = new Vector3(head.X, head.Y, head.Z);
            field.SetValue(challenge, new[] { box.AddComponent<ChallengeBounds>() });
            target.isNoShoot = true;
            target.scoreColliders = System.Array.Empty<MeshCollider>();
        }

        private bool CourseTrial(long now)
        {
            if (courseDone || courses.Count == 0) return true;
            if (now-lastCheck > 3000)
            {
                var first = session.Targets[0];
                Debug.Log($"[Sandbox] Practical waiting active={course} running={course && course.running} id={courseId} phase={coursePhase} size={session.TargetCount} head={first.Id}/{first.Kind} score={state.Phase} ack={session.AcknowledgedShots}");
                if (!guest && sheet)
                    Debug.Log($"[Sandbox] Steel hits={steel[0].hits} rot={steel[0].transform.eulerAngles} scored={steel[0].scored} paper hits={sheet.totalHits} misses={sheet.totalMisses} at={Center(zone)} shots={HarmonyLib.AccessTools.Field(typeof(PracticalShootingChallenge),"shotsFired").GetValue(course)}");
                lastCheck = now;
            }
            if (preparedAt == 0)
            {
                if (!guest)
                {
                    var c = courses.Values.First(p => p.challengeDefinition.name == "IPSCOnboarding1");
                    fixture = true;
                    oldScene = manager.challengeSceneRunner.challengeDefinition;
                    manager.challengeSceneRunner.challengeDefinition = c.challengeDefinition;
                    c.Setup(-1);
                    ReleasePanel();
                    if (c.doorLaser) c.doorLaser.TurnOffGrid();
                }
                if (!course || (guest && coursePhase != 4)) return false;
                sheet = paper.First(t => !t.isNoShoot && t.gameObject.activeInHierarchy);
                zone = sheet.scoreColliders.First(m => m.name.Contains("HitZoneA"));
                if (!guest)
                {
                    Remember(sheet.transform);
                    if (trialPenalties) PreparePenaltyTrial();
                    var anchor = Destination(testedBay);
                    var size = zone.sharedMesh.bounds.size;
                    var axis = size.x < size.y && size.x < size.z ? Vector3.right :
                        size.y < size.z ? Vector3.up : Vector3.forward;
                    sheet.transform.rotation = Quaternion.FromToRotation(zone.transform.TransformDirection(axis),
                        -anchor.forward) * sheet.transform.rotation;
                    // The line of fire crosses the panel's former barrier.
                    var aim = origin;
                    sheet.transform.position += aim - Center(zone);
                    Physics.SyncTransforms();
                    foreach (var track in session.Tracks.Values)
                    {
                        var head = track.Latest.Head;
                        var eye = new Vector3(head.X,head.Y,head.Z);
                        if (!Physics.Linecast(eye,aim + anchor.forward*.1f,out var hit,~0,QueryTriggerInteraction.Ignore) ||
                            hit.collider.GetComponent<ComplexTarget>() != sheet || !ComplexTarget.IsPointInsideCollider(zone,hit.point))
                            throw new System.Exception($"Blocked A zone: {hit.collider}");
                    }
                }
                Debug.Log($"[Sandbox] Course trial {course.name} paper={paper.Length} steel={steel.Length} zone={Center(zone)}");
                preparedAt = now;
            }
            var pop = steel[0];
            bool lit = trialPenalties ? sheet.missGlowMesh.enabled : sheet.aZoneGlowMesh.enabled;
            if (guest && !shotPaper)
            {
                if (now-preparedAt < 800 || !ShootTrial(Center(zone))) return false;
                shotPaper = true;
                Object.Destroy(pistol.gameObject,.5f);
                return false;
            }
            if (guest && !shotSteel)
            {
                if (!lit || session.AcknowledgedShots < 2) return false;
                var player = Singleton<Player>.I;
                if (approached == 0)
                {
                    var forward = Destination(testedBay).forward;
                    player.Teleport(pop.transform.position - forward*2.5f, forward);
                    approached = now;
                    return false;
                }
                // Give the host the new head pose before it checks muzzle reach.
                if (now-approached < 1000) return false;
                var bounds = pop.GetComponent<Collider>().bounds;
                var aim = bounds.center + Vector3.up * (bounds.extents.y * .55f);
                if (!ShootTrial(aim)) return false;
                shotSteel = true;
                Debug.Log($"[Sandbox] Guest aimed at steel {bounds} rot={pop.transform.eulerAngles}");
                Object.Destroy(pistol.gameObject,.5f);
                return false;
            }
            if (!guest && trialPenalties && !checkedPaperBoundary && sheet.totalNoShoot > 0)
            {
                // The guest waits for the miss glow before approaching steel.
                // Read the native counters before the second shot can mask an
                // inside/outside reversal in the final totals.
                int Count(string name) =>
                    (int)HarmonyLib.AccessTools.Field(typeof(PracticalShootingChallenge), name).GetValue(course);
                if (Count("shotsFired") != 1 || Count("shotsOOB") != 0 || pop.hits != 0)
                    throw new System.Exception("Expected one in-bounds guest shot on no-shoot paper before steel");
                checkedPaperBoundary = true;
                Debug.Log("[Sandbox] PASS first guest shot inside on no-shoot paper");
            }
            if (!guest && course.running && (trialPenalties ? sheet.totalNoShoot > 0 : sheet.hits.Count > 0) && pop.hits > 0 && pop.scored)
            {
                if (courseEnd == 0) courseEnd = now;
                if (now-courseEnd > 500) course.EndChallenge();
            }
            if (state.Phase != RangePhase.Practical) return false;
            var angle = Mathf.DeltaAngle(0, pop.transform.eulerAngles.x);
            if (guest && angle >= pop.scoreAxisThreshhold) return false;
            if (state.Shots != 2 || state.AHits != (trialPenalties ? 0 : 1) || state.Time <= 0 || state.Reactive != 1 ||
                !lit || !pop.scored || (guest && (!shotSteel || session.AcknowledgedShots < 3)) || !manager.scoreCard.ipscCard.activeSelf)
                throw new System.Exception($"Practical mismatch shots={state.Shots} A={state.AHits} steel={state.Reactive} time={state.Time} glow={lit}");
            if (!guest && now-courseEnd < 1800) return false;
            Debug.Log($"[Sandbox] PASS practical guest shot A={state.AHits} steel={state.Reactive} shots={state.Shots} time={state.Time} angle={angle:F1}");
            if (trialPenalties)
            {
                // Onboarding has one scored steel target and no plates. All
                // remaining misses are paper zones charged at the no-shoot rate.
                int expected = (state.MissedTargets + 1) * course.deductionNoShoot + course.deductionLeaveArea;
                if ((!guest && !checkedPaperBoundary) || state.Outside != 1 || state.NoShoot != 1 ||
                    state.Missed != 1 || state.Penalties != expected || state.HitPoints != course.pointsSteel ||
                    state.HitPoints - state.Penalties != state.Points)
                    throw new System.Exception($"Penalty mismatch outside={state.Outside} noShoot={state.NoShoot} penalties={state.Penalties} points={state.Points} hitPoints={state.HitPoints}");
                Debug.Log($"[Sandbox] PASS guest no-shoot={state.NoShoot} outside={state.Outside} penalties={state.Penalties} score={state.Points}");
            }
            manager.scoreCard.DismissCard();
            if (!guest)
            {
                course.DisableChallenge();
                manager.CurrentChallengeDefinition = savedDefinition;
                manager.currentID = savedId;
                manager.challengeSceneRunner.challengeDefinition = oldScene;
                fixture = false;
                Change(RangePhase.Idle);
            }
            courseDone = true;
            return true;
        }
    }
}
