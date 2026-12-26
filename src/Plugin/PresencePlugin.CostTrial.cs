using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.LowLevel;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Says where a raid's frames go: with parts of the level off, by step of Unity's
        // loop, and by script.
        private int costStep;
        private long costAt;
        private readonly List<float> costFrames = new List<float>();
        private readonly List<GameObject> costOff = new List<GameObject>();
        private int costMask;
        private static readonly Dictionary<string, long> loopTicks = new Dictionary<string, long>();
        private static readonly Dictionary<MethodBase, long> scriptTicks = new Dictionary<MethodBase, long>();
        private static readonly Dictionary<MethodBase, long> scriptPeaks = new Dictionary<MethodBase, long>();
        private static long loopFrom;
        private static readonly string[] CostNames = { "settle", "all", "no enemies", "no enemies or loose things", "nothing drawn", "loop", "scripts", "the mod" };

        private static void ScriptFrom(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void ScriptTo(MethodBase __originalMethod, long __state)
        {
            scriptTicks.TryGetValue(__originalMethod, out long before);
            long took = Stopwatch.GetTimestamp() - __state;
            scriptTicks[__originalMethod] = before + took;
            scriptPeaks.TryGetValue(__originalMethod, out long most);
            if (took > most) scriptPeaks[__originalMethod] = took;
        }

        private static void TimeLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                var stage = loop.subSystemList[i];
                if (stage.subSystemList == null) continue;
                var list = new List<PlayerLoopSystem>();
                foreach (var step in stage.subSystemList)
                {
                    string name = stage.type?.Name + "." + step.type?.Name;
                    list.Add(new PlayerLoopSystem { type = typeof(PresencePlugin), updateDelegate = () => loopFrom = Stopwatch.GetTimestamp() });
                    list.Add(step);
                    list.Add(new PlayerLoopSystem { type = typeof(PresencePlugin), updateDelegate = () =>
                    {
                        loopTicks.TryGetValue(name, out long before);
                        loopTicks[name] = before + Stopwatch.GetTimestamp() - loopFrom;
                    } });
                }
                stage.subSystemList = list.ToArray();
                loop.subSystemList[i] = stage;
            }
            PlayerLoop.SetPlayerLoop(loop);
        }

        private static void TimeScripts()
        {
            var patch = new Harmony("lionmanofgod.coop.cost");
            var from = new HarmonyMethod(typeof(PresencePlugin), nameof(ScriptFrom)) { priority = Priority.First };
            var to = new HarmonyMethod(typeof(PresencePlugin), nameof(ScriptTo)) { priority = Priority.Last };
            int count = 0;
            foreach (var type in AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && !a.GetName().Name.StartsWith("Unity") && !a.GetName().Name.StartsWith("System"))
                .SelectMany(AccessTools.GetTypesFromAssembly).Where(t => t != null && !t.IsAbstract && !t.ContainsGenericParameters && typeof(MonoBehaviour).IsAssignableFrom(t)))
                foreach (string name in new[] { "Update", "FixedUpdate", "LateUpdate" })
                {
                    var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (method == null) continue;
                    try { patch.Patch(method, prefix: from, postfix: to); count++; } catch (Exception) { }
                }
            Debug.Log($"[Raid] Times {count} scripts.");
        }

        // Everything in this mod that is long enough to matter.
        private static readonly HashSet<string> FewNames = new HashSet<string> { "UpdateFrame", "LateUpdate", "Update", "FixedUpdate", "Pump", "Take", "Render", "Apply", "Show", "ShowOwnBody", "Wound", "WoundOwn", "Spray", "ShowWounds", "Tick", "SyncHealth", "Fit", "Draw", "Build", "CreateBody", "ChangeWeapon", "UpdateOutfit", "Note" };
        private static void TimeOwn(bool few = false)
        {
            var patch = new Harmony("lionmanofgod.coop.cost");
            var from = new HarmonyMethod(typeof(PresencePlugin), nameof(ScriptFrom)) { priority = Priority.First };
            var to = new HarmonyMethod(typeof(PresencePlugin), nameof(ScriptTo)) { priority = Priority.Last };
            int count = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(PresencePlugin).Assembly).Where(t => t != null && !t.ContainsGenericParameters && !t.IsInterface))
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (few && !FewNames.Contains(method.Name) && !(raidTrial == "sight" && type == typeof(PresencePlugin))) continue;
                    if (method.IsAbstract || method.ContainsGenericParameters || method.Name.StartsWith("Script") || (method.GetMethodBody()?.GetILAsByteArray().Length ?? 0) < 120) continue;
                    try { patch.Patch(method, prefix: from, postfix: to); count++; } catch (Exception) { }
                }
            Debug.Log($"[Raid] Times {count} parts of the mod.");
        }

        private static string Costs<T>(Dictionary<T, long> ticks, int frames, Func<T, string> name) => string.Join(", ", ticks.OrderByDescending(p => p.Value).Take(40)
            .Select(p => $"{name(p.Key)} {p.Value * 1000.0 / Stopwatch.Frequency / frames:F2}"));

        // The joining player: its frames as they are, then what this mod takes of them.
        private long guestCost;
        private double modBefore;
        private int sweptBefore;
        private void MeasureGuest(long now)
        {
            if (guestCost == 0) { guestCost = now; return; }
            long at = now - guestCost;
            if (at > 160000) { FinishAloneTrial(); return; }
            if (costStep == 0 && at > 8000 || costStep == 2 && at > 77000) { costStep++; costFrames.Clear(); scriptTicks.Clear(); scriptPeaks.Clear(); costFrame = Time.frameCount; return; }
            if (Time.unscaledDeltaTime > .032f && costStep != 3) Debug.Log($"[Raid] Long frame before the jumps, at {at / 1000f:F1} s: {Time.unscaledDeltaTime * 1000:F0} ms.");
            if (costStep == 1 || costStep == 3) costFrames.Add(Time.unscaledDeltaTime * 1000);
            if (costStep == 3)
            {
                StandNearOne(now);
                double own = scriptTicks.Where(p => p.Key.DeclaringType == typeof(PresencePlugin) && (p.Key.Name == "UpdateFrame" || p.Key.Name == "LateUpdate")).Sum(p => p.Value) * 1000.0 / Stopwatch.Frequency;
                int swept = GC.CollectionCount(0);
                if (Time.unscaledDeltaTime > .032f) Debug.Log($"[Raid] Long frame at {at / 1000f:F1} s: {Time.unscaledDeltaTime * 1000:F0} ms, the mod {own - modBefore:F0} ms, memory swept {swept - sweptBefore} times, {(now + 3500 - sightAt) / 1000f:F2} s after a jump.");
                modBefore = own;
                sweptBefore = swept;
            }
            if (!(costStep == 1 && at > 28000 || costStep == 3 && at > 92000)) return;
            var sorted = costFrames.OrderBy(f => f).ToArray();
            Debug.Log($"[Raid] Cost, guest {(costStep == 1 ? "all" : "the mod")}: median {sorted[sorted.Length / 2]:F1} ms, slow {sorted[sorted.Length * 95 / 100]:F1} ms, worst {string.Join(" ", sorted.Skip(sorted.Length - 8).Select(f => f.ToString("F0")))} ms, {sorted.Length} frames, {session.Enemies.Count} enemies known.");
            if (costStep == 3)
            {
                Debug.Log("[Raid] Cost of the mod, guest, ms: " + Costs(scriptTicks, Time.frameCount - costFrame, m => m.DeclaringType.Name + "." + m.Name));
                Debug.Log("[Raid] Cost of the mod at most, guest, ms: " + Costs(scriptPeaks, 1, m => m.DeclaringType.Name + "." + m.Name));
            }
            costStep++;
            if (costStep == 2) TimeOwn(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_QUIET") == "1");
        }

        private void UpdateCostTrial(long now)
        {
            if (guest) { MeasureGuest(now); return; }
            // Timing the host stops it for a while, and that shows on the guest.
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_QUIET") == "1")
            {
                if (costAt == 0) costAt = now + 175000;
                if (local.Health < local.Maximum * .8f) local.Heal(local.Maximum);
                foreach (var other in targets.Values) if (other.Active && other.Member.Phase == Life.Standing && other.Health < other.Member.Maximum * .8f) other.Member.Heal(other.Member.Maximum);
                if (now > costAt) { RaidPass("measured the frames"); FinishAloneTrial(); }
                return;
            }
            if (costAt == 0)
            {
                costAt = now + 25000;
                // How far the game's own enemies are heard, to compare the recorded voices with.
                foreach (var id in Footlong.Content.ContentLoadManager.GetAssetsOfType<SosigVoiceLine>().Where(l => l && !l.eventRef.IsNull).Select(l => l.eventRef.Guid).Distinct().Take(6))
                {
                    var sound = FMODUnity.RuntimeManager.GetEventDescription(id);
                    sound.getMinMaxDistance(out float near, out float far);
                    sound.getPath(out string path);
                    Debug.Log($"[Raid] Cost trial: the game's voice {path} is heard from {near} to {far} m.");
                }
                return;
            }
            // The first call of everything after a change is slow by itself.
            if (costStep == 7 && costSettled == 0) costSettled = now + 12000;
            if (costStep == 7 && costSettled > 0 && now > costSettled) { costSettled = -1; scriptTicks.Clear(); scriptPeaks.Clear(); costFrame = Time.frameCount; costAt = now + 15000; }
            // The first moments after a change do not count.
            if (now > costAt - (costStep == 7 ? 14000 : 5000)) costFrames.Add(Time.unscaledDeltaTime * 1000);
            if (now < costAt) return;
            var sorted = costFrames.OrderBy(f => f).ToArray();
            var sosigs = Singleton<AIManager>.I.sosigs;
            Debug.Log($"[Raid] Cost, {CostNames[costStep]}: median {sorted[sorted.Length / 2]:F1} ms, slow {sorted[sorted.Length * 95 / 100]:F1} ms, worst {string.Join(" ", sorted.Skip(sorted.Length - 8).Select(f => f.ToString("F0")))} ms, {sorted.Length} frames. " +
                $"{sosigs.Count(s => s && s.isActiveAndEnabled)} of {sosigs.Count} enemies awake, {campaign.Raid.Sleeping} asleep. {BotVoice.Said} lines said, {GameSound.Given} through the game.");
            if (costStep == 5) Debug.Log("[Raid] Cost by step, ms: " + Costs(loopTicks, Time.frameCount - costFrame, n => n));
            if (costStep == 6) Debug.Log("[Raid] Cost by script, ms: " + Costs(scriptTicks, Time.frameCount - costFrame, m => m.DeclaringType.Name + "." + m.Name));
            if (costStep == 7)
            {
                Debug.Log("[Raid] Cost of the mod, ms: " + Costs(scriptTicks, Time.frameCount - costFrame, m => m.DeclaringType.Name + "." + m.Name));
                Debug.Log("[Raid] Cost of the mod at most, ms: " + Costs(scriptPeaks, 1, m => m.DeclaringType.Name + "." + m.Name));
            }
            costStep++;
            costFrames.Clear();
            costAt = now + 8000;
            void Off(IEnumerable<GameObject> things) { foreach (var thing in things.Distinct()) if (thing && thing.activeInHierarchy) { thing.SetActive(false); costOff.Add(thing); } }
            var view = Camera.main;
            if (costStep == 2) Off(sosigs.Where(s => s).Select(s => s.gameObject).ToArray());
            if (costStep == 3) Off(FindObjectsByType<Storable>(FindObjectsSortMode.None).Where(s => !s.IsInStorage && (s.transform.position - player.Head.position).magnitude > 3).Select(s => s.gameObject));
            if (costStep == 4)
            {
                foreach (var thing in costOff) if (thing) thing.SetActive(true);
                if (view) { costMask = view.cullingMask; view.cullingMask = 0; }
            }
            if (costStep == 5) { if (view) view.cullingMask = costMask; TimeLoop(); loopTicks.Clear(); costFrame = Time.frameCount; }
            if (costStep == 6) { TimeScripts(); scriptTicks.Clear(); costFrame = Time.frameCount; }
            if (costStep == 7) { TimeOwn(); costFrame = Time.frameCount; costAt = now + 32000; costSettled = 0; }
            if (costStep == 8) { RaidPass("measured the frames"); FinishAloneTrial(); }
        }
        private int costFrame;
        private long costSettled;
    }
}
