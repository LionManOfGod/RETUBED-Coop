using System;
using System.Collections.Generic;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace RetubedCoop
{
    // Host: everybody who fights runs from a grenade that is about to go off, no matter who threw it.
    internal static class GrenadeSense
    {
        private const float Sees = 9, Hears = 3.5f;
        private static readonly Type Combat = AccessTools.TypeByName("Footlong.AI.SosigBehaviorCombat");
        private static readonly AccessTools.FieldRef<HandGrenade, bool> burning = AccessTools.FieldRefAccess<HandGrenade, bool>("fuzeEngaged");
        private static readonly List<Component> all = new List<Component>();
        private static float next;
        internal static int Dodges;

        internal static void Start(Harmony patch)
        {
            all.Clear();
            next = 0;
            Dodges = 0;
            foreach (var type in new[] { typeof(HandGrenade), typeof(TechGrenade) })
                patch.Patch(AccessTools.Method(type, "Start"), postfix: new HarmonyMethod(typeof(GrenadeSense), nameof(Made)));
        }

        private static void Made(Component __instance) { if (!all.Contains(__instance)) all.Add(__instance); }

        internal static bool Live(Component thing) => thing.TryGetComponent<HandGrenade>(out var grenade) && burning(grenade);

        internal static void Tick()
        {
            float now = Time.timeSinceLevelLoad;
            if (now >= next && now < next + 1) return;
            next = now + .15f;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (!all[i]) { all.RemoveAt(i); continue; }
                if (!all[i].gameObject.activeInHierarchy) continue;
                if (all[i] is HandGrenade grenade ? burning(grenade) : ((TechGrenade)all[i]).Activated) Warn(all[i], now);
            }
        }

        private static void Warn(Component grenade, float now)
        {
            var at = grenade.transform.position;
            foreach (var body in Singleton<AIManager>.I.sosigs)
            {
                if (!body || body.Dead || !body.isActiveAndEnabled || !body.body.FullyInControl) continue;
                float away = (body.transform.position - at).magnitude;
                if (away > Sees || !body.brain.HasBehavior(Combat)) continue;
                if (!body.brain.TryGetBehavior<DodgeBehavior>(out var dodge))
                    dodge = (DodgeBehavior)body.brain.AddBehavior(ScriptableObject.CreateInstance<DodgeBehavior>());
                // One at a time. Two of them would make him start over again and again.
                if (dodge.From) continue;
                if (away > Hears && Singleton<AIManager>.I.EnvironmentLineCast(body.body.links[0].transform.position, at + Vector3.up * .1f)) continue;
                dodge.Notice(grenade, now);
                Dodges++;
            }
        }
    }

    internal sealed class DodgeBehavior : SosigBehavior
    {
        // One that was put away does not go off, and nobody runs for good.
        internal Component From => from && from.gameObject.activeInHierarchy && Time.timeSinceLevelLoad < starts + 12 ? from : null;
        private Component from;
        private float starts, safeAt;
        private Vector3 refuge;
        private bool running;
        internal bool Active => From && Time.timeSinceLevelLoad >= starts || Time.timeSinceLevelLoad < safeAt;

        internal void Notice(Component grenade, float now)
        {
            from = grenade;
            // It takes a moment to understand what lies there.
            starts = now + Random.Range(.3f, .8f);
            safeAt = 0;
            running = false;
        }

        // Far from it, best behind something, and not past it.
        private Vector3 Refuge()
        {
            Vector3 here = brain.transform.position, danger = From.transform.position, best = here;
            float most = float.MinValue;
            for (int i = 0; i < 14; i++)
            {
                var way = Quaternion.Euler(0, i * 360f / 14 + Random.Range(-10f, 10f), 0) * Vector3.forward * Random.Range(4f, 11f);
                if (!NavMesh.SamplePosition(here + way, out var spot, 2, NavMesh.AllAreas)) continue;
                float worth = Mathf.Min(12, (spot.position - danger).magnitude) - (spot.position - here).magnitude * .25f;
                if (NavMesh.Raycast(here, spot.position, out _, NavMesh.AllAreas)) worth -= 2;
                if (Singleton<AIManager>.I.EnvironmentLineCast(danger + Vector3.up * .2f, spot.position + Vector3.up)) worth += 6;
                if (Vector3.Dot(way, danger - here) > 0) worth -= 6;
                if (worth > most) { most = worth; best = spot.position; }
            }
            return best;
        }

        public override void Init() { }
        // More urgent than anything else, a frightened Timmy included.
        public override float PriorityTick(float deltaTime) => Active ? 30 : -1;

        public override void Tick(float deltaTime)
        {
            var legs = brain.Locomotor;
            if (From)
            {
                safeAt = Time.timeSinceLevelLoad + .4f;
                if (!running) { running = true; refuge = Refuge(); }
            }
            legs.Walking = false;
            legs.Running = true;
            legs.MoveTo(refuge);
        }

        public override void OnStart()
        {
            brain.Body.SetBodyPose(SosigBody.EBodyPose.Standing);
            var bot = RaidBots.Of(brain.GetComponent<Sosig>());
            if (bot != null) BotVoice.Say(bot, "run"); else brain.Speak(SosigVoice.Line.Flee);
        }

        public override void OnStop()
        {
            brain.Locomotor.Running = false;
            brain.Locomotor.ClearFacingDirection();
        }
        public override PerceptionMultiplier GetPerceptionMultiplier() => PerceptionMultiplierPresets.Combat;
        public override SosigBody.StatusSymbol GetStatusSymbol() => SosigBody.StatusSymbol.Fleeing;
    }
}
