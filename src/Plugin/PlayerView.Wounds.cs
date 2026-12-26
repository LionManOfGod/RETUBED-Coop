using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The wrist menu's figure of the player shows wounds with the game's own damage
    // painter. The bodies that other players see use the same painter and numbers.
    internal sealed partial class PlayerView
    {
        private static readonly int damageMap = Shader.PropertyToID("_DamageMap"), bloodColor = Shader.PropertyToID("_BloodColor"),
            enableBlood = Shader.PropertyToID("_EnableBlood");
        private SosigDamageRenderer damage;
        private readonly HashSet<Renderer> painted = new HashSet<Renderer>();
        private readonly List<Material> paintedMaterials = new List<Material>();
        internal int Wounds { get; private set; }
        internal static int Painted, OwnPainted;

        // How the game paints blood on a player and which burst goes with it. Finding them goes through
        // everything that is loaded, so a raid does it while the level loads and not at the first hit.
        private static readonly List<(System.Reflection.FieldInfo Field, object Value)> look = new List<(System.Reflection.FieldInfo, object)>();
        internal static void Warm()
        {
            if (look.Count > 0) return;
            var mirror = Resources.FindObjectsOfTypeAll<PlayerMirrorBody>().FirstOrDefault(m => m.damageRenderer);
            if (!mirror) return;
            foreach (var name in new[] { "damageMapResolution", "texelSizeMultiplier", "bloodColor", "useScale" })
            {
                var field = AccessTools.Field(typeof(SosigDamageRenderer), name);
                look.Add((field, field.GetValue(mirror.damageRenderer)));
            }
        }
        private static SosigVFX FindSpray() => spray ? spray : spray = Resources.FindObjectsOfTypeAll<SosigVFX>().FirstOrDefault(v => v && v != Singleton<GoreManager>.I?.ConfettiSosigVFX);
        internal static void WarmRaid() { Warm(); FindSpray(); }

        // The point is relative to the head, where the wound was made.
        internal void Wound(Vector3 fromHead, float amount, bool fresh = true, float left = 1)
        {
            if (!HasBody || skins.Count == 0 || !Singleton<Settings>.I) return;
            if (!damage)
            {
                var part = skins[0].gameObject;
                part.SetActive(false);
                damage = part.AddComponent<SosigDamageRenderer>();
                AccessTools.Field(typeof(SosigDamageRenderer), "skeleton").SetValue(damage, skeleton);
                Warm();
                foreach (var (field, value) in look) field.SetValue(damage, value);
                part.SetActive(true);
                // Its own start is a frame away, and the first wound is now.
                AccessTools.Method(typeof(SosigDamageRenderer), "UpdateSettings").Invoke(damage, null);
            }
            var at = markers[0].TransformPoint(fromHead);
            var surface = skeleton.ClosestPointOnSosigSurface(at);
            // PlayerMirrorBody.PlayerTakeDamage
            float size = Mathf.Clamp01((amount - 1) / 99), strength = Mathf.Clamp(amount / 5, 0, 2);
            if (left < 1) strength = Mathf.Min(1, strength) * left;
            damage.AddDamage(surface, size * .39f + .01f, strength, strength, 0);
            Wounds++;
            Painted++;
            if (fresh) Spray(surface, size);
        }

        internal static int Faded;
        internal float Marks => damage && damage.DamageMap ? Brightness(damage.DamageMap) : 0;

        // The marks stay where they are and lose this much of their strength.
        internal void Fade(float left)
        {
            if (damage) Fade(damage, left);
        }

        private static Material dimmer;
        private static void Fade(SosigDamageRenderer painter, float left)
        {
            if (!painter.DamageMap) return;
            Faded++;
            if (left <= 0) { painter.ResetDamage(); return; }
            if (!dimmer)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (!shader) return;
                dimmer = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                // What is there, times the alpha of what is drawn.
                dimmer.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                dimmer.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                dimmer.SetInt("_Cull", 0);
                dimmer.SetInt("_ZWrite", 0);
                dimmer.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            var before = RenderTexture.active;
            RenderTexture.active = painter.DamageMap;
            GL.PushMatrix();
            try
            {
                dimmer.SetPass(0);
                GL.LoadOrtho();
                GL.Begin(GL.QUADS);
                GL.Color(new Color(0, 0, 0, left));
                GL.Vertex3(0, 0, 0); GL.Vertex3(0, 1, 0); GL.Vertex3(1, 1, 0); GL.Vertex3(1, 0, 0);
                GL.End();
            }
            finally { GL.PopMatrix(); RenderTexture.active = before; }
        }

        private static float Brightness(RenderTexture map)
        {
            var before = RenderTexture.active;
            var copy = new Texture2D(map.width, map.height, TextureFormat.RGBA32, false, true);
            try
            {
                RenderTexture.active = map;
                copy.ReadPixels(new Rect(0, 0, map.width, map.height), 0, 0);
                return copy.GetPixels().Sum(c => c.r);
            }
            finally { RenderTexture.active = before; Object.Destroy(copy); }
        }

        // Players have no mustard of their own. The burst makes the hit easy to notice.
        // A guest has no enemies of its own to take it from, and looked for it at every hit.
        private static SosigVFX spray;
        private void Spray(Vector3 surface, float strength)
        {
            var gore = Singleton<GoreManager>.I;
            var manager = Singleton<AIManager>.I;
            if (!gore || !manager) return;
            SosigVFX effects = null;
            if (gore.UseConfettiVFX) effects = gore.ConfettiSosigVFX;
            else foreach (var actor in manager.sosigs) if (actor && actor.body && (effects = actor.body.VFX)) break;
            if (!effects) effects = FindSpray();
            var prefab = effects && effects.Damage ? effects.Damage.GetPrefabDirect(strength) : null;
            if (!prefab) return;
            var way = surface - bones[2].position;
            Object.Destroy(Object.Instantiate(prefab, surface, Quaternion.LookRotation(way.sqrMagnitude > .0001f ? way : Vector3.up)), 6);
        }

        // Clothes that are put on later carry the same wounds.
        private void ShowWounds()
        {
            if (!damage || !damage.DamageMap) return;
            matrices.SetTexture(damageMap, damage.DamageMap);
            matrices.SetColor(bloodColor, (Color)AccessTools.Field(typeof(SosigDamageRenderer), "bloodColor").GetValue(damage));
            matrices.SetFloat(enableBlood, damage.enableBlood ? 1 : 0);
            bool on = Singleton<Settings>.I && Singleton<Settings>.I.settings["gore"].goreModeValue == GoreManager.GoreMode.On;
            painted.RemoveWhere(r => !r);
            foreach (var skin in skins)
            {
                if (!painted.Add(skin)) continue;
                foreach (var material in skin.materials)
                {
                    paintedMaterials.Add(material);
                    // The game's shaders read it from here while it draws in batches.
                    material.SetTexture(damageMap, damage.DamageMap);
                    material.SetColor(bloodColor, (Color)AccessTools.Field(typeof(SosigDamageRenderer), "bloodColor").GetValue(damage));
                    if (material.HasProperty(enableBlood)) material.SetFloat(enableBlood, damage.enableBlood ? 1 : 0);
                    if (on) material.EnableKeyword("_ENABLE_DAMAGE"); else material.DisableKeyword("_ENABLE_DAMAGE");
                }
            }
        }

        private void DropWounds()
        {
            foreach (var material in paintedMaterials) if (material) Object.Destroy(material);
            paintedMaterials.Clear();
        }

        internal static void FadeOwn(float left)
        {
            foreach (var mirror in Mirrors.All)
                if (mirror.damageRenderer) Fade(mirror.damageRenderer, left);
        }

        // This player's own figure in the wrist menu and in mirrors.
        private static bool ownShown;
        internal static void WoundOwn(Vector3 at, float amount)
        {
            OwnPainted++;
            var show = AccessTools.Method(typeof(PlayerMirrorBody), "PlayerTakeDamage");
            foreach (var mirror in Mirrors.All)
                // A menu that was never opened has no figure yet.
                if (mirror.damageRenderer && mirror.skeleton && AccessTools.Field(typeof(SosigDamageRenderer), "originalMesh").GetValue(mirror.damageRenderer) as Mesh)
                {
                    show.Invoke(mirror, new object[] { new Footlong.Damage.DamageSummary { amount = amount, position = at } });
                    if (!ownShown) { ownShown = true; Debug.Log($"[Wounds] The first hit shows on this player's own figure {mirror.name}."); }
                }
        }
    }
}
