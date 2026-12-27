using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    // The game gets its light probes from small scenes, one after the other, and compares every
    // probe with all before it. That is quick for a dozen scenes. A raid needs over a hundred
    // and spent 20 of its 39 seconds of loading there. In a raid they load side by side.
    internal static class LightPoints
    {
        private const int AtOnce = 16;
        private static FieldInfo place, light, dummy;

        internal static void Open(Harmony patch)
        {
            var type = typeof(GridLevelGenerator);
            var placement = type.GetNestedType("LightProbePlacement", BindingFlags.NonPublic) ?? throw new MissingMemberException("LightProbePlacement");
            place = AccessTools.Field(placement, "position");
            light = AccessTools.Field(placement, "data");
            dummy = AccessTools.Field(type, "lightProbeDummyScene");
            var method = AccessTools.Method(type, "CreateLightProbes");
            if (place == null || light == null || dummy == null || method == null) throw new MissingMemberException("CreateLightProbes");
            patch.Patch(method, prefix: new HarmonyMethod(typeof(LightPoints), nameof(Replace)));
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID") != "cost") return;
            foreach (var part in new[] { AccessTools.Method(type, "CreateHallChunks"), AccessTools.Method(type, "FixHallTransitions"), AccessTools.Method(type, "PopulateHallTiles"), AccessTools.Method(typeof(HallwayTileset), "LoadAssets") })
                if (part != null) patch.Patch(part, prefix: new HarmonyMethod(typeof(LightPoints), nameof(From)), postfix: new HarmonyMethod(typeof(LightPoints), nameof(To)));
        }

        private static void From(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void To(MethodBase __originalMethod, long __state) =>
            Debug.Log($"[Raid] Cost of {__originalMethod.Name}: {(Stopwatch.GetTimestamp() - __state) * 1000 / Stopwatch.Frequency} ms.");

        private static bool Replace(object __instance, object __0, CancellationToken __1, ref Awaitable __result)
        {
            var given = (Array)__0;
            if (!RaidMode.Active || given.Length == 0) return true;
            __result = Place((SceneDef)dummy.GetValue(__instance), given, __1);
            return false;
        }

        // The map is known: most of the scenes can load while the hallways and rooms are built. One comes with every
        // picture, so waiting for them afterwards takes as many pictures as there are scenes.
        private static readonly List<Awaitable> ahead = new List<Awaitable>();
        private static readonly HashSet<int> known = new HashSet<int>();

        internal static void Ahead(int scenes)
        {
            ahead.Clear();
            known.Clear();
            if (dummy == null) return;
            var level = UnityEngine.Object.FindFirstObjectByType<GridLevelGenerator>();
            if (!level || !(dummy.GetValue(level) is SceneDef scene) || !scene) return;
            for (int i = 0; i < SceneManager.sceneCount; i++) known.Add(SceneManager.GetSceneAt(i).handle);
            for (int i = 0; i < scenes; i++) ahead.Add(Load(scene));
        }

        private static async Awaitable Load(SceneDef scene)
        {
            var load = await FLSceneManager.GetSceneLoadOperationAsync(scene, new LoadSceneParameters { loadSceneMode = LoadSceneMode.Additive });
            load.allowSceneActivation = true;
            await Awaitable.FromAsyncOperation(load);
        }

        private static async Awaitable Place(SceneDef scene, Array given, CancellationToken cancel)
        {
            var clock = Stopwatch.StartNew();
            var points = new List<Vector3>();
            var lights = new List<SphericalHarmonicsL2>();
            // The first of several within 10 cm stays, as in the game.
            var cells = new Dictionary<Vector3Int, List<Vector3>>();
            foreach (var one in given)
            {
                var at = (Vector3)place.GetValue(one);
                var cell = Vector3Int.FloorToInt(at * 10);
                bool taken = false;
                for (int x = -1; x <= 1 && !taken; x++) for (int y = -1; y <= 1 && !taken; y++) for (int z = -1; z <= 1 && !taken; z++)
                    if (cells.TryGetValue(cell + new Vector3Int(x, y, z), out var others))
                        foreach (var other in others) if ((other - at).sqrMagnitude < .01f) { taken = true; break; }
                if (taken) continue;
                if (!cells.TryGetValue(cell, out var own)) cells[cell] = own = new List<Vector3>();
                own.Add(at);
                points.Add(at);
                lights.Add((SphericalHarmonicsL2)light.GetValue(one));
            }
            // Eight far corners, so everything lies between probes.
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var at in points) bounds.Encapsulate(at);
            var random = new System.Random(270369);
            float Any(float most) => ((float)random.NextDouble() * 2 - 1) * most;
            for (int i = 0; i < 8; i++)
            {
                var side = new Vector3((i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2) * 2 - 1);
                points.Add(bounds.center + Vector3.Scale(bounds.extents + Vector3.one * 100, side) + new Vector3(Any(10), Any(10), Any(10)));
                lights.Add(RenderSettings.ambientProbe);
            }
            long sorted = clock.ElapsedMilliseconds;

            int first = known.Count > 0 ? known.Count : SceneManager.sceneCount, each = 0, early = ahead.Count;
            if (known.Count == 0) for (int i = 0; i < first; i++) known.Add(SceneManager.GetSceneAt(i).handle);
            var index = new Dictionary<Vector3, int>();
            for (int done = 0; done < points.Count;)
            {
                cancel.ThrowIfCancellationRequested();
                // The first one tells how many probes a scene has.
                if (ahead.Count == 0)
                {
                    int wave = each == 0 ? 1 : Mathf.Min(AtOnce, (points.Count - done + each - 1) / each);
                    for (int i = 0; i < wave; i++) ahead.Add(Load(scene));
                }
                foreach (var load in ahead) await load;
                ahead.Clear();
                for (int s = 0; s < SceneManager.sceneCount; s++)
                {
                    if (!known.Add(SceneManager.GetSceneAt(s).handle)) continue;
                    var probes = LightProbes.GetInstantiatedLightProbesForScene(SceneManager.GetSceneAt(s));
                    var own = probes.GetPositionsSelf();
                    if (own.Length == 0) throw new InvalidOperationException("A light scene is empty.");
                    each = own.Length;
                    for (int i = 0; i < own.Length; i++)
                    {
                        // Spare ones go far below, each to its own place.
                        own[i] = done < points.Count ? points[done] + new Vector3(Any(.005f), Any(.005f), Any(.005f)) : Vector3.down * (1000 + done - points.Count);
                        if (done < points.Count) index[own[i]] = done;
                        done++;
                    }
                    probes.SetPositionsSelf(own, true);
                }
            }
            known.Clear();
            long loaded = clock.ElapsedMilliseconds;
            LightProbes.Tetrahedralize();
            var all = LightmapSettings.lightProbes;
            var baked = all.bakedProbes;
            var where = all.positions;
            int lit = 0;
            for (int i = 0; i < baked.Length; i++)
                if (index.TryGetValue(where[i], out int point)) { baked[i] = lights[point]; lit++; }
            all.bakedProbes = baked;
            Debug.Log($"[Raid] Light points: {given.Length} given, {points.Count} used, {lit} lit, {SceneManager.sceneCount - first} scenes, {early} ahead. Sorted {sorted} ms, loaded {loaded - sorted} ms, joined {clock.ElapsedMilliseconds - loaded} ms.");
            if (lit != points.Count) Debug.LogWarning("[Raid] Some light points have no light.");
        }
    }
}
