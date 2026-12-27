using System.Linq;
using Footlong;
using UnityEngine;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    // The guide's hands: the game's own gloves beside his body, as players have them. They hang at rest,
    // move while he talks, wave, stop somebody, hold out a shirt and point at a heart.
    internal sealed partial class Guide
    {
        // The wrist from the middle of the chest, where the fingers point and where the back of the hand faces.
        private struct Hold
        {
            internal Vector3 At, Fingers, Back;
            internal float Curl;
            internal Hold(float x, float y, float z, Vector3 fingers, Vector3 back, float curl) { At = new Vector3(x, y, z); Fingers = fingers; Back = back; Curl = curl; }
        }

        private const float HandSpeed = 9;
        // Bent finger joints of the headset's hand model, without the thumb and the finger tips.
        private static readonly int[] knuckles = { 7, 8, 9, 12, 13, 14, 17, 18, 19, 22, 23, 24 };
        private readonly Transform[][] fingers = new Transform[2][];
        private readonly Quaternion[][] straight = new Quaternion[2][];
        private readonly Pose[] wrists = new Pose[2];
        private readonly float[] curls = new float[2];
        private bool handsPlaced;
        // Towards the clothes station, which is behind him.
        private const float PointSeconds = 6;
        private float pointingUntil, pointed;
        private bool Pointing => Time.unscaledTime < pointingUntil && !Busy;
        private Vector3 Station => ClothesStation.At ?? post - facing * Vector3.forward * 12 + Vector3.up * 1.5f;

        private void Turn()
        {
            if (state.Flight != GuideFlight.None) return;
            var toward = Vector3.ProjectOnPlane(Station - post, Vector3.up);
            stand.rotation = Pointing && toward.sqrMagnitude > .1f ? Quaternion.LookRotation(toward) : facing;
        }

        private float wavingUntil, nextGloves, beat;
        internal int HandsShown => fingers.Count(f => f != null);
        internal Transform Middle => bones[2];
        internal Transform Wrist(int side) => fingers[side]?[1];

        private void MakeHands()
        {
            handsPlaced = false;
            fingers[0] = fingers[1] = null;
            var gloves = BotGear.PlainGloves();
            if (!gloves) return;
            for (int side = 0; side < 2; side++)
            {
                var hand = new GameObject(side == 0 ? "Left hand" : "Right hand").transform;
                hand.SetParent(figure.transform, false);
                var joints = PlayerView.CopyGlove(gloves, side == 0 ? Hand.Left : Hand.Right, hand);
                if (joints == null || joints.Length < 2 || !joints[1]) { Object.Destroy(hand.gameObject); continue; }
                fingers[side] = joints;
                straight[side] = joints.Select(j => j ? j.localRotation : Quaternion.identity).ToArray();
            }
        }

        private Hold Wanted(int side, float now, float loud)
        {
            // Everything is said for the right hand. The left one mirrors it.
            float sway = Mathf.Sin(now * 1.1f + side * 1.7f) * .012f;
            var rest = new Hold(.3f, -.2f + sway, .07f, new Vector3(-.08f, -1, .3f), new Vector3(1, 0, .25f), 14);
            if (!state.Down && Acting(side, now) is { } act) return act;
            if (state.Down) return new Hold(.33f, -.12f, .02f, new Vector3(.15f, -1, .1f), new Vector3(.2f, 0, 1), 30);
            if (Pointing && side == 1)
            {
                var shoulder = new Vector3(.24f, .12f, .04f);
                var way = bones[2].InverseTransformDirection(Station - bones[2].TransformPoint(shoulder)).normalized;
                // Not through his own back while he still turns.
                way = new Vector3(Mathf.Max(way.x, way.z < .3f ? .5f : -1), way.y, Mathf.Max(way.z, .3f)).normalized;
                return new Hold(shoulder.x + way.x * .38f, shoulder.y + way.y * .38f, shoulder.z + way.z * .38f, way, new Vector3(.5f, .85f, 0), 70);
            }
            if (now < wavingUntil && side == 1)
                return new Hold(.36f, .3f, .16f, new Vector3(.45f * Mathf.Sin(now * 11), 1, .05f), Vector3.back, 4);
            if (!Speaking) return rest;
            switch ((GuideLine)state.Line)
            {
                case GuideLine.DontShoot:
                case GuideLine.DontCut:
                case GuideLine.Ow:
                    return new Hold(.2f, .1f + sway, .36f, new Vector3(.1f, 1, .15f), Vector3.back, 4);
                case GuideLine.Huh:
                    // Open hands: what shirt?
                    return new Hold(.4f, -.02f + sway, .2f, new Vector3(.7f, .1f, .7f), Vector3.down, 6);
                case GuideLine.God when side == 1:
                    return new Hold(.02f, .0f, .2f, new Vector3(-1, .3f, .05f), Vector3.forward, 8);
            }
            // The louder he speaks, the more they move.
            float lift = Mathf.PerlinNoise(beat, side * 9.3f), aside = Mathf.PerlinNoise(beat, 20 + side * 9.3f), roll = Mathf.PerlinNoise(beat, 40 + side * 9.3f);
            return new Hold(.2f + .12f * aside, -.16f + .22f * lift, .26f + .1f * roll, new Vector3(-.35f + .4f * aside, .1f + .7f * lift, 1), new Vector3(.75f, .5f - roll, -.3f), 22);
        }

        private void MoveHands(float now)
        {
            // The gloves may not be there yet when the Hub opens.
            if (HandsShown == 0 && now >= nextGloves) { nextGloves = now + 2; MakeHands(); }
            float loud = Loudness();
            beat += Time.unscaledDeltaTime * (.5f + Mathf.Clamp01(loud / .08f) * 2.2f);
            var chest = bones[2];
            float quick = Punch >= Swing ? 45 : Punch >= 0 || pulled > 0 && pulled < 1 ? 20 : HandSpeed;
            float step = handsPlaced ? 1 - Mathf.Exp(-quick * Time.unscaledDeltaTime) : 1;
            pointed = Mathf.MoveTowards(pointed, Pointing ? 1 : 0, Time.unscaledDeltaTime * 4);
            for (int side = 0; side < 2; side++)
            {
                var joints = fingers[side];
                if (joints == null) continue;
                var want = Wanted(side, now, loud);
                var mirror = new Vector3(side == 0 ? -1 : 1, 1, 1);
                var turn = Quaternion.LookRotation(Vector3.Scale(want.Fingers, mirror), Vector3.Scale(want.Back, mirror));
                wrists[side] = new Pose(Vector3.Lerp(wrists[side].position, Vector3.Scale(want.At, mirror), step),
                    handsPlaced ? Quaternion.Slerp(wrists[side].rotation, turn, step) : turn);
                joints[1].SetPositionAndRotation(chest.TransformPoint(wrists[side].position), chest.rotation * wrists[side].rotation);
                Touch(side, joints, chest, now);
                curls[side] = Mathf.Lerp(curls[side], HandHeld(side) ? 40 : want.Curl, step);
                foreach (int k in knuckles)
                    if (k < joints.Length && joints[k]) joints[k].localRotation = straight[side][k] * Quaternion.Euler(side == 1 && k < 10 ? curls[side] * (1 - pointed) : curls[side], 0, 0);
            }
            handsPlaced = true;
            Remember();
        }
    }
}
