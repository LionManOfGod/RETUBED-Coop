using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Bullseye = Footlong.ConfigurableRespawningBullseye;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private static readonly System.Reflection.FieldInfo Groups =
            AccessTools.Field(typeof(global::Challenge), "BullseyeGroups");
        private List<Bullseye> NativeTargets => (List<Bullseye>)Groups.GetValue(manager.challengeRunner);
        private readonly List<MeshRenderer> discs = new List<MeshRenderer>();
        private readonly uint[] displayed = new uint[PoseSession.TargetLimit];
        private long nextTargets;
        private bool hadTargets;

        // Native Reset uses DestroyImmediate inside OnHitAction. OnHit still reads
        // transform.name after that callback, so disable now and destroy after dispatch.
        private static void RetireTargets(global::Challenge __instance)
        {
            var c = active;
            if (c == null || c.guest || !c.manager || c.manager.challengeRunner != __instance) return;
            InvalidateShots();
            var group = c.NativeTargets;
            foreach (var target in group)
            {
                if (!target) continue;
                target.gameObject.SetActive(false);
                Object.Destroy(target.gameObject);
            }
            group.Clear();
        }

        private void UpdateTargets(long now)
        {
            var runner = manager.challengeRunner;
            if (!runner) return;
            if (!guest)
            {
                if (now < nextTargets) return;
                int count = runner.IsRunning ? 0 : CaptureCourse();
                if (runner.IsRunning)
                {
                    foreach (var disc in NativeTargets)
                    {
                        if (!disc || !disc.gameObject.activeInHierarchy) continue;
                        var t = disc.transform;
                        var scale = t.lossyScale;
                        session.Targets[count++] = new RangeTarget {
                            Id = unchecked((uint)disc.GetInstanceID()), Kind = (uint)disc.scoreType,
                            Pose = PresencePlugin.Capture(t), X = scale.x, Y = scale.y, Z = scale.z
                        };
                        if (count == PoseSession.TargetLimit) break;
                    }
                }
                // Repeat empty resets too. One lost final page must not block
                // guest shots indefinitely after the last challenge is gone.
                if ((count > 0 || hadTargets || session.BayRevision != 0 || session.SandboxGeneration != 0) && !DropKitSnapshot() &&
                    !session.PublishTargets(session.Targets, count) && fixture)
                    throw new System.Exception("Invalid target snapshot in range trial.");
                hadTargets = count > 0;
                nextTargets = now + (hadTargets || runner.IsRunning ? 50 : 250);
                return;
            }

            // Only the host runs target motion, collisions, group transitions and scoring.
            var prefab = runner.ConfigurableRespawningBullseyePrefab;
            float blend = 1 - Mathf.Exp(-32 * Time.unscaledDeltaTime);
            int standard = CourseView(blend);
            for (int i=0; i<standard; i++)
            {
                var target = session.Targets[i];
                if (i == discs.Count)
                {
                    var visual = new GameObject("Shared bullseye");
                    visual.AddComponent<MeshFilter>().sharedMesh = prefab.GetComponent<MeshFilter>().sharedMesh;
                    discs.Add(visual.AddComponent<MeshRenderer>());
                }
                var r = discs[i];
                var mat = target.Kind == (uint)Bullseye.ScoreType.NoShoot ? prefab.noShootMat : prefab.normalMat;
                if (r.sharedMaterial != mat) r.sharedMaterial = mat;
                PresencePlugin.Move(r.transform, target.Pose, displayed[i] == target.Id ? blend : 1);
                r.transform.localScale = new Vector3(target.X, target.Y, target.Z);
                displayed[i] = target.Id;
                r.enabled = true;
            }
            for (int i=standard; i<discs.Count && displayed[i]!=0; i++)
            {
                discs[i].enabled = false;
                displayed[i] = 0;
            }
        }
    }
}
