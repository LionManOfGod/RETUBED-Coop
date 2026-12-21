using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private Quaternion initialHub;
        private float rotationSeen;
        private int spinnerStep;
        private long spinnerAt;
        private bool SpinnerTrial(long now)
        {
            if (spinnerStep == 4 || courses.Count == 0) return true;
            if (spinnerStep == 0)
            {
                if (!guest)
                {
                    var c = courses.Values.First(v => v.name == "3GunChallenge");
                    fixture = true;
                    manager.challengeSceneRunner.challengeDefinition = c.challengeDefinition;
                    c.Setup(-1);
                    if (!c.running) c.StartChallenge();
                }
                if (!course || course.name != "3GunChallenge" || guest && coursePhase != 4) return false;
                var plate = plates[0];
                initialHub = spinners.Single().rotation;
                var bounds = plate.GetComponent<Collider>().bounds;
                Debug.Log($"[Sandbox] Spinner targets={StageTargets} hubs={spinners.Count} plates={plates.Length} first={bounds} parent={plate.transform.parent} rot={plate.transform.eulerAngles}");
                if (guest)
                {
                    var player = Singleton<Player>.I;
                    var forward = bounds.size.x < bounds.size.z ? Vector3.right : Vector3.forward;
                    var start = bounds.center - forward * 2.4f;
                    if (Physics.Raycast(start + Vector3.up*.3f,Vector3.down,out var floor,4f,
                        player.CharacterController.Motor.StableGroundLayers,QueryTriggerInteraction.Ignore))
                        start = floor.point;
                    player.Teleport(start,forward);
                }
                spinnerAt = now;
                spinnerStep++;
            }
            if (spinnerStep == 1)
            {
                if (now-spinnerAt < 1200) return false;
                if (guest)
                {
                    var plate = plates[0];
                    var point = plate.GetComponent<Collider>().bounds.center;
                    if (!ShootTrial(point)) return false;
                    Object.Destroy(pistol.gameObject,.5f);
                }
                spinnerStep++;
            }
            if (spinnerStep == 2)
            {
                if (guest ? plates[0].gameObject.activeSelf || session.AcknowledgedShots < 4 : !plates[0].Broken) return false;
                if (guest && (float)HarmonyLib.AccessTools.Field(typeof(BreakableProp),"health").GetValue(plates[0]) <= 0)
                    throw new System.Exception("Guest projectile damaged the local spinner.");
                Debug.Log("[Sandbox] Spinner plate broken");
                spinnerAt = now;
                spinnerStep++;
            }
            if (course)
            {
                rotationSeen = Mathf.Max(rotationSeen, Quaternion.Angle(initialHub,spinners[0].rotation));
                if (now-spinnerAt < 1800) return false;
            }
            if (!guest)
            {
                course.DisableChallenge();
                if (course) throw new System.Exception("Spinner course did not clear.");
                manager.CurrentChallengeDefinition = savedDefinition;
                manager.currentID = savedId;
                manager.challengeSceneRunner.challengeDefinition = oldScene;
                fixture = false;
                Change(RangePhase.Idle);
            }
            if (course) return false;
            if (plates[0].Broken || !plates[0].gameObject.activeSelf)
                throw new System.Exception("Spinner plate failed to reset.");
            var health = (float)HarmonyLib.AccessTools.Field(typeof(BreakableProp),"health").GetValue(plates[0]);
            var maximum = (float)HarmonyLib.AccessTools.Field(typeof(BreakableProp),"maxHealth").GetValue(plates[0]);
            Debug.Log($"[Sandbox] Spinner motion={rotationSeen:F1} health={health}/{maximum}");
            if (health != maximum || rotationSeen < 5)
                throw new System.Exception("Spinner movement or durability reset missing.");
            Debug.Log("[Sandbox] PASS guest spinner hit and reset");
            spinnerStep++;
            return true;
        }
    }
}
