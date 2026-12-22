using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private bool reportedInvalid;
        private int CaptureCourse()
        {
            if (!course || StageTargets >= PoseSession.TargetLimit) return 0;
            int count = 0;
            void Add(Transform t, uint kind)
            {
                var scale = t.localScale;
                session.Targets[count] = new RangeTarget {
                    Id = count == 0 ? courseId : (uint)count, Kind = kind,
                    Pose = PresencePlugin.Capture(t), X = scale.x, Y = scale.y, Z = scale.z
                };
                if (count != 0 && (!t.gameObject.activeInHierarchy || !session.Targets[count].Valid))
                {
                    if (fixture && !session.Targets[count].Valid && !reportedInvalid)
                    {
                        Debug.Log($"[Sandbox] Invalid course target {t.name} at {t.position} rotation={t.rotation}");
                        reportedInvalid = true;
                    }
                    session.Targets[count] = new RangeTarget {
                        Id = (uint)count, Kind = RangeTarget.Hidden, Pose = new TrackedPose(0,0,0,0,0,0,1)
                    };
                }
                count++;
            }
            if (course.running) coursePhase = 4;
            else coursePhase = coursePhase >= 4 ? 5u : 3u;
            Add(course.transform, coursePhase);
            // The header's three scale fields carry the optional grid and start panel.
            session.Targets[0].X = course.doorLaser ? (float)course.doorLaser.ActiveType : 0;
            session.Targets[0].Y = PanelFlags();
            session.Targets[0].Z = PanelProgress();
            foreach (var p in paper)
            {
                uint zones = 0;
                if (p.hits != null)
                    foreach (var hit in p.hits) zones += hit == "A" ? 1u : hit == "C" ? 4u : hit == "D" ? 16u : 0;
                if (p.missGlowMesh && p.missGlowMesh.enabled) zones |= 64;
                Add(p.transform, 8 + zones);
            }
            foreach (var s in steel) Add(s.transform, s.scored ? 7u : 6u);
            foreach (var hub in spinners) Add(hub, RangeTarget.Spinner);
            foreach (var plate in plates) Add(plate.transform, plate.Broken ? RangeTarget.BrokenPlate : RangeTarget.Plate);
            if (courseKit != 0 && coursePhase != 5)
                session.Targets[count++] = new RangeTarget {
                    Kind = RangeTarget.FixedKit, Id = courseKit, Pose = session.Targets[0].Pose
                };
            return count;
        }

        private bool MatchesTarget(int index, uint kind)
        {
            if (kind == RangeTarget.Hidden) return true;
            if (index < paper.Length) return kind >= 8 && kind < RangeTarget.Hidden;
            if (index < paper.Length + steel.Length) return kind == 6 || kind == 7;
            if (index < StageTargets - plates.Length) return kind == RangeTarget.Spinner;
            return kind == RangeTarget.Plate || kind == RangeTarget.BrokenPlate;
        }

        private int CourseView(float blend)
        {
            int count = session.TargetCount;
            var entries = session.Targets;
            if (count == 0 || entries[0].Kind < 3)
            {
                if (courseId != 0) ClearCourse();
                return count;
            }
            var header = entries[0];
            if (header.Kind > 5 || !courses.TryGetValue(header.Id,out var selected)) return 0;
            if (course != selected) SelectCourse(selected);
            uint grant = entries[count-1].Kind == RangeTarget.FixedKit ? entries[count-1].Id : 0;
            if (grant != 0) count--;
            if (count != StageTargets + 1) return 0;
            for (int i=1; i<count; i++)
                if (entries[i].Id != i || !MatchesTarget(i-1,entries[i].Kind)) return 0;
            if (course.doorLaser && header.X >= 0 && header.X <= (int)LaserGrid.Type.Barrier &&
                (float)course.doorLaser.ActiveType != header.X)
                course.doorLaser.SetActiveGrid((LaserGrid.Type)(int)header.X);
            // A restart can lose every setup snapshot. A new grant still
            // identifies the reset even when both snapshots say "running".
            bool restarted = grant != 0 && courseKit != grant;
            if (grant != 0) courseKit = grant;
            if (coursePhase != header.Kind || restarted)
            {
                coursePhase = header.Kind;
                foreach (var obj in course.gosToDisableAfterStart) if (obj) obj.SetActive(coursePhase == 3);
                blend = 1;
            }
            ApplyPanel((int)header.Y,header.Z);
            if (grant != 0 && coursePhase != 5) ReceiveKit(grant);
            for (int i=1; i<count; i++)
            {
                var entry = entries[i];
                int index = i-1;
                int firstHub = paper.Length + steel.Length;
                int firstPlate = firstHub + spinners.Count;
                var t = index < paper.Length ? paper[index].transform :
                    index < firstHub ? steel[index-paper.Length].transform :
                    index < firstPlate ? spinners[index-firstHub] : plates[index-firstPlate].transform;
                bool visible = entry.Kind != RangeTarget.Hidden && entry.Kind != RangeTarget.BrokenPlate;
                if (t.gameObject.activeSelf != visible) t.gameObject.SetActive(visible);
                if (!visible) continue;
                if (index < paper.Length)
                {
                    var p = paper[index];
                    uint zones = entry.Kind-8;
                    if (glows[index] != zones)
                    {
                        glows[index] = zones;
                        p.Reset();
                        for (int j=0; j<3; j++)
                            for (int k=0; k<((zones >> (2*j)) & 3); k++)
                                p.hits.Add(j == 0 ? "A" : j == 1 ? "C" : "D");
                        p.UpdateGlow();
                        if (p.missGlowMesh) p.missGlowMesh.enabled = (zones & 64) != 0;
                    }
                }
                else if (index < firstHub)
                {
                    var s = steel[index-paper.Length];
                    s.scored = entry.Kind == 7;
                }
                PresencePlugin.Move(t,entry.Pose,blend);
                t.localScale = new Vector3(entry.X,entry.Y,entry.Z);
            }
            // No standard bullseye visuals for a practical course.
            return 0;
        }
    }
}
