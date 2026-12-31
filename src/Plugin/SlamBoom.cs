using System;
using System.Linq;
using FMODUnity;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The Berserker's body slam: the game's own explosion to look at, with everything that hurts, pushes or
    // alarms taken out, and a thud from far below.
    internal static class SlamBoom
    {
        internal static int Booms;
        internal static string Shown = "";
        private static readonly Type[] payloads = { typeof(ForceExplosion), typeof(FragExplosion) };
        private static readonly string[] likes = { "VFX_Explosion_Generic_Small", "VFX_Explosion_Gas", "FragGrenadeExplosion", "VFX_Explosion_Generic_Tiny" };
        private static bool asked;
        private static GameObject prefab, workshop;
        private static byte[] thud;
        private const int Rate = 24000;
        private const float Size = 3.5f;

        // Beforehand, so that nothing has to load when he comes down.
        internal static void Load()
        {
            thud ??= Thud();
            if (asked) return;
            asked = true;
            foreach (var effect in ContentLoadManager.GetAssetsOfType<VisualEffectDef>())
                if (effect && effect.name.IndexOf("Explosion", StringComparison.OrdinalIgnoreCase) >= 0)
                    try { effect.BeginLoadingPrefab(); }
                    catch (Exception error) { Debug.LogWarning($"[Slam] Could not load {effect.name}. {error.Message}"); }
        }

        internal static void Play(Vector3 floor)
        {
            Booms++;
            Load();
            if (!prefab) prefab = Find();
            var at = floor + Vector3.up * .15f;
            EventReference sound = default;
            if (prefab)
            {
                if (!workshop) { workshop = new GameObject("Slams"); workshop.SetActive(false); }
                var copy = Object.Instantiate(prefab, at, Quaternion.identity, workshop.transform);
                foreach (var part in copy.GetComponentsInChildren<Component>(true))
                {
                    if (!part || part is Transform or ParticleSystem or ParticleSystemRenderer or Light or LightFlashTrigger or DestroyAfter || part.GetType().Name == "DestroySelf") continue;
                    if (sound.IsNull && payloads.Contains(part.GetType()) && AccessTools.Field(part.GetType(), "sound")?.GetValue(part) is EventReference own) sound = own;
                    Object.DestroyImmediate(part);
                }
                // It is made for a small charge, and he is a whole body.
                foreach (var burst in copy.GetComponentsInChildren<ParticleSystem>(true)) { var main = burst.main; main.scalingMode = ParticleSystemScalingMode.Hierarchy; }
                foreach (var light in copy.GetComponentsInChildren<Light>(true)) light.range *= 2;
                copy.transform.localScale *= Size;
                copy.transform.SetParent(null, true);
                Object.Destroy(copy, 8);
                Shown = prefab.name;
            }
            HeavySteps.Slam(at, sound);
            var place = new GameObject("Slam");
            place.transform.position = at;
            Object.Destroy(place, 4);
            GameSound.Play(thud, Rate, 1, place.transform, 2.5f);
            Debug.Log($"[Slam] {(prefab ? prefab.name : "no explosion is loaded")}, boom={!sound.IsNull}.");
        }

        private static GameObject Find()
        {
            var all = payloads.SelectMany(t => Resources.FindObjectsOfTypeAll(t)).OfType<Component>().Where(p => !p.gameObject.scene.IsValid()).Select(p => p.transform.root.gameObject).Distinct().ToArray();
            foreach (string name in likes) if (all.FirstOrDefault(o => o.name == name) is { } one) return one;
            return null;
        }

        // From 75 down to 28 Hz, driven hard so that small speakers carry it too, with a dull smack in front.
        private static byte[] Thud()
        {
            var samples = new float[(int)(Rate * 1.4f)];
            var noise = new System.Random(5);
            double phase = 0;
            float low = 0, lower = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / Rate;
                phase += 2 * System.Math.PI * (28 + 47 * Mathf.Exp(-9 * t)) / Rate;
                low += .05f * ((float)noise.NextDouble() * 2 - 1 - low);
                lower += .05f * (low - lower);
                float body = (float)System.Math.Sin(phase) * Mathf.Exp(-3.2f * t) + .35f * (float)System.Math.Sin(2 * phase) * Mathf.Exp(-6 * t);
                float smack = low * 5 * Mathf.Exp(-38 * t), rubble = lower * 5 * Mathf.Exp(-4 * t);
                samples[i] = .95f * (float)System.Math.Tanh(2.2f * (body + smack + rubble)) * Mathf.Min(1, t * 700) * Mathf.Min(1, (1.4f - t) * 8);
            }
            return GameSound.Pcm(samples);
        }
    }
}
