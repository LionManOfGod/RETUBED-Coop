using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Two players once saw no dot in a holographic sight, and no test has shown why. This looks at the sights in this
    // player's hands, writes down how each one is, and puts a lost dot back.
    internal static class SightCheck
    {
        private static readonly AccessTools.FieldRef<ReflexSight, MeshRenderer> glass = AccessTools.FieldRefAccess<ReflexSight, MeshRenderer>("_lensRenderer");
        private static readonly AccessTools.FieldRef<ReflexSight, ReflexSightReticle> reticle = AccessTools.FieldRefAccess<ReflexSight, ReflexSightReticle>("_currentReticle");
        private static readonly AccessTools.FieldRef<ReflexSight, int> index = AccessTools.FieldRefAccess<ReflexSight, int>("_reticleIndex");
        private static readonly AccessTools.FieldRef<ReflexSight, int> usual = AccessTools.FieldRefAccess<ReflexSight, int>("_defaultReticleIndex");
        private static readonly AccessTools.FieldRef<ReflexSight, int> usualBright = AccessTools.FieldRefAccess<ReflexSight, int>("_defaultReticleIntensityIndex");
        private static readonly AccessTools.FieldRef<ReflexSight, Vector2> zero = AccessTools.FieldRefAccess<ReflexSight, Vector2>("_baseZeroWindageElevationDegrees");
        private static readonly System.Reflection.MethodInfo place = AccessTools.Method(typeof(ReflexSight), "UpdateProjectionParams");
        private static readonly int picture = Shader.PropertyToID("_MainTex"), bright = Shader.PropertyToID("_ReticleIntensity"), at = Shader.PropertyToID("_ReticlePosSize");
        // A dot this far off, in degrees, is outside the glass. The game's own corrections are below one.
        private const float Far = 3;
        private static readonly HashSet<int> written = new HashSet<int>();
        private static readonly List<ReflexSight> sights = new List<ReflexSight>();
        private static float next;

        internal static void Tick(Player player)
        {
            if (Time.unscaledTime < next || !player) return;
            next = Time.unscaledTime + 1;
            Hand(player.LeftInteractionHand);
            Hand(player.RightInteractionHand);
        }

        private static void Hand(InteractionHand hand)
        {
            if (!hand || !hand.IsHoldingSomething || !(hand.HoldingInteractable is { } item) || !item) return;
            try
            {
                foreach (var part in Handovers.Everything(item))
                {
                    part.GetComponentsInChildren(false, sights);
                    foreach (var sight in sights) Look(sight);
                }
            }
            catch (Exception error)
            {
                next = Time.unscaledTime + 60;
                Debug.LogWarning("[Sight] " + error.Message);
            }
        }

        internal static string Look(ReflexSight sight)
        {
            var lens = glass(sight);
            if (!lens || !lens.sharedMaterial) return null;
            var look = lens.sharedMaterial;
            string wrong = "";
            if (!lens.enabled) wrong += " glass off";
            if (!look.GetTexture(picture) || look.GetTexture(picture) == Texture2D.blackTexture || !reticle(sight)) wrong += " no picture";
            if (look.GetFloat(bright) <= 0) wrong += " dark";
            if (zero(sight).magnitude > Far || float.IsNaN(zero(sight).x + zero(sight).y)) wrong += " far off";
            if (wrong == "" && written.Contains(sight.GetInstanceID())) return wrong;
            if (written.Count > 500) written.Clear();
            written.Add(sight.GetInstanceID());
            Debug.Log($"[Sight] {sight.name}:{(wrong == "" ? " ok" : wrong)}, picture {(look.GetTexture(picture) ? look.GetTexture(picture).name : "none")} {index(sight)}, brightness {look.GetFloat(bright):F2} {sight.IntensityIndex}, place {look.GetVector(at):F2}, layer {lens.gameObject.layer}, {string.Join(" ", look.shaderKeywords)}.");
            if (wrong == "") return wrong;
            lens.enabled = true;
            if (wrong.Contains("picture"))
            {
                int which = index(sight);
                index(sight) = -1;
                if (reticle(sight)) { reticle(sight).ReleaseTextures(); reticle(sight) = null; }
                sight.SetReticle(which >= 0 ? which : usual(sight));
            }
            if (wrong.Contains("dark"))
            {
                int which = usualBright(sight);
                if (sight.IntensityIndex == which) sight.SetReticleIntensity(which > 0 ? which - 1 : which + 1);
                sight.SetReticleIntensity(which);
            }
            if (wrong.Contains("far off")) { zero(sight) = Vector2.zero; place.Invoke(sight, null); }
            return wrong;
        }
    }
}
