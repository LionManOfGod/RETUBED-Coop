using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Maps of other mods. The enemies that TubeKit places belong to the host. Whatever breaks on Nuketown breaks for
    // everybody: each player tells how much damage they did to it, and everybody adds up the same.
    internal static class MapMods
    {
        internal const int DamageChannel = 1;
        private const int MostTold = PoseSession.WordMost / 8;
        private const float Apart = 10, Broke = 1e6f;
        private static readonly Harmony hooks = new Harmony("lionmanofgod.coop.mapmods");
        private static PoseSession session;
        private static bool guest, patched;
        private static Dictionary<ulong, RemoteTarget> targets;

        private static Type breakable;
        private static FieldInfo due, position;
        private static MethodInfo hurt;
        private static PropertyInfo broken;
        private static readonly Dictionary<Component, uint> keys = new Dictionary<Component, uint>();
        private static readonly Dictionary<uint, Component> things = new Dictionary<uint, Component>();
        private static readonly Dictionary<uint, float> mine = new Dictionary<uint, float>();
        private static readonly List<uint> latest = new List<uint>();
        private static readonly Dictionary<ulong, (byte[] Word, Dictionary<uint, float> Sums)> theirs = new Dictionary<ulong, (byte[], Dictionary<uint, float>)>();
        private static bool applying, changed;
        private static float nextWord;

        // For trials.
        internal static int Kept, Applied;
        internal static int Things => things.Count;
        internal static IEnumerable<KeyValuePair<uint, Component>> TrialThings => things.Where(t => t.Value);
        internal static bool TrialBroken(uint key) => things.TryGetValue(key, out var thing) && (!thing || (Friendly45.Has(thing) ? Friendly45.Broken(thing) : (bool)broken.GetValue(thing)));
        internal static void TrialHurt(uint key, float damage)
        {
            if (Friendly45.Has(things[key])) Friendly45.Break(things[key], Broke);
            else hurt.Invoke(things[key], new object[] { damage });
        }

        internal static bool Range => session != null && session.Sandbox && !session.Returning;
        internal static Assembly Mod(string name) => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == name);

        // Before a range loads, so the level is not built without this.
        internal static void Arrive(PoseSession room, bool asGuest)
        {
            Leave();
            session = room;
            guest = asGuest;
            Patch();
            SharedMatch.Arrive(room, asGuest);
        }

        internal static void Begin(Dictionary<ulong, RemoteTarget> players)
        {
            targets = players;
            SharedMatch.Begin(players);
        }

        internal static void Leave()
        {
            session = null;
            targets = null;
            keys.Clear();
            things.Clear();
            mine.Clear();
            latest.Clear();
            theirs.Clear();
            Friendly45.Leave();
            changed = false;
            Kept = Applied = 0;
            SharedMatch.Leave();
        }

        private static void Patch()
        {
            if (patched) return;
            patched = true;
            // A newer version of these mods may look different. Then the range works as it did without this.
            try
            {
                if (Mod("TubeKit")?.GetType("TubeKit.Backend.EnemyRun") is { } run)
                {
                    var group = run.GetNestedType("Group", BindingFlags.NonPublic | BindingFlags.Public);
                    due = AccessTools.Field(group, "Due");
                    position = AccessTools.Field(group, "Position");
                    hooks.Patch(AccessTools.Method(run, "SpawnOne"), prefix: new HarmonyMethod(typeof(MapMods), nameof(BeforeSpawn)));
                }
            }
            catch (Exception error) { Debug.LogWarning("[Mods] TubeKit's enemies are not shared: " + error.Message); }
            try
            {
                if (Mod("Nuketown") is { } nuketown)
                {
                    var type = nuketown.GetType("Gratta.NuketownFeatures.NuketownBreakable", true);
                    hurt = AccessTools.Method(type, "Hurt");
                    broken = AccessTools.Property(type, "Broken");
                    hooks.Patch(hurt, prefix: new HarmonyMethod(typeof(MapMods), nameof(BeforeHurt)), postfix: new HarmonyMethod(typeof(MapMods), nameof(AfterHurt)));
                    hooks.Patch(AccessTools.Method(type, "OnHit"), prefix: new HarmonyMethod(typeof(MapMods), nameof(BeforeHit)));
                    hooks.Patch(AccessTools.Method(nuketown.GetType("Gratta.NuketownFeatures.NuketownPlugin", true), "OnLevelBuilt"), postfix: new HarmonyMethod(typeof(MapMods), nameof(Built)));
                    breakable = type;
                }
            }
            catch (Exception error) { Debug.LogWarning("[Mods] What breaks on Nuketown is not shared: " + error.Message); }
            try { Friendly45.Patch(hooks); }
            catch (Exception error) { Friendly45.Off(); Debug.LogWarning("[Mods] What breaks on the Friendly 45 Range is not shared: " + error.Message); }
        }

        // The host's enemies are shown in every game. Nobody meets a new one right in front of them.
        private static bool BeforeSpawn(object __0)
        {
            if (!Range) return true;
            if (guest) { Kept++; return false; }
            var at = (Vector3)position.GetValue(__0);
            foreach (var track in session.Tracks.Values)
            {
                var head = track.Latest.Head;
                if (!head.IsValid || (new Vector3(head.X, head.Y, head.Z) - at).sqrMagnitude > Apart * Apart) continue;
                ((List<float>)due.GetValue(__0)).Add(Time.time + 1);
                return false;
            }
            return true;
        }

        // The same names in every game. Those that share one are told apart by their place in the level.
        private static void Built()
        {
            if (!Range || breakable == null) return;
            keys.Clear();
            things.Clear();
            var found = UnityEngine.Object.FindObjectsByType(breakable, FindObjectsInactive.Include, FindObjectsSortMode.None).Cast<Component>()
                .Select(c => (Thing: c, Path: Path(c.transform))).OrderBy(c => c.Path, StringComparer.Ordinal);
            Number(found.Select(f => f.Thing), "Nuketown");
        }

        private static void Number(IEnumerable<Component> found, string place)
        {
            foreach (var thing in found)
            {
                uint key = 2166136261;
                foreach (char c in thing.name) key = unchecked((key ^ c) * 16777619);
                while (things.ContainsKey(key)) key = unchecked(key * 16777619 + 1);
                things.Add(key, thing);
                keys.Add(thing, key);
            }
            Debug.Log($"[Mods] {things.Count} things on {place} break for everybody.");
        }

        private static string Path(Transform at)
        {
            string path = "";
            for (; at; at = at.parent) path = at.GetSiblingIndex().ToString("D6") + "/" + path;
            return path;
        }

        // A guest's bullet also flies in the host's game. The guest's own game already counted it.
        private static bool BeforeHit(HitSummary __0)
        {
            if (!Range || guest || targets == null) return true;
            var source = __0.Source.Source;
            return source.weaponName.Length == 0 || !targets.Values.Any(t => t.Id == source.entity);
        }

        private static void BeforeHurt(Component __instance, float damage, ref bool __state)
        {
            __state = Range && !applying && damage > 0 && keys.ContainsKey(__instance) && !(bool)broken.GetValue(__instance);
        }

        private static void AfterHurt(Component __instance, float damage, bool __state)
        {
            if (!__state) return;
            uint key = keys[__instance];
            mine.TryGetValue(key, out float sum);
            // Broken here is broken everywhere, whatever the others set for its strength.
            Say(key, (bool)broken.GetValue(__instance) ? Broke : sum + damage);
        }

        private static void Say(uint key, float sum)
        {
            mine[key] = sum;
            latest.Remove(key);
            latest.Insert(0, key);
            changed = true;
        }

        internal static void Update()
        {
            if (!Range || !session.Playing) return;
            SharedMatch.Update();
            if (things.Count == 0) Friendly45.Look();
            if (things.Count == 0) return;
            if (changed && Time.unscaledTime >= nextWord)
            {
                changed = false;
                nextWord = Time.unscaledTime + .05f;
                int count = Math.Min(latest.Count, MostTold);
                var data = new byte[count * 8];
                for (int i = 0; i < count; i++)
                {
                    BitConverter.GetBytes(latest[i]).CopyTo(data, i * 8);
                    BitConverter.GetBytes(mine[latest[i]]).CopyTo(data, i * 8 + 4);
                }
                session.SetWord(DamageChannel, data);
            }
            foreach (ulong player in session.Tracks.Keys)
            {
                var word = session.WordOf(player, DamageChannel);
                if (word == null) continue;
                if (!theirs.TryGetValue(player, out var last)) last = (null, new Dictionary<uint, float>());
                if (ReferenceEquals(last.Word, word)) continue;
                theirs[player] = (word, last.Sums);
                for (int at = 0; at + 8 <= word.Length; at += 8) Take(last.Sums, BitConverter.ToUInt32(word, at), BitConverter.ToSingle(word, at + 4));
            }
        }

        private static void Take(Dictionary<uint, float> sums, uint key, float sum)
        {
            sums.TryGetValue(key, out float before);
            if (!(sum > before) || float.IsInfinity(sum)) return;
            sums[key] = sum;
            if (!things.TryGetValue(key, out var thing) || !thing) return;
            applying = true;
            try
            {
                if (Friendly45.Has(thing)) Friendly45.Break(thing, sum);
                else hurt.Invoke(thing, new object[] { sum - before });
                Applied++;
            }
            finally { applying = false; }
        }

        // F45-Redux: its pots, standees and cans have a strength that every PC rolls for itself. So only what broke is told.
        private static class Friendly45
        {
            private const float Burst = 2;
            private static Type shatter, can;
            private static MethodInfo smash, explode, rupture;
            private static FieldInfo current, ready, pots, cans, smashed, exploded, ruptured;
            private static float next;

            internal static void Off() => shatter = null;
            internal static void Leave() => next = 0;
            internal static bool Has(Component thing) => shatter != null && thing && (shatter.IsInstanceOfType(thing) || can.IsInstanceOfType(thing));
            internal static bool Broken(Component thing) => (bool)(shatter.IsInstanceOfType(thing) ? smashed : exploded).GetValue(thing);

            internal static void Patch(Harmony hooks)
            {
                var all = Mod("F45Redux")?.GetTypes();
                if (all == null) return;
                Type Named(string name) => all.First(t => t.Name == name);
                var builder = Named("LevelBuilder");
                T Need<T>(T found, string what) where T : class => found ?? throw new MissingMemberException(what);
                can = Named("F45SodaCan");
                var pot = Named("F45Shatter");
                current = Need(AccessTools.Field(builder, "Current"), "Current");
                ready = Need(AccessTools.Field(builder, "Built"), "Built");
                pots = Need(AccessTools.Field(builder, "Shatters"), "Shatters");
                cans = Need(AccessTools.Field(builder, "SodaCans"), "SodaCans");
                smash = Need(AccessTools.Method(pot, "Shatter"), "Shatter");
                smashed = Need(AccessTools.Field(pot, "Shattered"), "Shattered");
                explode = Need(AccessTools.Method(can, "Explode"), "Explode");
                rupture = Need(AccessTools.Method(can, "Rupture"), "Rupture");
                exploded = Need(AccessTools.Field(can, "sploded"), "sploded");
                ruptured = Need(AccessTools.Field(can, "ruptured"), "ruptured");
                hooks.Patch(smash, postfix: new HarmonyMethod(typeof(Friendly45), nameof(Gone)));
                hooks.Patch(explode, prefix: new HarmonyMethod(typeof(Friendly45), nameof(Gone)));
                hooks.Patch(rupture, prefix: new HarmonyMethod(typeof(Friendly45), nameof(Torn)));
                hooks.Patch(Need(AccessTools.Method(Named("VaultItems"), "Spawn"), "VaultItems"), prefix: new HarmonyMethod(typeof(Friendly45), nameof(LayOut)));
                shatter = pot;
            }

            // The guns on the tables come from the host. A second set would be the guest's alone.
            private static bool LayOut() => !(Range && guest);

            // The range is put together after its scene has loaded.
            internal static void Look()
            {
                if (shatter == null || Time.unscaledTime < next) return;
                next = Time.unscaledTime + .5f;
                var level = current.GetValue(null) as Component;
                if (!level || !(bool)ready.GetValue(level)) return;
                Number(((IEnumerable)pots.GetValue(level)).Cast<Component>().Concat(((IEnumerable)cans.GetValue(level)).Cast<Component>()).Where(c => c), "the Friendly 45 Range");
            }

            private static void Gone(Component __instance) => Tell(__instance, Broke);
            private static void Torn(Component __instance) => Tell(__instance, Burst);
            private static void Tell(Component thing, float how)
            {
                if (Range && !applying && keys.TryGetValue(thing, out uint key) && !(mine.TryGetValue(key, out float said) && said >= how)) Say(key, how);
            }

            internal static void Break(Component thing, float how)
            {
                var at = thing.transform.position;
                if (shatter.IsInstanceOfType(thing)) { if (how >= Broke) smash.Invoke(thing, new object[] { at, Vector3.up, .3f }); return; }
                if ((bool)exploded.GetValue(thing)) return;
                if (how >= Broke) { exploded.SetValue(thing, true); explode.Invoke(thing, null); }
                else if (!(bool)ruptured.GetValue(thing)) { ruptured.SetValue(thing, true); rupture.Invoke(thing, new object[] { Vector3.up, at, Vector3.up }); }
            }
        }
    }
}
