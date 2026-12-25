using UnityEngine;

namespace RetubedCoop
{
    // Where a player's body is, from nothing but their head and how high it is. Upright it folds until it fits
    // above the floor. Lower than that it lies flat behind the head, and rolls to the side or the back
    // with it. The player's own game and the others' come to the same answer from the same head.
    internal sealed class Posture
    {
        // From the middle of a limb to its skin, and the head heights where the body goes down and gets up.
        internal const float Thick = .15f, LieBelow = .72f, RiseAbove = .82f;
        private const float DownSeconds = .3f, Twist = 70, Still = 20, RollSpeed = 8;
        // The chest and the waist under the head of somebody who stands, where rigs and belts are made to fit.
        private static readonly Vector3 Chest = new Vector3(0, -.5f, -.1f);
        private bool low, placed, rolling;
        private float down, yaw, roll;
        internal readonly Pose[] Limbs = new Pose[4];
        // Where the frame that gear hangs on is once the body is down.
        internal Pose Laid { get; private set; }
        internal float Floor { get; private set; }
        internal bool Down => down > 0;
        internal float Lying => Mathf.SmoothStep(0, 1, down);
        // 0 on the belly, 90 and -90 on a side, 180 on the back.
        internal float Roll => roll;

        // The hit area runs from the feet to the neck.
        internal Vector3 Feet => Limbs[0].position - .2f * Limbs[0].up;
        internal Vector3 Neck => Limbs[2].position + .1f * Limbs[2].up;
        internal Vector3 Front => Limbs[1].forward;

        internal void Reset() { placed = low = rolling = false; down = roll = 0; }

        // How far the lowest skin is under the head when folded this much.
        private static float Reach(float bend)
        {
            float outer = Mathf.Cos(55 * bend * Mathf.Deg2Rad);
            return .1f + .2f + .2f * (3 * outer + 2 * Mathf.Cos(78 * bend * Mathf.Deg2Rad)) + .15f * outer + Thick;
        }

        internal void Update(Vector3 head, Quaternion turn, float height, float seconds)
        {
            Floor = head.y - height;
            low = height < (low ? RiseAbove : LieBelow);
            down = placed ? Mathf.MoveTowards(down, low ? 1 : 0, Mathf.Min(.1f, seconds) / DownSeconds) : low ? 1 : 0;
            if (down <= 0 || !placed) { yaw = turn.eulerAngles.y; roll = 0; rolling = false; }
            placed = true;
            if (down > 0) Follow(turn, seconds);

            var upright = Quaternion.Euler(0, turn.eulerAngles.y, 0);
            var along = Quaternion.Euler(0, yaw, 0);
            var side = Quaternion.Euler(0, roll, 0);
            float flat = Lying, bend = Mathf.Clamp01((1.6f - height) / 1.15f);
            while (bend < 1 && Reach(bend) > height) bend = Mathf.Min(1, bend + .02f);

            var top = head - turn * new Vector3(0, .1f, .1f);
            if (Down) top.y = Mathf.Max(top.y, Floor + Thick);
            Limbs[3] = new Pose(top, turn);
            for (int i = 2; i >= 0; i--)
            {
                var upper = Limbs[i + 1];
                var rotation = Quaternion.Slerp(upright, turn, i == 2 ? .25f : 0) * Quaternion.Euler(bend * (i == 1 ? -78 : 55), 0, 0);
                var joint = upper.up;
                if (Down)
                {
                    // As steep as it takes to rest on the floor.
                    float room = upper.position.y - (i == 2 ? 0 : .2f * upper.up.y) - Floor - Thick;
                    float steep = Mathf.Acos(Mathf.Clamp01(room / (i == 2 ? .4f : .2f))) * Mathf.Rad2Deg;
                    rotation = Quaternion.Slerp(rotation, along * Quaternion.Euler(steep, 0, 0) * side, flat);
                    if (i == 2) joint = Vector3.Slerp(joint, rotation * Vector3.up, flat);
                }
                var at = upper.position - .2f * (joint + rotation * Vector3.up);
                // A squat is lower than the body folds. The limbs push into each other then.
                at.y = Mathf.Max(at.y, Floor + Thick + .15f * Mathf.Abs((rotation * Vector3.up).y));
                Limbs[i] = new Pose(at, rotation);
            }
            // Gear hangs on one stiff frame. It goes from the chest through the waist.
            var spine = Limbs[2].position - Limbs[1].position;
            float lean = Mathf.Atan2(new Vector2(spine.x, spine.z).magnitude, spine.y) * Mathf.Rad2Deg;
            var lying = along * Quaternion.Euler(lean, 0, 0) * side;
            Laid = new Pose(Limbs[2].position - lying * Chest, lying);
        }

        private void Follow(Quaternion turn, float seconds)
        {
            Vector3 up = turn * Vector3.up, ahead = turn * Vector3.forward;
            static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
            // The feet are away from the top of the head. On the belly with the head raised they are behind it.
            var toward = Flat(up);
            if (Mathf.Abs(roll) < 100 && ahead.y < .5f) toward += Flat(ahead) * Mathf.Max(0, up.y);
            // Straight up or down says nothing. Looking around while lying there does not sweep the floor.
            if (toward.magnitude > .35f)
            {
                float want = Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg;
                yaw = want - Mathf.Clamp(Mathf.DeltaAngle(yaw, want), -Twist, Twist);
            }
            var axis = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            // Which way the chest faces. With the neck straight that is where the face looks. With the
            // head raised off the floor it is under the chin, or over the face when the feet are in sight.
            var face = Vector3.ProjectOnPlane(ahead, axis);
            var crown = Vector3.ProjectOnPlane(up, axis);
            float raised = crown.magnitude;
            var chest = face * (1 - raised) + crown * (Vector3.Dot(ahead, axis) < -.2f ? raised : -raised);
            if (chest.sqrMagnitude < .04f) return;
            float target = Vector3.SignedAngle(Vector3.down, chest, axis), far = Mathf.DeltaAngle(roll, target);
            // Small turns of the head leave the body and its pockets where they are.
            rolling = Mathf.Abs(far) > (rolling ? 2 : Still);
            if (rolling) roll = Mathf.DeltaAngle(0, roll + far * (1 - Mathf.Exp(-RollSpeed * Mathf.Min(.1f, seconds))));
        }
    }

    // Turns this player's own rig, belt, pack and hit area along with the body, so they are not under the floor.
    internal static class OwnGear
    {
        private static HarmonyLib.Harmony patch;
        internal static bool On;
        internal static readonly Posture Body = new Posture();
        private static float lastHeight;
        // The game lets the gear follow a turn slowly. Laying it down starts from there, without a jump.
        private static Quaternion upright;
        internal static (Quaternion Turn, float Height)? TrialHead;

        internal static void Start()
        {
            if (patch != null) return;
            patch = new HarmonyLib.Harmony("lionmanofgod.coop.prone");
            patch.Patch(HarmonyLib.AccessTools.Method(typeof(Footlong.Player), "Update_TorsoTransform"), postfix: new HarmonyLib.HarmonyMethod(typeof(OwnGear), nameof(Lay)));
            patch.Patch(HarmonyLib.AccessTools.Method(typeof(Footlong.Player), "Update_Hitboxes"), postfix: new HarmonyLib.HarmonyMethod(typeof(OwnGear), nameof(LayHits)));
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
            On = false;
            Body.Reset();
        }

        // The game stands the hit area up from the floor to the head.
        private static void LayHits(Footlong.PlayerHitbox ____hitboxTorso)
        {
            if (Body.Lying <= .5f || !____hitboxTorso || !(____hitboxTorso.Collider is CapsuleCollider capsule)) return;
            var along = Body.Neck - Body.Feet;
            ____hitboxTorso.transform.SetPositionAndRotation(Body.Feet, Quaternion.LookRotation(Vector3.ProjectOnPlane(Body.Front, along), along));
            capsule.height = Mathf.Max(2 * capsule.radius, along.magnitude);
            capsule.center = Vector3.up * (.5f * capsule.height);
        }

        private static void Lay(Footlong.Player __instance, Transform ____transTorso, float ____torsoRotationSpeed)
        {
            if (!On && TrialHead == null || !__instance.Head || !____transTorso) { Body.Reset(); return; }
            float height = __instance.Head.position.y - __instance.Playspace.position.y;
            // Zero is a headset without a position. One that has been up is really that low.
            if (height > .5f) lastHeight = height;
            if (lastHeight <= 0 && TrialHead == null) return;
            Body.Update(__instance.Head.position, TrialHead?.Turn ?? __instance.Head.rotation, Mathf.Clamp(TrialHead?.Height ?? height, Appearance.Lowest, 3), Time.unscaledDeltaTime);
            if (!Body.Down) { upright = ____transTorso.rotation; return; }
            var turn = Quaternion.Euler(0, __instance.Head.eulerAngles.y, 0);
            upright = ____torsoRotationSpeed > 0 ? Quaternion.Slerp(upright, turn, Time.deltaTime * ____torsoRotationSpeed) : turn;
            ____transTorso.SetPositionAndRotation(Vector3.Lerp(__instance.Head.position, Body.Laid.position, Body.Lying), Quaternion.Slerp(upright, Body.Laid.rotation, Body.Lying));
        }
    }
}
