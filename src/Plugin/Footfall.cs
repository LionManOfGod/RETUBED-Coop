using System.Linq;
using FMODUnity;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The hop and footstep of SosigBody.TickFootsteps, for figures that only follow
    // another player's game: the other players, and a guest's enemies.
    internal static class Footfall
    {
        internal const float Range = 25;
        internal static AnimationCurve Hop, Sway;
        internal static float Pace;
        private static EventReference footstep;
        private static float askAt;

        internal static bool Learn()
        {
            if (Hop != null) return true;
            if (Time.unscaledTime < askAt) return false;
            askAt = Time.unscaledTime + 2;
            // The Stalker has no footstep.
            var body = Resources.FindObjectsOfTypeAll<SosigBody>().FirstOrDefault(b => b && !((EventReference)AccessTools.Field(typeof(SosigBody), "footstepSound").GetValue(b)).IsNull);
            if (!body) return false;
            object Of(string name) => AccessTools.Field(typeof(SosigBody), name).GetValue(body);
            AnimationCurve Copy(string name)
            {
                var from = (AnimationCurve)Of(name);
                return new AnimationCurve(from.keys) { preWrapMode = from.preWrapMode, postWrapMode = from.postWrapMode };
            }
            Sway = Copy("bobCurve_Horizontal");
            Pace = (float)Of("bobSpeedMult");
            footstep = (EventReference)Of("footstepSound");
            Hop = Copy("bobCurve_Vertical");
            Debug.Log($"[Walk] Learned from {body.name}: pace={Pace} height={Hop.Evaluate(0):F3}/{Hop.Evaluate(.25f):F3}/{Hop.Evaluate(.5f):F3}/{Hop.Evaluate(.75f):F3} sound={!footstep.IsNull}");
            return true;
        }

        internal static void Heavy(Vector3 at) => HeavySteps.Play(footstep, at);

        internal static float Effort(float speed) => Mathf.Clamp(Mathf.Pow(speed, .33f) - .05f, 0, 2);

        internal static void Play(Vector3 at, float effort)
        {
            var player = Singleton<Player>.I;
            if (footstep.IsNull || !Singleton<global::Audio>.I || !player || !player.Head ||
                (player.Head.position - at).sqrMagnitude > Range * Range) return;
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
