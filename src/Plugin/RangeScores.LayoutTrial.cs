using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private PracticalShootingChallenge[] layouts;
        private int layoutIndex;
        private long layoutAt;
        private bool layoutRunning, layoutsDone;

        private readonly bool trialKits = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_KIT") == "1";
        private readonly bool restartKits = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_KIT_RESTART") == "1";
        private readonly bool reverseKits = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_KIT_REVERSE") == "1";
        private Interactable temporaryMagazine;
        private long firstGrantAt;

        // Occupy one real hand for the host's first grant. The guest can
        // receive the same grant normally, then keep it across the restart.
        private void HoldTrialMagazine()
        {
            var player = Singleton<Player>.I;
            if (!EmptyLoadout(player)) throw new System.Exception("Expected an empty host before kit trial");
            var item = new CombatItems().TrialItem("extref://footlong.base/M1911A1_7rd_Magazine");
            temporaryMagazine = Items.SpawnItem(item, player.Head.position + Vector3.up, Quaternion.identity)
                .GetComponent<Interactable>();
            temporaryMagazine.disableHandlingAudio.Set(60);
            var hand = player.LeftInteractionHand;
            hand.ForceGrab(temporaryMagazine);
            hand.doNotDrop.Set(5);
            if (hand.HoldingInteractable != temporaryMagazine)
                throw new System.Exception("Host failed to hold trial magazine");
        }

        private void ReleaseTrialMagazine()
        {
            var player = Singleton<Player>.I;
            var hand = player.LeftInteractionHand;
            if (!temporaryMagazine || hand.HoldingInteractable != temporaryMagazine)
                throw new System.Exception("Host trial magazine changed during first grant");
            DownedFireGate.WithHandCollider(hand, () => hand.ForceDrop());
            hand.doNotDrop.Set(0);
            temporaryMagazine.gameObject.SetActive(false);
            Object.Destroy(temporaryMagazine.gameObject);
            if (!EmptyLoadout(player)) throw new System.Exception("Host still equipped before restart");
        }

        private int lostFirst, lostRestart;
        private bool sawFirstRun;

        private bool DropKitSnapshot()
        {
            if (!fixture || !trialKits || !restartKits || layouts == null || layoutIndex >= layouts.Length ||
                course != layouts[layoutIndex] || !course || !HasKit(course)) return false;
            if (courseKit == 1)
            {
                if (reverseKits && lostFirst == 2) return false;
                lostFirst++;
                return true;
            }
            if (kitChecks != 1) return false;
            if (courseKit == 0 || !layoutRunning) return true;
            if (courseKit != 2 || lostRestart >= 2) return false;
            lostRestart++;
            return true;
        }
        private int kitChecks;
        private Storable[] firstGear;

        private static bool HasKit(PracticalShootingChallenge c) =>
            c.challengeDefinition.kitDef?.Length > 0 && c.challengeDefinition.kitDef[0];

        private bool BarrierClosed()
        {
            var barrier = panel.transform.Find("Barrier");
            return barrier && barrier.gameObject.activeInHierarchy && barrier.GetComponent<Collider>().enabled;
        }

        private void ReleasePanel()
        {
            if (!panel || !BarrierClosed()) throw new System.Exception($"Missing start barrier on {course.name}");
            panel.OnSuccessfulHold.Invoke();
            panel.OnSuccessfulDrop.Invoke();
            if (panel.disableOnSuccessfulDrop) panel.gameObject.SetActive(false);
            if (!course.running || BarrierClosed()) throw new System.Exception($"Panel failed to start {course.name}");
        }

        // Exercise every native layout, including a transition from the setup
        // barrier to the open shooting area, optionally exercising the native delayed fixed-kit path.
        private bool LayoutTrial(long now)
        {
            if (layoutsDone || courses.Count == 0) return true;
            if (layouts == null)
            {
                layouts = courses.Values.OrderBy(c => c.challengeDefinition.name, System.StringComparer.Ordinal).ToArray();
                if (trialKits) Debug.Log($"[Sandbox] Fixed kit layouts={layouts.Count(HasKit)} empty={EmptyLoadout(Singleton<Player>.I)}");
                layoutAt = now;
            }
            if (layoutIndex == layouts.Length)
            {
                if (course) return false;
                if (!guest)
                {
                    fixture = false;
                    manager.CurrentChallengeDefinition = savedDefinition;
                    manager.challengeSceneRunner.challengeDefinition = oldScene;
                    Change(RangePhase.Idle);
                }
                if (trialKits)
                {
                    if (kitChecks < 2) throw new System.Exception("Insufficient fixed kit coverage");
                    Debug.Log($"[Sandbox] PASS fixed kits={kitChecks} preserved={firstGear.Length}");
                }
                Debug.Log($"[Sandbox] PASS practical layouts={layoutIndex}");
                layoutsDone = true;
                return true;
            }
            var expected = layouts[layoutIndex];
            bool fixedKit = trialKits && HasKit(expected);
            if (!guest)
            {
                if (!course)
                {
                    if (now-layoutAt < (layoutIndex == 0 ? 700 : 200)) return false;
                    fixture = true;
                    manager.challengeSceneRunner.challengeDefinition = expected.challengeDefinition;
                    if (restartKits && fixedKit && kitChecks == 0 && reverseKits) HoldTrialMagazine();
                    expected.Setup(fixedKit ? 1 : -1);
                    if (restartKits && fixedKit && kitChecks == 0)
                    {
                        // Publish the running course before the delayed kit coroutine.
                        ReleasePanel();
                        if (course.doorLaser) course.doorLaser.TurnOffGrid();
                        if (!session.PublishTargets(session.Targets, CaptureCourse()))
                            throw new System.Exception("Missing initial running snapshot");
                        layoutRunning = true;
                    }
                    layoutAt = now;
                    return false;
                }
                if (now-layoutAt < 700) return false;
                if (restartKits && fixedKit && kitChecks == 0)
                {
                    if (lostFirst == 0 || kitSerial != 1) return false;
                    if (reverseKits)
                    {
                        if (lostFirst < 2) return false;
                        if (firstGrantAt == 0) firstGrantAt = now;
                        if (now - firstGrantAt < 700) return false;
                        ReleaseTrialMagazine();
                    }
                    else
                    {
                        firstGear = Singleton<Player>.I.GetAllStorables().ToArray();
                        if (firstGear.Length == 0) throw new System.Exception("Missing host kit before restart");
                    }
                    kitChecks++;
                    uint previousGeneration = ShotGeneration;
                    expected.Setup(1);
                    if (previousGeneration == ShotGeneration)
                        throw new System.Exception("Same-course restart retained queued shots");
                    layoutRunning = false;
                    layoutAt = now;
                    return false;
                }
                if (!layoutRunning)
                {
                    ReleasePanel();
                    if (course.doorLaser) course.doorLaser.TurnOffGrid();
                    layoutRunning = true;
                    layoutAt = now;
                    return false;
                }
            }
            else
            {
                if (restartKits && fixedKit && kitChecks == 0)
                {
                    if (course != expected || coursePhase != 4) return false;
                    if (reverseKits)
                    {
                        if (session.TargetCount != StageTargets+2 || kitSerial == 0) return false;
                        if (kitSerial != 1 || session.Targets[StageTargets+1].Kind != RangeTarget.FixedKit ||
                            session.Targets[StageTargets+1].Id != 1)
                            throw new System.Exception("Guest missed first grant before reverse restart");
                        firstGear = Singleton<Player>.I.GetAllStorables().ToArray();
                        if (firstGear.Length == 0) throw new System.Exception("Missing guest kit before restart");
                    }
                    else if (session.TargetCount != StageTargets+1) return false;
                    else if (kitSerial != 0 || !EmptyLoadout(Singleton<Player>.I))
                        throw new System.Exception("Guest equipped before restart");
                    sawFirstRun = true;
                    layoutRunning = true;
                    kitChecks++;
                    return false;
                }
                if (course != expected || session.TargetCount != StageTargets+1+(fixedKit ? 1 : 0)) return false;
                if (course.doorLaser && (float)course.doorLaser.ActiveType != session.Targets[0].X) return false;
                if (!layoutRunning)
                {
                    if (course.doorLaser && course.doorLaser.ActiveType != LaserGrid.Type.Barrier) return false;
                    if (!course.autoStart && coursePhase != 3) return false;
                    if (!panel || !BarrierClosed()) return false;
                    layoutRunning = true;
                    return false;
                }
                if (BarrierClosed() || coursePhase != 4 || (course.doorLaser && course.doorLaser.ActiveType != LaserGrid.Type.None)) return false;
                if (course.gosToDisableAfterStart.Any(o => o && o.activeSelf)) return false;
            }
            int visible = 0;
            for (int i=0; i<paper.Length + steel.Length; i++)
            {
                var t = i < paper.Length ? paper[i].transform : steel[i-paper.Length].transform;
                var target = session.Targets[i+1];
                if (target.Kind == RangeTarget.Hidden)
                {
                    if (t.gameObject.activeInHierarchy) return false;
                    continue;
                }
                if (!t.gameObject.activeInHierarchy) return false;
                var pose = target.Pose;
                if (Vector3.Distance(t.position,new Vector3(pose.X,pose.Y,pose.Z)) > .15f) return false;
                visible++;
            }
            if (visible == 0) return false;
            if (fixedKit)
            {
                if (kitSerial != kitChecks+1 || session.Targets[StageTargets+1].Kind != RangeTarget.FixedKit ||
                    session.Targets[StageTargets+1].Id != kitSerial) return false;
                var gear = Singleton<Player>.I.GetAllStorables().ToArray();
                if (gear.Length == 0 || (firstGear != null && !firstGear.SequenceEqual(gear)))
                    throw new System.Exception("Missing or replaced fixed kit gear");
                firstGear = gear;
                kitChecks++;
                if (restartKits && kitChecks == 2)
                {
                    if (guest ? !sawFirstRun : lostFirst == 0 || lostRestart != 2)
                        throw new System.Exception("Missing restart loss coverage");
                    if (reverseKits)
                        Debug.Log(guest ? "[Sandbox] PASS same-course restart guest retained kit 1" :
                            $"[Sandbox] PASS same-course restart empty host received kit 2 dropped={lostFirst}+{lostRestart}");
                    else
                        Debug.Log(guest ? "[Sandbox] PASS same-course restart empty guest received kit 2" :
                            $"[Sandbox] PASS same-course restart host retained kit 1 dropped={lostFirst}+{lostRestart}");
                }
            }
            Debug.Log($"[Sandbox] Layout {course.name} paper={paper.Length} steel={steel.Length} visible={visible} enable={course.gosToEnable.Length} disable={course.gosToDisableAfterStart.Length} open={!BarrierClosed()}");
            if (!guest)
            {
                course.DisableChallenge();
                manager.challengeSceneRunner.Reset();
            }
            layoutIndex++;
            layoutRunning = false;
            layoutAt = now;
            return false;
        }
    }
}
