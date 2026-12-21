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
        // barrier to the open shooting area, without granting or replacing kits.
        private bool LayoutTrial(long now)
        {
            if (layoutsDone || courses.Count == 0) return true;
            if (layouts == null)
            {
                layouts = courses.Values.OrderBy(c => c.challengeDefinition.name, System.StringComparer.Ordinal).ToArray();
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
                Debug.Log($"[Sandbox] PASS practical layouts={layoutIndex}");
                layoutsDone = true;
                return true;
            }
            var expected = layouts[layoutIndex];
            if (!guest)
            {
                if (!course)
                {
                    if (now-layoutAt < (layoutIndex == 0 ? 700 : 200)) return false;
                    fixture = true;
                    manager.challengeSceneRunner.challengeDefinition = expected.challengeDefinition;
                    expected.Setup(-1);
                    layoutAt = now;
                    return false;
                }
                if (now-layoutAt < 700) return false;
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
                if (course != expected || session.TargetCount != StageTargets+1) return false;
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
