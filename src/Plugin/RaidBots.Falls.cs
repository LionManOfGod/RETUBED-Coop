using System.Linq;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // What the Berserker runs into at the end of a charge, how he goes over a railing, and how he comes back
    // out of the abyss: flat in the air, spinning, and down onto whoever stands on the platform.
    internal sealed partial class RaidBots
    {
        internal const float SpinDamage = 20, SpinThrows = 22, SlamThrows = 24, SlamReach = 4.5f, SpinReach = 1.7f;
        private const float Cliff = 6, RiseTime = 1.4f, AimTime = 2, SlamTime = .4f, Spins = 2.5f;
        internal static int Tumbles, Rises, Slams, SlamHits, SpinHits;
        private static Harmony pits;

        private static void WatchPits()
        {
            if (pits != null) return;
            pits = new Harmony("lionmanofgod.coop.pits");
            pits.Patch(AccessTools.Method(typeof(SecuritySystem), nameof(SecuritySystem.Alert)), prefix: new HarmonyMethod(typeof(RaidBots), nameof(Alarmed)) { priority = Priority.First });
            pits.Patch(AccessTools.Method(typeof(DeathTrigger), "OnTriggerEnter"), prefix: new HarmonyMethod(typeof(RaidBots), nameof(Pit)));
        }

        // The game removes every enemy that falls into a pit. Him it does not get.
        private static readonly System.Reflection.MethodInfo linkOf = AccessTools.Method(typeof(DeathTrigger), "GetSosigLink");
        private static bool Pit(DeathTrigger __instance, Collider __0)
        {
            if (!__0) return true;
            // Parts can share one rigidbody, so the game's own way of finding the enemy.
            var asked = new object[] { __0.attachedRigidbody, null };
            var body = __0.attachedRigidbody && (bool)linkOf.Invoke(__instance, asked) && asked[1] is SosigLink part && part.body ? part.body.sosig : __0.GetComponentInParent<Sosig>();
            if (!body || !(Of(body) is { } bot) || bot.Fury == null || !bot.Alive) return true;
            // On his way up he is still in it.
            if (bot.Fury.State != Rage.Rise) bot.Fury.Dropped = true;
            return false;
        }

        private static bool Named(Collider one, string start) => one.name.StartsWith(start, System.StringComparison.OrdinalIgnoreCase);

        private static Collider Ahead(Vector3 at, Vector3 way, float far, bool real)
        {
            foreach (var hit in Physics.RaycastAll(at, way, far, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (Solid(hit) && !(real && Named(hit.collider, "playerCol"))) return hit.collider;
            return null;
        }

        // The floor ends here, or something is in front of him. True when the charge is over.
        private bool Bump(Bot bot, float now)
        {
            var rage = bot.Fury;
            var here = bot.Body.transform.position;
            var way = rage.Way;
            // Over a railing he sees the other side, over a wall he does not.
            var wall = Ahead(here + Vector3.up * 1.45f, way, 2.2f, true);
            Collider low = null;
            foreach (float high in new[] { .3f, .6f, .9f, 1.1f }) if (!low) low = Ahead(here + Vector3.up * high, way, 2.2f, false);
            if (wall) { hitWall = wall; HitWall(bot, now, "he ran into a wall"); return true; }
            var past = here + way * 2.2f;
            bool ground = Physics.Raycast(past + Vector3.up * 1.4f, Vector3.down, out var floor, 60, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool drops = !ground || floor.point.y < here.y - 1;
            // Railings, benches, crates: over all of it.
            if (low || drops) { Tumble(bot, now, low, ground ? here.y - floor.point.y : 99); return true; }
            // Only a gap in the floor plan. He runs on.
            if (Floor(past, 1) is { } on && bot.Body.brain.Locomotor.nav.enabled) { bot.Body.brain.Locomotor.nav.Warp(on); return false; }
            HitWall(bot, now, "he had nowhere to run");
            return true;
        }

        // Head over heels across it. Down there, or behind it, he lies for a while.
        private void Tumble(Bot bot, float now, Collider rail, float deep)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            Tumbles++;
            Debug.Log($"[Bots] The Berserker goes over {(rail ? rail.transform.root.name + "/" + rail.name : "the edge")}, {deep:F1} m down.");
            Rest(bot, now, Daze, rail ? "he went over a railing" : "he ran off the edge");
            var parts = body.links.Where(l => l).ToArray();
            if (rail) foreach (var part in parts) foreach (var shape in part.GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(shape, rail);
            body.GoBallistic(Daze);
            lies(body) = Daze;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].rigidbody && !parts[i].rigidbody.isKinematic)
                    // The head goes faster than the legs, so he turns over.
                    parts[i].rigidbody.velocity = rage.Way * (6 + 1.6f * i) + Vector3.up * (rail ? 5 : 1.5f);
            var at = parts.Length > 0 ? parts[0].transform.position : bot.Body.transform.position;
            BotVoice.Struck(bot, at);
            BotVoice.Say(bot, "stunned");
        }

        // Every picture. True while he is on his way back up.
        private bool Falls(Bot bot, float now)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            if (!body.CoreLink) return false;
            if (rage.State == Rage.Rise) { Climbs(bot, now); return true; }
            var core = body.CoreLink.transform.position;
            // The pit may still report him when he has just landed.
            if (now < rage.SlamAt + .7f) Stays(body);
            if (now < rage.SlamAt + .5f) { if (rage.Safe is { } landed && core.y > landed.y - 2) rage.Dropped = false; return false; }
            var legs = bot.Body.brain.Locomotor.nav;
            if (body.FullyInControl && !rage.Dives && legs && legs.enabled && legs.isOnNavMesh)
            {
                rage.Safe = bot.Body.transform.position;
                rage.Dropped = false;
                if (now >= rage.PoseAt)
                {
                    // How his parts stand, to put him together like that later.
                    rage.PoseAt = now + 1;
                    rage.Pose = body.links.Select(l => l ? (bot.Body.transform.InverseTransformPoint(l.transform.position), Quaternion.Inverse(bot.Body.transform.rotation) * l.transform.rotation) : default).ToArray();
                }
                return false;
            }
            if (rage.Safe is { } safe && rage.Pose != null && (rage.Dropped || !body.FullyInControl && core.y < safe.y - Cliff)) { Return(bot, safe, core, now); return true; }
            return false;
        }

        private void Return(Bot bot, Vector3 safe, Vector3 core, float now)
        {
            var rage = bot.Fury;
            Land(bot);
            Shut(rage);
            rage.Dropped = false;
            rage.State = Rage.Rise;
            rage.RoseAt = now;
            rage.StunnedUntil = now;
            rage.ScreamAt = 0;
            // As high as the ceiling lets him, and up where nothing is in his way.
            float high = Physics.Raycast(safe + Vector3.up, Vector3.up, out var roof, 8, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? Mathf.Clamp(roof.distance + .4f, 1.8f, 5) : 5;
            var side = Vector3.ProjectOnPlane(core - safe, Vector3.up);
            side = side.sqrMagnitude > .01f ? side.normalized : bot.Body.transform.forward;
            Vector3 shaft = safe;
            bool open = false;
            for (int i = 0; i < 24 && !open; i++)
            {
                var spot = safe + Quaternion.Euler(0, i / 3 * 45, 0) * side * (2.2f + 1.3f * (i % 3));
                if (Physics.SphereCastAll(spot + Vector3.down * 5, .7f, Vector3.up, 5 + high, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(Solid) || Physics.CheckSphere(spot + Vector3.down * 5, .5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                shaft = spot;
                open = true;
            }
            rage.From = shaft + Vector3.down * (open ? 10 : 0);
            rage.Via = shaft + Vector3.up * high;
            // On the very edge he would slide off again.
            safe = Inland(safe);
            rage.Safe = safe;
            rage.To = safe;
            rage.Slams = false;
            rage.AimAt = -1;
            rage.Struck.Clear();
            rage.Held.Clear();
            foreach (var part in bot.Body.body.links)
                // Several parts, his helmet and his pack can share one rigidbody.
                if (part && part.rigidbody && rage.Held.All(h => h.Item1 != part.rigidbody)) { rage.Held.Add((part.rigidbody, part.rigidbody.isKinematic)); part.rigidbody.isKinematic = true; }
            Rises++;
            BotVoice.Hush(bot);
            Debug.Log($"[Bots] The Berserker comes back out of the abyss, {high:F1} m above the edge, open={open}.");
        }

        // The spot beside this one that is farthest from any edge, up to two and a half meters away.
        private static Vector3 Inland(Vector3 at)
        {
            float Room(Vector3 spot) => NavMesh.FindClosestEdge(spot, out var rim, NavMesh.AllAreas) ? rim.distance : 0;
            var best = at;
            float most = Room(at);
            for (int i = 0; i < 16 && most < 2; i++)
            {
                var spot = at + Quaternion.Euler(0, i % 8 * 45, 0) * Vector3.forward * (i < 8 ? 1.25f : 2.5f);
                if (!(Floor(spot, .6f) is { } floor) || NavMesh.Raycast(at, floor, out _, NavMesh.AllAreas)) continue;
                float room = Room(floor);
                if (room > most) { most = room; best = floor; }
            }
            return best;
        }

        private void Climbs(Bot bot, float now)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            float since = now - rage.RoseAt;
            var top = rage.Via ?? rage.Safe.Value;
            // At the top he picks the spot where somebody stands and stays up there for two seconds. Whoever keeps moving gets away.
            if (since >= RiseTime && rage.AimAt < 0)
            {
                foreach (var prey in (Preys?.Invoke() ?? Enumerable.Empty<Prey>()).OrderBy(p => (p.Eye - top).sqrMagnitude).Take(4))
                {
                    // Over the edge first, so what stands around the pit does not save them.
                    var over = new Vector3(rage.Safe.Value.x, top.y, rage.Safe.Value.z);
                    if ((prey.Eye - top).magnitude > 20 || !(Floor(prey.Eye + Vector3.down * 1.5f, 2) is { } below) || !Clear(top, prey.Eye) && !Clear(over, prey.Eye)) continue;
                    rage.To = below;
                    rage.AimAt = now;
                    break;
                }
                // Nobody for two seconds: back to the edge.
                if (rage.AimAt < 0 && since >= RiseTime + AimTime) rage.AimAt = now - AimTime;
                if (rage.AimAt >= 0) Debug.Log($"[Bots] The Berserker aims {(rage.To == rage.Safe.Value ? "at the edge, he sees nobody" : "at the spot where somebody stands")}, {(rage.To - top).magnitude:F1} m away.");
            }
            if (rage.AimAt >= 0 && now >= rage.AimAt + AimTime && !rage.Slams)
            {
                rage.Slams = true;
                rage.DiveAt = now;
                Debug.Log($"[Bots] The Berserker dives {(rage.To - top).magnitude:F1} m.");
            }
            float up = Mathf.Clamp01(since / RiseTime), down = rage.Slams ? Mathf.Clamp01((now - rage.DiveAt) / Mathf.Max(SlamTime, (rage.To - top).magnitude / 30)) : 0;
            var at = rage.Slams ? Vector3.Lerp(top, rage.To + Vector3.up * .5f, down * down) : Vector3.Lerp(rage.From, top, 1 - (1 - up) * (1 - up));
            // Flat on his front, like a propeller. The middle of his body is the hub.
            var turn = Quaternion.Euler(0, since * Spins * 360, 0) * Quaternion.Euler(90, 0, 0);
            Put(bot, at - turn * Vector3.up, turn);
            if (now >= rage.ScreamAt) { rage.ScreamAt = now + .1f; BotVoice.Say(bot, "torpedo"); }
            Swing(bot, now);
            // Whoever is in the way of his spinning body.
            foreach (var prey in Preys?.Invoke().ToList() ?? new System.Collections.Generic.List<Prey>())
            {
                var gap = prey.Eye + Vector3.down * .5f - at;
                if (rage.Struck.Contains(prey.Id) || Mathf.Abs(gap.y) > 1.3f || Vector3.ProjectOnPlane(gap, Vector3.up).magnitude > SpinReach || !Sees(prey.Eye, at)) continue;
                rage.Struck.Add(prey.Id);
                SpinHits++;
                Fling(bot, prey, at, SpinThrows, SpinDamage);
            }
            if (down >= 1) Slam(bot, now);
        }

        private static bool Clear(Vector3 from, Vector3 to) =>
            !Physics.RaycastAll(from, to - from, (to - from).magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(Solid);

        // Moves each rigidbody as a whole, so that everything fixed to it stays where it belongs.
        private static readonly System.Collections.Generic.List<Rigidbody> moved = new System.Collections.Generic.List<Rigidbody>();
        private static void Put(Bot bot, Vector3 at, Quaternion turn)
        {
            var links = bot.Body.body.links;
            moved.Clear();
            for (int i = 0; i < links.Length && i < bot.Fury.Pose.Length; i++)
            {
                if (!links[i] || !links[i].rigidbody || links[i].IsJointSevered && i < 2) continue;
                var spot = at + turn * bot.Fury.Pose[i].Item1;
                var facing = turn * bot.Fury.Pose[i].Item2;
                var whole = links[i].rigidbody;
                if (moved.Contains(whole)) continue;
                moved.Add(whole);
                var root = whole.transform;
                facing *= Quaternion.Inverse(Quaternion.Inverse(root.rotation) * links[i].transform.rotation);
                spot -= facing * (Quaternion.Inverse(root.rotation) * (links[i].transform.position - root.position));
                root.SetPositionAndRotation(spot, facing);
                whole.position = spot;
                whole.rotation = facing;
            }
        }

        private static void Release(Bot bot)
        {
            foreach (var (part, still) in bot.Fury.Held) if (part) part.isKinematic = still;
            bot.Fury.Held.Clear();
        }

        private void Slam(Bot bot, float now)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            var at = rage.To;
            rage.Dropped = false;
            rage.SlamAt = now;
            rage.Safe = at;
            // Flat on the floor like he came down, and he stays there until he has recovered.
            Release(bot);
            bot.Body.transform.position = at;
            body.GoBallistic(Daze);
            lies(body) = Daze;
            foreach (var part in body.links)
                if (part && part.rigidbody && !part.rigidbody.isKinematic) { part.rigidbody.velocity = Vector3.up * 1.5f; part.rigidbody.angularVelocity = Vector3.zero; }
            Slams++;
            BotVoice.Hush(bot, at + Vector3.up * .5f);
            BotVoice.Slams(bot, at);
            foreach (var prey in Preys?.Invoke().ToList() ?? new System.Collections.Generic.List<Prey>())
            {
                var way = prey.Eye - at;
                var flat = Vector3.ProjectOnPlane(way, Vector3.up);
                if (rage.Struck.Contains(prey.Id) || flat.magnitude > SlamReach || way.y < -.5f || way.y > 2.6f || !Sees(prey.Eye, at + Vector3.up * 1.2f)) continue;
                SlamHits++;
                // The blow on the floor only throws them. It takes nothing.
                Fling(bot, prey, at, SlamThrows, 0);
            }
            rage.State = Rage.Breathe;
            BotVoice.Say(bot, "stunned");
            Rest(bot, now, Daze, $"he slammed down, hits so far {SlamHits}");
        }

        // He lies where he came down. What he touches there, or the speed he had, would send him sliding for meters.
        private static void Stays(SosigBody body)
        {
            foreach (var part in body.links)
                if (part && part.rigidbody && !part.rigidbody.isKinematic)
                {
                    var speed = part.rigidbody.velocity;
                    part.rigidbody.velocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(speed, Vector3.up), .5f) + Vector3.up * Mathf.Clamp(speed.y, -6, 1.5f);
                }
        }

        private static void Fling(Bot bot, Prey prey, Vector3 from, float speed, float damage)
        {
            var way = Vector3.ProjectOnPlane(prey.Eye - from, Vector3.up);
            way = way.magnitude > .1f ? way.normalized : Vector3.ProjectOnPlane(bot.Body.transform.forward, Vector3.up).normalized;
            BotVoice.Struck(bot, prey.Eye + Vector3.down * .4f);
            Beat?.Invoke(prey.Id, bot.Body, prey.Eye + Vector3.down * .4f - way * .15f, way * speed + Vector3.up * 6, damage);
        }

        internal void TrialReturn(Bot bot) => Return(bot, bot.Fury.Safe.Value, bot.Body.body.CoreLink.transform.position, Time.timeSinceLevelLoad);

        // Trials: from where he stands, that way.
        internal void TrialCharge(Bot bot, Vector3 way)
        {
            var rage = bot.Fury;
            float now = Time.timeSinceLevelLoad;
            if (Preys != null) foreach (var one in Preys().ToArray()) { TrialSpot(one.Id); rage.Prey = one; }
            rage.State = Rage.Charge;
            rage.Way = way;
            rage.GoAt = now;
            rage.Runs = false;
            rage.Struck.Clear();
            rage.StunnedUntil = 0;
        }
    }
}
