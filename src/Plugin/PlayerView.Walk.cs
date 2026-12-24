using System.Linq;
using FMODUnity;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The game's characters hop along on their lowest part, with one sound per hop. This is
    // SosigBody.TickFootsteps with the same curves and sound, for a player's figure.
    internal sealed partial class PlayerView
    {
        private const float Standing = .5f, SoundRange = 25;
        // How much of the hop each part follows. The head stays where the player's head is.
        private static readonly float[] Follow = { 1, .4f, .1f };
        private static AnimationCurve hop, sway;
        private static EventReference footstep;
        private static float pace, askWalkAt;
        private Vector3 walkedFrom, drift, bounce;
        private float hopAt, stride, strideSum;
        private int strides;
        private bool walking;
        internal static int Steps;
        internal Vector3 Bounce => bounce;
        // How far the shown head is from where the player's head puts it.
        internal float HeadSlip { get; private set; }
        internal float Drift => new Vector2(drift.x, drift.z).magnitude;

        private static bool LearnWalk()
        {
            if (hop != null) return true;
            if (Time.unscaledTime < askWalkAt) return false;
            askWalkAt = Time.unscaledTime + 2;
            var body = Resources.FindObjectsOfTypeAll<SosigBody>().FirstOrDefault(b => b);
            if (!body) return false;
            object Of(string name) => AccessTools.Field(typeof(SosigBody), name).GetValue(body);
            AnimationCurve Copy(string name)
            {
                var from = (AnimationCurve)Of(name);
                return new AnimationCurve(from.keys) { preWrapMode = from.preWrapMode, postWrapMode = from.postWrapMode };
            }
            sway = Copy("bobCurve_Horizontal");
            pace = (float)Of("bobSpeedMult");
            footstep = (EventReference)Of("footstepSound");
            hop = Copy("bobCurve_Vertical");
            Debug.Log($"[Walk] Learned from {body.name}: pace={pace} height={hop.Evaluate(0):F3}/{hop.Evaluate(.25f):F3}/{hop.Evaluate(.5f):F3}/{hop.Evaluate(.75f):F3} sound={!footstep.IsNull}");
            return true;
        }

        private void Walk(bool upright)
        {
            float dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
            var at = markers[0].position;
            var moved = at - walkedFrom;
            walkedFrom = at;
            if (dt <= 0) return;
            // A teleport or a first sight is not a walk.
            if (moved.sqrMagnitude > 1) moved = Vector3.zero;
            drift = Vector3.Lerp(drift, moved / dt, 1 - Mathf.Exp(-6 * dt));
            float speed = Drift, rise = Mathf.Abs(drift.y);
            // Leaning and looking around move the head too. A jump or a fall has no steps.
            walking = upright && !Emerging && speed > (walking ? Standing * .7f : Standing) && !(rise > 1.5f && rise > speed * .9f);
            if (!walking && stride <= 0 && bounce == Vector3.zero || !LearnWalk()) return;
            float effort = walking ? Mathf.Clamp(Mathf.Pow(speed, .33f) - .05f, 0, 2) : 0;
            stride = Mathf.MoveTowards(stride, effort, 6 * dt);
            if (walking) { strideSum += effort; strides++; }
            hopAt += effort * dt * pace;
            if (hopAt >= 1)
            {
                hopAt %= 1;
                Footstep(strides > 0 ? strideSum / strides : effort);
                strideSum = strides = 0;
            }
            float height = Mathf.Clamp01(stride * .5f) * hop.Evaluate(hopAt), side = stride * .5f * sway.Evaluate(hopAt * .5f);
            bounce = Vector3.Lerp(bounce, stride <= 0 ? Vector3.zero : new Vector3(side, height, 0), 1 - Mathf.Exp(-25 * dt));
            if (stride <= 0 && bounce.sqrMagnitude < 1e-6f) bounce = Vector3.zero;
            if (!upright) return;
            for (int i = 0; i < Follow.Length; i++) bones[i].position += root.rotation * bounce * Follow[i];
            HeadSlip = Vector3.Distance(bones[3].position, markers[0].position - markers[0].rotation * new Vector3(0, .1f, .1f));
        }

        private void Footstep(float effort)
        {
            Steps++;
            var player = Singleton<Player>.I;
            var at = bones[0].position;
            if (footstep.IsNull || !Singleton<global::Audio>.I || !player || !player.Head ||
                (player.Head.position - at).sqrMagnitude > SoundRange * SoundRange) return;
            float loud = Mathf.Clamp01(effort * .5f);
            // It has a place and no owner, so SoundRelay does not send it on.
            Singleton<global::Audio>.I.PlaySound(footstep, new SoundParams
            {
                WorldPos = at, OcclusionGroup = AudioOcclusionGroup.Near, OcclusionInterval = 0,
                ExtraParameters = new[] { ("Intensity", loud), ("Pitch", loud * 4 - 2) }
            });
        }
    }
}
