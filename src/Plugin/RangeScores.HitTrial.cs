using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics;
using UnityEngine;
using Bullseye = Footlong.ConfigurableRespawningBullseye;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private ChallengeDefinition savedDefinition, savedRunner, trial;
        private string savedId;
        private Vector3 origin, previous;
        private long started, settled, finished;
        private bool fired, hitPassed;
        private FirearmBase pistol;
        internal static FirearmBase TrialPistol => active?.pistol;

        private readonly bool movingTrial =
            System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MOVING_RANGE") == "1" &&
            System.Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small";
        private Vector3 motionOrigin;
        private int motionStart, motionEnd, motionMm, motionMs;

        // Measure the actual native or displayed transform over a short window.
        // A guest must fire on the frame that finishes a fresh movement sample.
        private bool ObserveMotion(Vector3 position)
        {
            int now = Mathf.RoundToInt(Time.realtimeSinceStartup * 1000);
            int elapsed = now - motionStart;
            if (motionStart != 0 && elapsed < 30) return false;
            int distance = Mathf.RoundToInt(Vector3.Distance(position, motionOrigin) * 1000);
            bool moving = motionStart != 0 && elapsed <= 150 && distance >= 3;
            motionOrigin = position;
            motionStart = now;
            if (!moving) return false;
            motionEnd = now;
            motionMm = distance;
            motionMs = elapsed;
            return true;
        }

        private void ReportMotion(string action)
        {
            int age = Mathf.RoundToInt(Time.realtimeSinceStartup * 1000) - motionEnd;
            if (motionEnd == 0 || age > 150)
            {
                Debug.LogWarning($"[Sandbox] No fresh movement sample at {action} ageMs={age}");
                return;
            }
            Debug.Log($"[Sandbox] PASS moving bullseye {action} deltaMm={motionMm} intervalMs={motionMs} ageMs={age}");
        }

        private bool ShootTrial(Vector3 point)
        {
            var eye = Singleton<Player>.I.Head.position;
            var catalog = new CombatItems();
            if (!pistol)
            {
                pistol = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1"),
                    eye, Quaternion.identity).GetComponent<FirearmBase>();
                return false;
            }
            var barrel = pistol.GetBarrels()[0];
            var ammo = catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
            if (!barrel.chamber.Loaded()) barrel.chamber.LoadRound(new RoundData(ammo), true);
            var muzzle = barrel.MuzzleTransform;
            var dir = (point-eye).normalized;
            pistol.transform.rotation = Quaternion.LookRotation(dir)*Quaternion.Inverse(muzzle.rotation)*pistol.transform.rotation;
            pistol.transform.position += eye + dir*.55f - muzzle.position;
            // Keep the scripted right-hand pose stable through the next network tick.
            var body = pistol.GetComponent<Rigidbody>();
            if (body) body.constraints = RigidbodyConstraints.FreezeAll;
            Physics.SyncTransforms();
            Debug.Log($"[Sandbox] Guest firing from {muzzle.position} at {point}");
            if (movingTrial && !hitPassed) ReportMotion("guest fire");
            pistol.Fire(barrel.chamber,barrel);
            return true;
        }

        private bool HitTrial(long now)
        {
            if (hitPassed) return true;
            var runner = manager.challengeRunner;
            if (!guest && started == 0)
            {
                if (active != this || session.Tracks.Count == 0) return false;
                if (!HarmonyLib.Harmony.GetPatchInfo(HarmonyLib.AccessTools.Method(typeof(Challenge_Manager),
                    "CompleteChallenge")).Owners.Contains(hooks.Id)) throw new System.Exception("Missing co-op completion hook.");
                var anchor = Destination(testedBay);
                foreach (var track in session.Tracks.Values)
                {
                    var eye = track.Latest.Head;
                    origin = new Vector3(eye.X,eye.Y,eye.Z) + anchor.forward*3 + Vector3.up*.7f;
                }
                savedId = manager.currentID;
                savedDefinition = manager.CurrentChallengeDefinition;
                savedRunner = runner.challengeDefinition;
                trial = ScriptableObject.CreateInstance<ChallengeDefinition>();
                trial.bay = (ChallengeSO.Bays)(testedBay-1);
                trial.sceneDef = SceneSettings.Current.SceneDef;
                trial.timeMultiplier = 0;
                var bay = manager.GetBayRoot(trial.bay);
                trial.targetGroups.Add(new ChallengeSO.TargetGroup {
                    Bullseyes = new[] { new ChallengeSO.BullseyeDefinition {
                        position = origin - bay.position,
                        rotation = Quaternion.Inverse(bay.rotation) * Quaternion.LookRotation(-anchor.forward),
                        scoreType = Bullseye.ScoreType.Scored
                    } },
                    BullseyeSets = System.Array.Empty<ChallengeSO.BullseyeSets>(),
                    Prefabs = new List<ChallengeSO.PrefabDefinition>(),
                    Sosigs = new List<ChallengeSO.SosigDefinition>()
                });
                fixture = true;
                manager.CurrentChallengeDefinition = runner.challengeDefinition = trial;
                runner.StartChallenge();
                var disc = NativeTargets[0];
                disc.SetupCircles(4);
                started = now;
                Debug.Log($"[Sandbox] Native bullseye at {disc.transform.position} radius={disc.maxRadius}");
            }
            if (!guest && runner.IsRunning && NativeTargets.Count > 0)
            {
                float elapsed = Mathf.Max(0, now - started - 600);
                float distance = movingTrial ? Mathf.PingPong(elapsed * .0002f, .65f)
                    : .65f * Mathf.Clamp01(elapsed / 700f);
                var target = NativeTargets[0];
                target.transform.position = origin + Destination(testedBay).right * distance;
                // FixedUpdate derives the next physics pose from the movement origin.
                target.GetComponent<TargetMovement>().Initialize();
                if (movingTrial) ObserveMotion(target.transform.position);
            }
            if (guest && !fired)
            {
                if (session.TargetCount != 1 || discs.Count == 0 || !discs[0].enabled ||
                    !discs[0].sharedMaterial || !discs[0].GetComponent<MeshFilter>().sharedMesh) return false;
                var point = discs[0].transform.position;
                if (started == 0)
                {
                    started = now;
                    origin = previous = point;
                    Debug.Log($"[Sandbox] Observed target at {point}");
                }
                if (Vector3.Distance(previous, point) > .005f)
                {
                    previous = point;
                    settled = now;
                }
                if (Vector3.Distance(origin,point) < .25f) return false;
                if (movingTrial ? !ObserveMotion(point) : now-settled < 400) return false;
                if (!ShootTrial(point)) return false;
                fired = true;
                Object.Destroy(pistol.gameObject,.5f);
                return false;
            }
            if (state.Phase != RangePhase.Completed || state.Points <= 0 ||
                manager.scoreCard.scoreText.text != state.Points.ToString()) return false;
            if (guest ? (session.AcknowledgedShots == 0 || session.TargetCount != 0 || discs[0].enabled)
                : (runner.IsRunning || NativeTargets.Count != 0)) return false;
            if (finished == 0) finished = now;
            if (!guest && now-finished < 1100) return false;
            Debug.Log($"[Sandbox] PASS shared bullseye hit points={state.Points}");
            manager.scoreCard.DismissCard();
            if (!guest)
            {
                fixture = false;
                manager.CurrentChallengeDefinition = savedDefinition;
                manager.currentID = savedId;
                runner.challengeDefinition = savedRunner;
                Object.Destroy(trial);
                Change(RangePhase.Idle);
            }
            hitPassed = true;
            return true;
        }
    }
}
