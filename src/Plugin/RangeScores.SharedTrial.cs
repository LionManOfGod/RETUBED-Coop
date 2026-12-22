using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private readonly bool testSharedShot =
            System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHARED_RANGE") == "1";
        private long sharedAt;
        private ChallengeBounds sharedBox;
        private bool firstSharedShot;

        // The guest has lifted the real shared pistol. Fire through the native
        // chamber while its remote trigger control still owns the weapon.
        internal bool SharedShotTrial(SharedItems items, uint id, long now)
        {
            if (!testSharedShot) return true;
            if (System.Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small")
            {
                Debug.Log("[Sandbox] Skipped large-range shared shot trial on the small range.");
                return true;
            }
            if (duoTrial)
            {
                CheckDuoGrip(items,id);
                if (guest || duoResultAt != 0) return CheckDuoResult(id,now);
            }
            if (guest)
            {
                if (state.Phase != RangePhase.Practical) return false;
                if (state.Shots != 2 || state.Outside != 1 || state.Time <= 0 || !manager.scoreCard.ipscCard.activeSelf)
                    throw new System.Exception($"Shared score mismatch shots={state.Shots} outside={state.Outside}");
                Debug.Log("[Sandbox] PASS shared guest score shots=2 outside=1");
                return true;
            }
            var gun = items.FindBody(id).GetComponent<SelfLoadingFirearm>();
            var shooter = SharedTriggers.Holder(gun);
            if (shooter == null || !shooter.Active) throw new System.Exception("Lost guest trigger owner");
            var head = session.Tracks.Values.Single().Latest.Head;
            var eye = new Vector3(head.X, head.Y, head.Z);
            if (!sharedBox)
            {
                fixture = true;
                var c = courses.Values.First(p => p.challengeDefinition.name == "IPSCOnboarding1");
                manager.challengeSceneRunner.challengeDefinition = c.challengeDefinition;
                c.Setup(-1);
                ReleasePanel();
                if (c.doorLaser) c.doorLaser.TurnOffGrid();
                var field = AccessTools.Field(typeof(PracticalShootingChallenge), "bounds");
                var original = field.GetValue(c);
                sharedBox = new GameObject("Shared shot firing box").AddComponent<ChallengeBounds>();
                sharedBox.transform.position = eye;
                sharedBox.transform.localScale = Vector3.one * .4f;
                restoreCourse.Push(() => {
                    if (c) field.SetValue(c, original);
                    if (sharedBox) Object.Destroy(sharedBox.gameObject);
                });
                field.SetValue(c, new[] { sharedBox });
                if (duoTrial) PrepareDuoGun();
                sharedAt = now;
                return false;
            }
            // Give the guest time to see the raised, still-loaded weapon and
            // let the native host boundary update run after moving the box.
            if (now - sharedAt < (firstSharedShot ? 400 : 1200)) return false;
            object Field(string name) => AccessTools.Field(typeof(PracticalShootingChallenge), name).GetValue(course);
            if (sharedBox.IsInside(eye) == firstSharedShot || (bool)Field("playerOOB") == firstSharedShot)
                throw new System.Exception("Expected opposite host and guest boundary states");
            if (duoTrial && firstSharedShot) DuoCounts("moved",2,1);
            var barrel = gun.GetBarrel(0);
            var chamber = barrel.chamber;
            if (firstSharedShot)
            {
                if (chamber.Loaded() && chamber.LoadedRound().fired) chamber.roundHolder.RemoveRound();
                if (!chamber.Loaded())
                    chamber.LoadRound(new RoundData(new CombatItems().TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911")), true);
            }
            if (!chamber.Loaded() || chamber.LoadedRound().fired)
                throw new System.Exception("Missing shared live round");
            gun.SetSafetyEngaged(false);
            gun.Fire(chamber, barrel);
            void CheckCount()
            {
                if ((int)Field("shotsFired") != (firstSharedShot ? 2 : 1) ||
                    (int)Field("shotsOOB") != (firstSharedShot ? 1 : 0))
                    throw new System.Exception($"Shared shot count={Field("shotsFired")} outside={Field("shotsOOB")}");
            }
            if (duoTrial) DuoCounts(firstSharedShot ? "guest outside" : "guest inside",firstSharedShot ? 3 : 1,firstSharedShot ? 2 : 0);
            else CheckCount();
            if (!firstSharedShot)
            {
                gun.Fire(chamber, barrel);
                CheckCount();
                Debug.Log("[Sandbox] PASS shared guest inside and dry fire unchanged");
                if (duoTrial) FireDuoHost(gun,true);
                sharedBox.transform.position = Singleton<Player>.I.Head.position;
                firstSharedShot = true;
                sharedAt = now;
                return false;
            }
            if (duoTrial) FireDuoHost(gun,false);
            course.EndChallenge();
            if (duoTrial) return CheckDuoResult(id,now);
            if (state.Shots != 2 || state.Outside != 1 || state.Time <= 0)
                throw new System.Exception("Shared native score missing");
            Debug.Log("[Sandbox] PASS shared guest score shots=2 outside=1");
            return true;
        }
    }
}
