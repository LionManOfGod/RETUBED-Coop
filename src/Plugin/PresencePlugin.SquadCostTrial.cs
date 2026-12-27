using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // What the bot squads cost: the same raid with them as they are, without them, and with all of them awake,
        // then a fight at the same place with and without them. The host's pictures are not held back for this.
        private static readonly string[] squadStates = { "as played", "no squads", "all awake", "all awake, guns hidden", "all awake, nothing drawn", "all awake, plans off", "all awake, brains off", "all awake", "in a fight", "no squads, loop", "all awake, loop", "all awake, timed", "in a fight, timed" };
        private int squadState = -1;
        private long squadAt;
        private readonly List<float> squadFrames = new List<float>();
        private static readonly Dictionary<string, (long All, long Most, long Now, int Calls)> squadTicks = new Dictionary<string, (long, long, long, int)>();
        private static readonly Dictionary<MethodBase, string> squadNames = new Dictionary<MethodBase, string>();

        private readonly List<Renderer> squadHidden = new List<Renderer>();
        private static bool NoDeath(SosigBody __instance) => RaidBots.Of(__instance.GetComponentInParent<Sosig>()) == null;
        private static void SquadFrom(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void SquadTo(object __instance, MethodBase __originalMethod, long __state)
        {
            long took = Stopwatch.GetTimestamp() - __state;
            var body = __instance is Sosig own ? own : __instance is SosigBrain || __instance is SosigBody || __instance is SosigLocomotor || __instance is SosigHands ? ((Component)__instance).GetComponentInParent<Sosig>() : null;
            string name = squadNames[__originalMethod] + (body ? RaidBots.Of(body) != null ? " (squads)" : " (others)" : "");
            squadTicks.TryGetValue(name, out var before);
            squadTicks[name] = (before.All + took, System.Math.Max(before.Most, took), before.Now + took, before.Calls + 1);
        }

        // Who asks for a place where nobody can walk.
        private static readonly Dictionary<string, int> strays = new Dictionary<string, int>();
        private static void Stray(SosigLocomotor __instance, Vector3 newDestination)
        {
            if (NavMesh.SamplePosition(newDestination, out _, 2, -1)) return;
            var body = __instance.GetComponentInParent<Sosig>();
            var caller = new StackTrace().GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType != null && (m.DeclaringType.Name.StartsWith("SosigBehavior") || m.DeclaringType.Assembly == typeof(PresencePlugin).Assembly && m.Name != nameof(Stray)));
            string who = (RaidBots.Of(body) != null ? "squads " : "others ") + (caller == null ? "?" : caller.DeclaringType.Name + "." + caller.Name);
            strays.TryGetValue(who, out int n);
            strays[who] = n + 1;
            if (n < 4 || n % 50 == 0) UnityEngine.Debug.Log($"[Stray] {who} {n + 1}: {body?.name} at {__instance.transform.position} to {newDestination}, {Vector3.Distance(__instance.transform.position, newDestination):F1} m, own floor {NavMesh.SamplePosition(__instance.transform.position, out _, 2, -1)}, mended {Mercy.Mended}");
        }

        private static void TimeSquads()
        {
            var patch = new Harmony("lionmanofgod.coop.squadcost");
            patch.Patch(AccessTools.Method(typeof(SosigLocomotor), "MoveTo"), prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(Stray)) { priority = Priority.Last });
            var from = new HarmonyMethod(typeof(PresencePlugin), nameof(SquadFrom)) { priority = Priority.First };
            var to = new HarmonyMethod(typeof(PresencePlugin), nameof(SquadTo)) { priority = Priority.Last };
            void Time(Type type, params string[] names)
            {
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (names.Length > 0 ? !names.Contains(method.Name) : (method.GetMethodBody()?.GetILAsByteArray().Length ?? 0) < 60) continue;
                    if (method.IsAbstract || method.ContainsGenericParameters) continue;
                    try { squadNames[method] = type.Name + "." + method.Name; patch.Patch(method, prefix: from, postfix: to); } catch (Exception) { }
                }
            }
            Time(typeof(Sosig), "OnUpdate", "OnFixedUpdate");
            Time(typeof(SosigBrain), "OnUpdate", "OnThink", "Speak");
            Time(typeof(SosigBody), "OnUpdate", "OnFixedUpdate");
            Time(typeof(SosigLocomotor), "OnUpdate");
            Time(typeof(SosigHands), "OnUpdate", "OnFixedUpdate");
            Time(typeof(SosigGun), "TryToFire", "FireOneShot", "Fire");
            foreach (var type in new[] { typeof(RaidBots), typeof(TimmyBehavior), typeof(BotVoice), typeof(GameSound), typeof(DoorFire), typeof(GrenadeSense), typeof(EnemyRest), typeof(RaidMode), typeof(EnemyReplication), typeof(SoundRelay), typeof(TwinGuns), typeof(BotGear) }) Time(type);
            Time(typeof(GuideVoice), "Clip");
            Time(typeof(PresencePlugin), "UpdateFrame");
            Debug.Log($"[Raid] Times {squadNames.Count} methods.");
        }

        private void UpdateSquadCost(long now, RaidMode raid)
        {
            if (guest)
            {
                if (local.Health < local.Maximum * .6f) local.Heal(local.Maximum);
                if (squadAt == 0) squadAt = now + 345000;
                if (now > squadAt) FinishAloneTrial();
                return;
            }
            if (local.Health < local.Maximum * .8f) local.Heal(local.Maximum);
            foreach (var other in targets.Values) if (other.Active && other.Member.Phase == Life.Standing && other.Health < other.Member.Maximum * .8f) other.Member.Heal(other.Member.Maximum);
            if (!raid.BotsReady || raid.Bots.Count < raid.SquadsHere) return;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            if (squadAt == 0) { squadAt = now + 12000; return; }
            float took = Time.unscaledDeltaTime * 1000;
            if (squadState >= 0 && now > squadAt - 14000) squadFrames.Add(took);
            if (squadTicks.Count > 0)
            {
                if (took > 25 && squadState >= 11) Debug.Log($"[Raid] Slow picture, {took:F0} ms: " + string.Join(", ", squadTicks.OrderByDescending(p => p.Value.Now).Take(6).Select(p => $"{p.Key} {p.Value.Now * 1000.0 / Stopwatch.Frequency:F1}")));
                foreach (string key in squadTicks.Keys.ToArray()) { var one = squadTicks[key]; squadTicks[key] = (one.All, one.Most, 0, one.Calls); }
            }
            if (now < squadAt) return;
            if (squadState >= 0 && squadFrames.Count > 0)
            {
                var sorted = squadFrames.OrderBy(f => f).ToArray();
                var bodies = raid.Bots.SelectMany(b => b.Members).ToArray();
                Debug.Log($"[Stray] Mended {Mercy.Mended}, left {strays.Values.Sum()}");
                Debug.Log($"[Raid] Squad cost, {squadStates[squadState]}: median {sorted[sorted.Length / 2]:F2} ms, mean {sorted.Average():F2}, slow {sorted[sorted.Length * 95 / 100]:F1}, slowest {string.Join(" ", sorted.Skip(sorted.Length - 6).Select(f => f.ToString("F0")))} ms, {sorted.Length} pictures, " +
                    $"{bodies.Count(b => b.Alive && b.Body.isActiveAndEnabled)} of {bodies.Length} bots awake, {Singleton<AIManager>.I.sosigs.Count(s => s && s.isActiveAndEnabled)} enemies awake, {BotVoice.Said} lines said.");
                if (squadStates[squadState].EndsWith("loop")) Debug.Log("[Raid] Squad cost by step, ms: " + Costs(loopTicks, sorted.Length, n => n));
                if (squadState >= 11)
                    Debug.Log("[Raid] Squad cost by part, ms per picture (longest once, calls): " + string.Join(", ", squadTicks.OrderByDescending(p => p.Value.All).Take(45).Select(p => $"{p.Key} {p.Value.All * 1000.0 / Stopwatch.Frequency / sorted.Length:F3} ({p.Value.Most * 1000.0 / Stopwatch.Frequency:F1}, {p.Value.Calls})")));
            }
            squadFrames.Clear();
            squadState++;
            squadAt = now + 20000;
            if (squadState == squadStates.Length) { Debug.Log("[Raid] Volumes of the voices: " + string.Join(", ", GameSound.Volumes.Select(v => $"{v.Key} {v.Value}"))); RaidPass("measured the frames"); FinishAloneTrial(); return; }
            string state = squadStates[squadState];
            RaidMode.TrialAwake = state.Contains("no squads") ? -1 : state.StartsWith("as played") ? 0 : 1;
            if (state == "in a fight" || state == "in a fight, timed")
            {
                // Everybody who is left comes to where the host is.
                var here = player.Head.position;
                int i = 0;
                foreach (var bot in raid.Bots.SelectMany(b => b.Members).Where(b => b.Alive))
                {
                    if (!bot.Body.gameObject.activeSelf) EnemyRest.Wake(bot.Body.gameObject);
                    for (int t = 0; t < 40; t++, i++)
                        if (NavMesh.SamplePosition(here + Quaternion.Euler(0, i * 47, 0) * Vector3.forward * (5 + i % 7) + Vector3.down * 1.5f, out var floor, 1.5f, NavMesh.AllAreas)) { bot.Body.brain.Locomotor.nav.enabled = true; bot.Body.brain.Locomotor.nav.Warp(floor.position); i++; break; }
                }
            }
            if (state == "all awake, timed") TimeSquads();
            if (state == "no squads, loop") TimeLoop();
            foreach (var part in squadHidden) if (part) part.enabled = true;
            squadHidden.Clear();
            var bots = raid.Bots.SelectMany(b => b.Members).Where(b => b.Alive).ToArray();
            if (state.EndsWith("hidden") || state.EndsWith("drawn"))
                foreach (var part in bots.SelectMany(b => (b.Figure != null && b.Figure.Root ? b.Figure.Root.GetComponentsInChildren<Renderer>(true) : new Renderer[0])
                    .Concat(state.EndsWith("drawn") ? b.Body.GetComponentsInChildren<Renderer>(true) : new Renderer[0])))
                    if (part.enabled) { part.enabled = false; squadHidden.Add(part); }
            RaidMode.TrialPlans = !state.EndsWith("plans off");
            foreach (var bot in bots) bot.Body.brain.enabled = !state.EndsWith("brains off");
            if (squadState == 0)
            {
                new Harmony("lionmanofgod.coop.squadcost").Patch(AccessTools.Method(typeof(SosigBody), nameof(SosigBody.Die)), prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(NoDeath)));
                foreach (var bot in raid.Bots.Select(b => b.Members[0]).Concat(new RaidBots.Bot[0]))
                    Debug.Log($"[Raid] {bot.Name} is made of {bot.Body.GetComponentsInChildren<Transform>(true).Length} things, {bot.Body.GetComponentsInChildren<Renderer>(true).Count(r => r.enabled)} pictures, {bot.Figure.Root.GetComponentsInChildren<Renderer>(true).Count(r => r.enabled)} of the gun, " +
                        $"{bot.Body.GetComponentsInChildren<Collider>(true).Length} shapes, {bot.Body.GetComponentsInChildren<Rigidbody>(true).Length} bodies: " + string.Join(", ", bot.Body.GetComponentsInChildren<MonoBehaviour>(true).GroupBy(m => m.GetType().Name).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count())));
                foreach (var one in Singleton<AIManager>.I.sosigs.Where(s => s && s.isActiveAndEnabled && RaidBots.Of(s) == null).Take(2))
                    Debug.Log($"[Raid] {one.name} is made of {one.GetComponentsInChildren<Transform>(true).Length} things, {one.GetComponentsInChildren<Renderer>(true).Count(r => r.enabled)} pictures, {one.GetComponentsInChildren<Collider>(true).Length} shapes, {one.GetComponentsInChildren<Rigidbody>(true).Length} bodies.");
            }
            squadTicks.Clear();
            loopTicks.Clear();
        }
    }
}
