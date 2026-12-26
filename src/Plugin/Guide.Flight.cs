using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Flight = RetubedCoop.GuideFlight;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace RetubedCoop
{
    // Whoever hurts him for no reason sees him run. He jumps over a railing into the sand pit, falls as he
    // falls, hides where nobody looks, and comes back later. The host decides where to, and every game
    // moves its own copy of him.
    internal sealed partial class Guide
    {
        // Where he takes off, and over which side. Both railings have the pit behind them, 4 m down.
        private static readonly (Vector3 From, Vector3 Way)[] ledges =
        {
            (new Vector3(-9.1f, 0, 14.8f), Vector3.left),
            (new Vector3(-17.5f, 0, 6.05f), Vector3.forward)
        };
        private const float Fast = 7.5f, HardEnough = 2, Forward = 6.5f, Upward = 6;
        internal static float HideSeconds = 40;

        private static readonly AccessTools.FieldRef<SosigLocomotor, float> normalSpeed = AccessTools.FieldRefAccess<SosigLocomotor, float>("normalSpeed"),
            runSpeed = AccessTools.FieldRefAccess<SosigLocomotor, float>("runSpeed"), walkSpeed = AccessTools.FieldRefAccess<SosigLocomotor, float>("walkSpeed");
        private SosigStatsProfile stats;
        private (float Normal, float Run, float Walk) usual;
        private Flight shownFlight;
        private float flightAt;
        private bool put;
        // Where the players' heads are, so that he can hide from them.
        internal Func<IEnumerable<Vector3>> Heads;
        internal float FlightTime => Time.unscaledTime - flightAt;
        internal float TopSpeed { get; private set; }

        // As agile as the game allows. It only uses that in a fight, so his speed is set as well.
        private void MakeAgile()
        {
            if (!stats)
            {
                stats = Object.Instantiate(actor.stats);
                stats.Alacrity = stats.Reflex = stats.Coordination = stats.Brawn = stats.Grit = stats.Nerve = 10;
                // Hits mark him and make him bleed in full, but take nothing from him, see Protect. Should the game
                // ever find a way, this much is in him.
                AccessTools.Field(typeof(SosigStatsProfile), "_damageResistance").SetValue(stats, 0f);
                AccessTools.Field(typeof(SosigStatsProfile), "_bleedingMultiplier").SetValue(stats, 1f);
                AccessTools.Field(typeof(SosigStatsProfile), "_mustardVolume").SetValue(stats, 100000f);
            }
            actor.stats = stats;
            actor.body.SetMustard(stats.MustardVolume);
            var legs = actor.locomotor;
            usual = (normalSpeed(legs), runSpeed(legs), walkSpeed(legs));
            shownFlight = Flight.None;
            stand.SetPositionAndRotation(post, facing);
        }

        private Vector3 Here => actor.body.links[0].transform.position;
        private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0; return Vector3.Distance(a, b); }

        // Where he is decided.
        private void Flee(GuideLine line)
        {
            if (Busy && state.Flight is Flight.None or Flight.Run or Flight.Jump) return;
            float now = Time.unscaledTime;
            if (state.Shirt == ShirtOffered) KeepShirt(now);
            if (state.Flight == Flight.None)
            {
                // The first one that he can walk to, and not always the same.
                int first = Random.Range(0, ledges.Length);
                var way = Enumerable.Range(0, ledges.Length).Select(i => ledges[(first + i) % ledges.Length]).FirstOrDefault(l => CanReach(l.From));
                if (way.Way == Vector3.zero) Go(Flight.Hide, Cover());
                else Go(Flight.Run, way.From);
            }
            // Found and hurt again: somewhere else.
            else Go(Flight.Hide, Cover());
            // More shots do not cut him off.
            if (!Speaking || state.Line != (byte)line) Say(line);
        }

        private void Go(Flight next, Vector3 goal)
        {
            state.Flight = next;
            state.GoalX = goal.x; state.GoalY = goal.y; state.GoalZ = goal.z;
            Debug.Log($"[Guide] {next} at={Here:F1} goal={goal:F1}");
            BeginFlight();
            Tell(Time.unscaledTime);
        }

        private Vector3 Goal => new Vector3(state.GoalX, state.GoalY, state.GoalZ);

        private bool CanReach(Vector3 goal)
        {
            var path = new NavMeshPath();
            return NavMesh.SamplePosition(actor.transform.position, out var from, 2, NavMesh.AllAreas) && NavMesh.SamplePosition(goal, out var to, 1.5f, NavMesh.AllAreas) &&
                NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        // A place near him that nobody sees, next to a wall if there is one.
        private Vector3 Cover()
        {
            var ai = Singleton<AIManager>.I;
            var heads = Heads == null ? new Vector3[0] : Heads().ToArray();
            var from = actor.transform.position;
            Vector3 best = from;
            float most = float.MinValue;
            for (int i = 0; i < 60; i++)
            {
                var way = Quaternion.Euler(0, Random.Range(0, 360f), 0) * Vector3.forward;
                if (!NavMesh.SamplePosition(from + way * Random.Range(3, 14f), out var hit, 1.5f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - from.y) > 1.5f || !CanReach(hit.position)) continue;
                var middle = hit.position + Vector3.up * .7f;
                float worth = heads.Count(h => ai.EnvironmentLineCast(h, middle)) * 10;
                if (heads.Length > 0) worth += Mathf.Min(12, heads.Min(h => Vector3.Distance(h, middle))) * .5f;
                for (int side = 0; side < 8; side++) if (ai.EnvironmentLineCast(middle, middle + Quaternion.Euler(0, side * 45, 0) * Vector3.forward)) worth += 1.5f;
                if (worth <= most) continue;
                most = worth;
                best = hit.position;
            }
            return best;
        }

        // What he does next, where that is decided.
        private void Escape(float now)
        {
            var body = actor.body;
            float t = now - flightAt;
            if (Here.y < post.y - 12) { ComeHome(); return; }
            switch (state.Flight)
            {
                case Flight.Run:
                    if (Flat(Here, Goal) < .9f || t > 7 && Flat(Here, Goal) < 2.5f) { Go(Flight.Jump, Goal); Say(GuideLine.Scream); }
                    else if (t > 7) Go(Flight.Hide, Cover());
                    break;
                case Flight.Jump:
                    if (t > 2 && body.FullyInControl) Go(Flight.Hide, Cover());
                    else if (t > 14) ComeHome();
                    break;
                case Flight.Hide:
                    if (body.FullyInControl && Flat(Here, Goal) < .7f || t > 10) Go(Flight.Hidden, Goal);
                    break;
                case Flight.Hidden:
                    if (t > HideSeconds) { if (CanReach(post)) Go(Flight.Return, post); else ComeHome(); }
                    break;
                case Flight.Return:
                    if (body.FullyInControl && Flat(Here, post) < .6f) { Go(Flight.None, post); }
                    else if (t > 45) ComeHome();
                    break;
            }
        }

        // He cannot walk back, so a new one of him stands there.
        private void ComeHome()
        {
            state.Flight = Flight.None;
            Spawn();
            Tell(Time.unscaledTime);
        }

        // In every game, once for each part of it.
        private void BeginFlight()
        {
            var was = shownFlight;
            shownFlight = state.Flight;
            flightAt = Time.unscaledTime;
            put = false;
            TopSpeed = state.Flight == Flight.Run ? 0 : TopSpeed;
            if (state.Flight != Flight.None) EndTalk(false);
            var legs = actor.locomotor;
            bool rush = state.Flight is Flight.Run or Flight.Jump or Flight.Hide;
            float speed = Mathf.Max(Fast, usual.Run * Singleton<AIManager>.I.StatEffects.movementSpeed.Get(actor));
            normalSpeed(legs) = rush ? speed : usual.Normal;
            runSpeed(legs) = rush ? speed : usual.Run;
            walkSpeed(legs) = rush ? speed : usual.Walk;
            legs.Running = rush;
            actor.body.SetBodyPose(state.Flight == Flight.Hidden ? SosigBody.EBodyPose.Crouching : SosigBody.EBodyPose.Standing);
            bool home = state.Flight is Flight.None or Flight.Return;
            stand.SetPositionAndRotation(home ? post : Goal, home ? facing : stand.rotation);
            if (state.Flight == Flight.Jump) Leap();
            if (state.Flight == Flight.None && was != Flight.None && Flat(Here, post) > 2.5f) Spawn();
        }

        private void Leap()
        {
            var way = ledges.OrderBy(l => Flat(l.From, Goal)).First().Way;
            // A copy of him that is late jumps from the same place.
            if (Flat(Here, Goal) > 2.5f && actor.locomotor.nav.enabled) Move(Goal);
            actor.body.GoBallistic(2.2f);
            foreach (var link in actor.body.links) if (link && link.rigidbody) link.rigidbody.AddForce(way * Forward + Vector3.up * Upward - link.rigidbody.velocity, ForceMode.VelocityChange);
        }

        private void Move(Vector3 to)
        {
            var from = actor.transform.position;
            if (!actor.locomotor.nav.Warp(to)) return;
            actor.body.Teleport(from, actor.transform.position);
        }

        private void MoveFlight()
        {
            if (state.Flight != shownFlight) BeginFlight();
            if (state.Flight == Flight.None) return;
            if (state.Flight == Flight.Run && actor.locomotor.nav.enabled) TopSpeed = Mathf.Max(TopSpeed, actor.locomotor.nav.velocity.magnitude);
            // He crouches in the same place for everybody.
            if (state.Flight != Flight.Hidden || put || FlightTime < 1.5f || !actor.body.FullyInControl) return;
            put = true;
            if (Vector3.Distance(actor.transform.position, Goal) > 1.5f) Move(Goal);
        }
    }
}
