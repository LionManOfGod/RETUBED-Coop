using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Host: hears the game paint a wound on a character, and passes it on.
    internal static class WoundRelay
    {
        private static Harmony patch;
        internal static Action<Sosig, Gash> Made;
        internal static int Sent;
        private static readonly Dictionary<Sosig, float> sprayed = new Dictionary<Sosig, float>();

        internal static void Start(Action<Sosig, Gash> made)
        {
            Made = made;
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.wounds");
            void After(Type type, string name, string handler, params Type[] with) =>
                patch.Patch(AccessTools.Method(type, name, with.Length == 0 ? null : with), prefix: new HarmonyMethod(typeof(WoundRelay), handler));
            After(typeof(SosigDamageRenderer), nameof(SosigDamageRenderer.AddDamage), nameof(OnDot));
            After(typeof(SosigDamageRenderer), nameof(SosigDamageRenderer.AddDamageLine), nameof(OnLine));
            After(typeof(SosigDamageRenderer), nameof(SosigDamageRenderer.AddDamageMultiple), nameof(OnDots));
            After(typeof(SosigBody), nameof(SosigBody.AddBleeding), nameof(OnBleed), typeof(float), typeof(Footlong.Damage.DamageSummary?));
            After(typeof(SosigBody), nameof(SosigBody.AddBleeding), nameof(OnBleedAt), typeof(float), typeof(Vector3), typeof(Vector3), typeof(Transform));
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
            Made = null;
            sprayed.Clear();
        }

        internal static (byte, Vector3) Local(SosigBody body, Vector3 at)
        {
            byte best = 0;
            float near = float.MaxValue;
            for (int i = 0; i < body.links.Length && i < EnemySnapshot.LinkCount; i++)
            {
                if (!body.links[i]) continue;
                float distance = (body.links[i].transform.position - at).sqrMagnitude;
                if (distance < near) { near = distance; best = (byte)i; }
            }
            var link = body.links[best].transform;
            return (best, Quaternion.Inverse(link.rotation) * (at - link.position));
        }

        private static void Mark(SosigDamageRenderer painter, Vector3 at, float radius, Vector3? end, float endRadius, float damage, float deform, float burn)
        {
            if (Made == null) return;
            var owner = painter.GetComponentInParent<Sosig>();
            if (!owner || !owner.body || owner.body.damageRenderer != painter) return;
            try
            {
                var (link, point) = Local(owner.body, at);
                var (endLink, endPoint) = end.HasValue ? Local(owner.body, end.Value) : (link, Vector3.zero);
                // A blade goes on for many small lines. Only real hits splash.
                bool spray = damage > .25f && (!sprayed.TryGetValue(owner, out float last) || Time.unscaledTime - last > .06f);
                if (spray) { if (sprayed.Count > 200) sprayed.Clear(); sprayed[owner] = Time.unscaledTime; }
                Pass(owner, new Gash
                {
                    Kind = GashKind.Mark, Link = link, EndLink = endLink, Line = end.HasValue, Spray = spray, X = point.x, Y = point.y, Z = point.z,
                    EndX = endPoint.x, EndY = endPoint.y, EndZ = endPoint.z, Radius = radius, EndRadius = endRadius, Damage = damage, Deform = deform, Char = burn
                });
            }
            catch (Exception error) { Debug.LogWarning("[Wounds] Could not pass on a mark. " + error); }
        }

        private static void Pass(Sosig owner, Gash gash)
        {
            Sent++;
            Made(owner, gash);
        }

        private static void OnDot(SosigDamageRenderer __instance, Vector3 __0, float __1, float __2, float __3, float __4) => Mark(__instance, __0, __1, null, 0, __2, __3, __4);
        private static void OnLine(SosigDamageRenderer __instance, Vector3 __0, float __1, Vector3 __2, float __3, float __4, float __5, float __6) =>
            Mark(__instance, __0, __1, __2, __3, __4, __5, __6);
        private static void OnDots(SosigDamageRenderer __instance, SosigDamageRenderer.DamageRendererInput[] __0)
        {
            if (__0 != null) foreach (var dot in __0) Mark(__instance, dot.position, dot.radius, null, 0, dot.damageAmount, dot.deformAmount, dot.charAmount);
        }

        private static void OnBleed(SosigBody __instance, float __0, Footlong.Damage.DamageSummary? __1)
        {
            if (__1.HasValue) OnBleedAt(__instance, __0, __1.Value.position, __1.Value.normal, null);
        }

        private static void OnBleedAt(SosigBody __instance, float __0, Vector3 __1, Vector3 __2, Transform __3)
        {
            if (Made == null || !(__0 > .05f) || !__instance.sosig) return;
            try
            {
                var (link, point) = Local(__instance, __1);
                var way = Quaternion.Inverse(__instance.links[link].transform.rotation) * (__2.sqrMagnitude > .0001f ? __2.normalized : Vector3.up);
                Pass(__instance.sosig, new Gash { Kind = GashKind.Bleed, Link = link, EndLink = link, X = point.x, Y = point.y, Z = point.z, EndX = way.x, EndY = way.y, EndZ = way.z, Damage = Mathf.Min(__0, 1000) });
            }
            catch (Exception error) { Debug.LogWarning("[Wounds] Could not pass on bleeding. " + error); }
        }
    }

    // Shows wounds on meshes that this mod draws, with the game's own painter.
    internal sealed class WoundPainter : IDisposable
    {
        private static readonly int damageMap = Shader.PropertyToID("_DamageMap"), bloodColor = Shader.PropertyToID("_BloodColor"), enableBlood = Shader.PropertyToID("_EnableBlood");
        private static readonly AccessTools.FieldRef<SosigDamageRenderer, Color> colorOf = AccessTools.FieldRefAccess<SosigDamageRenderer, Color>("bloodColor");
        internal static int Painted, Bleeding;
        private readonly SosigDamageRenderer painter;
        private readonly HashSet<Renderer> dressed = new HashSet<Renderer>();
        private readonly List<Material> materials = new List<Material>();
        private static SosigVFX effects;
        private ParticleSystem bleed;
        private float rate;

        // The painter of a character that the game itself runs.
        internal WoundPainter(SosigDamageRenderer painter) { this.painter = painter; }

        // A painter for a copy: on its first mesh, before anything was cut off.
        internal WoundPainter(GameObject part, SosigSkeleton skeleton, SosigBody like)
        {
            part.SetActive(false);
            painter = part.AddComponent<SosigDamageRenderer>();
            AccessTools.Field(typeof(SosigDamageRenderer), "skeleton").SetValue(painter, skeleton);
            if (like.damageRenderer)
                foreach (var name in new[] { "damageMapResolution", "texelSizeMultiplier", "bloodColor", "useScale", "enableBlood" })
                {
                    var field = AccessTools.Field(typeof(SosigDamageRenderer), name);
                    field.SetValue(painter, field.GetValue(like.damageRenderer));
                }
            part.SetActive(true);
            // Its own start is a frame away, and the first wound is now.
            AccessTools.Method(typeof(SosigDamageRenderer), "UpdateSettings").Invoke(painter, null);
        }

        // Splashes and mustard. The game loads them for its own characters only, and a guest has none of those.
        internal static void Prepare()
        {
            if (effects) return;
            foreach (var profile in ContentLoadManager.GetAssetsOfType<SosigProfile>())
            {
                if (!profile || profile.VFX == null || !(profile.VFX.GetAsset() is { } found) || !found) continue;
                if (Singleton<GoreManager>.I && found == Singleton<GoreManager>.I.ConfettiSosigVFX) continue;
                effects = found;
                effects.BeginLoadingAllPrefabs();
                break;
            }
            Debug.Log("[Wounds] Effects: " + (effects ? effects.name : "none"));
        }

        internal static Vector3 At(Transform bone, float x, float y, float z) => bone.position + bone.rotation * new Vector3(x, y, z);

        internal void Paint(Gash gash, Transform[] bones, bool fresh)
        {
            var bone = bones[gash.Link];
            if (!bone || !painter) return;
            var at = At(bone, gash.X, gash.Y, gash.Z);
            if (gash.Kind == GashKind.Bleed) { if (fresh) Bleed(gash, bone, at); return; }
            if (gash.Line) painter.AddDamageLine(at, gash.Radius, At(bones[gash.EndLink], gash.EndX, gash.EndY, gash.EndZ), gash.EndRadius, gash.Damage, gash.Deform, gash.Char);
            else painter.AddDamage(at, gash.Radius, gash.Damage, gash.Deform, gash.Char);
            Painted++;
            if (fresh && gash.Spray) Splash(at, at - bone.position, Mathf.Clamp01(gash.Damage * .5f));
        }

        private SosigVFX Look => Singleton<GoreManager>.I && Singleton<GoreManager>.I.UseConfettiVFX ? Singleton<GoreManager>.I.ConfettiSosigVFX : effects;

        private void Splash(Vector3 at, Vector3 way, float strength)
        {
            var look = Look;
            var prefab = look && look.Damage ? look.Damage.GetPrefabDirect(strength) : null;
            if (prefab) Object.Destroy(Object.Instantiate(prefab, at, Quaternion.LookRotation(way.sqrMagnitude > .0001f ? way : Vector3.up)), 6);
        }

        private void Bleed(Gash gash, Transform bone, Vector3 at)
        {
            var look = Look;
            if (!bleed && look && look.Bleed) bleed = Object.Instantiate(look.Bleed, bone).GetComponent<ParticleSystem>();
            if (!bleed) return;
            bleed.transform.SetParent(bone, true);
            bleed.transform.SetPositionAndRotation(at, Quaternion.LookRotation(bone.rotation * new Vector3(gash.EndX, gash.EndY, gash.EndZ)));
            rate = Mathf.Max(0, rate) + gash.Damage;
            Bleeding++;
        }

        // SosigBody.OnUpdate: less and less, until it stops.
        internal void Tick(bool empty)
        {
            if (!bleed) return;
            if (empty) rate = 0;
            rate = Mathf.Max(0, rate - Time.deltaTime * (rate * .5f + .25f));
            if (rate <= .1f) { if (bleed.isPlaying) bleed.Stop(); return; }
            if (!bleed.isPlaying) bleed.Play();
            float share = Mathf.Clamp01(rate / 20) * .75f + .25f;
            var emission = bleed.emission;
            emission.rateOverTimeMultiplier = share * 12;
            var main = bleed.main;
            main.startSpeedMultiplier = share * 2;
        }

        internal string TrialState => $"painter={(bool)painter} on={(painter && painter.isActiveAndEnabled)} map={(painter && painter.DamageMap)} mesh={AccessTools.Field(typeof(SosigDamageRenderer), "originalMesh").GetValue(painter)} gore={AccessTools.Field(typeof(SosigDamageRenderer), "damageEnabledInSettings").GetValue(painter)} size={AccessTools.Field(typeof(SosigDamageRenderer), "damageMapResolution").GetValue(painter)}";
        internal float Marks
        {
            get
            {
                if (!painter || !painter.DamageMap) return 0;
                var before = RenderTexture.active;
                var map = painter.DamageMap;
                var copy = new Texture2D(map.width, map.height, TextureFormat.RGBA32, false, true);
                try
                {
                    RenderTexture.active = map;
                    copy.ReadPixels(new Rect(0, 0, map.width, map.height), 0, 0);
                    return copy.GetPixels().Sum(c => c.r + c.g);
                }
                finally { RenderTexture.active = before; Object.Destroy(copy); }
            }
        }

        // Clothes that are put on later carry the same wounds.
        internal void Show(IEnumerable<Renderer> skins, MaterialPropertyBlock block)
        {
            if (!painter || !painter.DamageMap) return;
            block.SetTexture(damageMap, painter.DamageMap);
            block.SetColor(bloodColor, colorOf(painter));
            block.SetFloat(enableBlood, painter.enableBlood ? 1 : 0);
            bool on = Singleton<Settings>.I && Singleton<Settings>.I.settings["gore"].goreModeValue == GoreManager.GoreMode.On;
            dressed.RemoveWhere(r => !r);
            foreach (var skin in skins)
            {
                if (!skin || !dressed.Add(skin)) continue;
                foreach (var material in skin.materials)
                {
                    materials.Add(material);
                    // The game's shaders read it from here while it draws in batches.
                    material.SetTexture(damageMap, painter.DamageMap);
                    material.SetColor(bloodColor, colorOf(painter));
                    if (material.HasProperty(enableBlood)) material.SetFloat(enableBlood, painter.enableBlood ? 1 : 0);
                    if (on) material.EnableKeyword("_ENABLE_DAMAGE"); else material.DisableKeyword("_ENABLE_DAMAGE");
                }
            }
        }

        public void Dispose()
        {
            foreach (var material in materials) if (material) Object.Destroy(material);
            materials.Clear();
            if (bleed) Object.Destroy(bleed.gameObject);
        }
    }
}
