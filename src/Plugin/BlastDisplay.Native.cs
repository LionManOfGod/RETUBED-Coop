using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using FMODUnity;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The game's own explosion with everything that hurts, pushes or stuns taken out
    // before it wakes up. The host has already dealt with all of that.
    internal sealed partial class BlastDisplay
    {
        private static readonly Type[] payloads =
        {
            typeof(ForceExplosion), typeof(FragExplosion), typeof(StunExplosion), typeof(CryoExplosion),
            typeof(VoltExplosion), typeof(ChaffExplosion), typeof(CleanseExplosion), typeof(GravSinkExplosion)
        };
        private readonly Dictionary<uint, GameObject> prefabs = new Dictionary<uint, GameObject>();
        private readonly List<(uint Prefab, Vector3 At, float Time)> shown = new List<(uint, Vector3, float)>();
        private readonly List<VisualEffectDef> loading = new List<VisualEffectDef>();
        private readonly List<ObjectHandle<GameObject>> grenades = new List<ObjectHandle<GameObject>>();
        private GameObject workshop;
        private float searchAgain;
        internal static int Natives, StandIns;

        // The game loads some effects only once a grenade needs them. That grenade is
        // on the host's computer, so a guest has them ready beforehand.
        private void LoadEffects()
        {
            foreach (var effect in ContentLoadManager.GetAssetsOfType<VisualEffectDef>())
            {
                if (!effect) continue;
                try { effect.BeginLoadingPrefab(); loading.Add(effect); }
                catch (Exception error) { Debug.LogWarning($"[Blast] Could not load {effect.name}. {error.Message}"); }
            }
            // A plain grenade brings its explosion along instead.
            foreach (var item in ContentLoadManager.GetAssetsOfType<ItemDef>())
            {
                if (!item || !item.name.StartsWith("Grenade_", StringComparison.Ordinal)) continue;
                try { grenades.Add(item.Prefab.GetHandle()); }
                catch (Exception error) { Debug.LogWarning($"[Blast] Could not load {item.name}. {error.Message}"); }
            }
        }

        private void ReleaseEffects()
        {
            foreach (var grenade in grenades) grenade.Release();
            grenades.Clear();
            foreach (var effect in loading) if (effect) effect.ReleasePrefab();
            loading.Clear();
        }

        internal static uint Name(GameObject root)
        {
            string name = root.name;
            int copy = name.IndexOf("(Clone)", StringComparison.Ordinal);
            if (copy >= 0) name = name.Substring(0, copy);
            uint hash = 2166136261;
            foreach (char c in name.TrimEnd()) hash = unchecked((hash ^ c) * 16777619);
            return hash;
        }

        // A guest has the grenade or barrel too, so the explosion it leads to is loaded.
        private GameObject Prefab(uint name)
        {
            if (name == 0) return null;
            if (prefabs.TryGetValue(name, out var known) && known) return known;
            // One search notes every explosion that is loaded. One that nobody knows does not repeat it at each blast.
            if (Time.unscaledTime < searchAgain) return null;
            searchAgain = Time.unscaledTime + 20;
            foreach (var type in payloads)
                foreach (Component part in Resources.FindObjectsOfTypeAll(type))
                {
                    if (part.gameObject.scene.IsValid()) continue;
                    var root = part.transform.root.gameObject;
                    uint found = Name(root);
                    if (!prefabs.TryGetValue(found, out var before) || !before) prefabs[found] = root;
                }
            return prefabs.TryGetValue(name, out known) && known ? known : null;
        }

        private bool ShowNative(uint name, Vector3 origin)
        {
            var prefab = Prefab(name);
            if (!prefab) return false;
            float now = Time.unscaledTime;
            shown.RemoveAll(s => now - s.Time > .08f);
            // One explosion can report several effects.
            foreach (var s in shown) if (s.Prefab == name && (s.At - origin).sqrMagnitude < .01f) return true;
            shown.Add((name, origin, now));
            if (!workshop)
            {
                workshop = new GameObject("Co-op blasts");
                workshop.SetActive(false);
            }
            var sounds = new List<EventReference>();
            var copy = Harmless(prefab, origin, Quaternion.identity, sounds);
            foreach (var sound in sounds)
                Singleton<Audio>.I.PlaySound(sound, new SoundParams { Transform = copy.transform, OcclusionGroup = AudioOcclusionGroup.Far });
            // Frost on the floor below.
            if (prefab.GetComponentInChildren<CryoExplosion>(true) is { } cryo &&
                Field<GameObject>(cryo, "_groundVFX") is { } frost && frost && Physics.Raycast(origin + Vector3.up * .5f, Vector3.down, out var floor,
                    Field<float>(cryo, "_radius"), Field<LayerMask>(cryo, "_layermaskEnvironment"), QueryTriggerInteraction.Ignore))
                Harmless(frost, floor.point, Quaternion.LookRotation(Vector3.Cross(Vector3.right, floor.normal), floor.normal), null);
            Natives++;
            if (RemoteHitbox.ArmorTrial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "handover" or "things" || Reach > 65)
                Debug.Log($"[Blast] Native {prefab.name} sounds={sounds.Count} particles={copy.GetComponentsInChildren<ParticleSystem>().Length} " +
                    $"harmful={Array.Exists(payloads, t => copy.GetComponentInChildren(t, true))}");
            return true;
        }

        private static T Field<T>(object owner, string name) => (T)AccessTools.Field(owner.GetType(), name).GetValue(owner);

        private GameObject Harmless(GameObject prefab, Vector3 at, Quaternion rotation, List<EventReference> sounds)
        {
            var copy = Object.Instantiate(prefab, at, rotation, workshop.transform);
            foreach (var part in copy.GetComponentsInChildren<Component>(true))
            {
                if (part is Transform or ParticleSystem or ParticleSystemRenderer or Light or LightFlashTrigger or DestroyAfter ||
                    part.GetType().Name == "DestroySelf") continue;
                if (sounds != null && Array.IndexOf(payloads, part.GetType()) >= 0) Sounds(part, sounds);
                Object.DestroyImmediate(part);
            }
            copy.transform.SetParent(null, true);
            Object.Destroy(copy, 12);
            return copy;
        }

        private static void Sounds(Component part, List<EventReference> found)
        {
            foreach (string field in new[] { "sound", "_sounds", "_soundsExplosion" })
            {
                var info = AccessTools.Field(part.GetType(), field);
                if (info == null) continue;
                var value = info.GetValue(part);
                if (value is EventReference one && !one.IsNull) found.Add(one);
                else if (value is EventReference[] many) foreach (var each in many) if (!each.IsNull) found.Add(each);
            }
        }
    }
}
