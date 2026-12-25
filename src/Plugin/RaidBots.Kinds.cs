using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // The squads look different, and each one moves and fights in its own way.
    internal sealed partial class RaidBots
    {
        internal enum Kind { Timmy, Warden, Breaker, Magpie, Stalker }
        internal const int Kinds = 5;

        internal sealed class Style
        {
            internal string Name, Shirt;
            internal int Least, Most, Aim, Nerve;
            // Degrees that the hands add to the gun's own spread.
            internal float Shaking;
            internal Vector2Int Burst;
            internal Vector2 Pause;
            // Seconds at a closed door, and between two who go in.
            internal float Door, Gap;
            internal bool Quiet, Skittish;
            internal string[] Wears, Guns;
        }

        private static readonly Style[] styles =
        {
            new Style { Name = "Timmy", Shirt = "timmy-", Least = 3, Most = 4, Aim = 1, Nerve = 1, Shaking = 4, Burst = new Vector2Int(10, 50), Pause = new Vector2(.25f, .8f), Door = 3, Gap = 1.6f,
                Skittish = true, Wears = new[] { "SosigHeadwear_BaseballCap_Yellow|SosigHeadwear_HardHat", "SosigBackpack_HSling" } },
            new Style { Name = "Warden", Shirt = "wardens", Least = 3, Most = 3, Aim = 7, Nerve = 8, Shaking = .8f, Burst = new Vector2Int(2, 4), Pause = new Vector2(.5f, 1.1f), Door = 2, Gap = 1.2f,
                Quiet = true, Wears = new[] { "helmet", "SosigBackpack_HSling" }, Guns = new[] { "AK74", "AKM", "M4A1", "SCARL" } },
            new Style { Name = "Breaker", Shirt = "breakers", Least = 3, Most = 3, Aim = 5, Nerve = 9, Shaking = 1.8f, Burst = new Vector2Int(6, 14), Pause = new Vector2(.3f, .7f), Door = .4f, Gap = .35f,
                Wears = new[] { "mask", "SosigBackpack_HSling" }, Guns = new[] { "SterlingMk4", "SterlingMk5", "SterlingMk7", "P90_USG", "P90_Tactical" } },
            new Style { Name = "Magpie", Shirt = "magpies", Least = 2, Most = 2, Aim = 4, Nerve = 3, Shaking = 2.2f, Burst = new Vector2Int(4, 10), Pause = new Vector2(.4f, 1), Door = .8f, Gap = .6f,
                Skittish = true, Wears = new[] { "SosigHeadwear_BaseballCap_Green", "SosigBackpack_HSling" } },
            new Style { Name = "Stalker", Shirt = "", Least = 1, Most = 1, Aim = 8, Nerve = 6, Shaking = .7f, Burst = new Vector2Int(3, 6), Pause = new Vector2(.3f, .6f), Door = .3f, Gap = .3f,
                Quiet = true, Wears = new[] { "SosigHeadwear_BaseballCap_Gray", "SosigBackpack_RifleBagShort" }, Guns = new[] { "Vz61Skorpion", "Vz68Skorpion", "SterlingMk5" } },
        };
        internal static Style StyleOf(int kind) => styles[kind];
        internal static string NameOf(int kind, int number) => "Bot " + styles[kind].Name + (styles[kind].Most > 1 ? " " + number : "");

        // Two different squads in a raid, by the raid's number.
        internal static Kind[] Drawn(int seed)
        {
            var random = new System.Random(unchecked(seed ^ 0x53515544));
            var order = Enumerable.Range(0, Kinds).OrderBy(_ => random.Next()).Select(k => (Kind)k).ToArray();
            string wanted = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BOTS");
            return Enum.TryParse(wanted, true, out Kind first) ? new[] { first }.Concat(order.Where(k => k != first)).ToArray() : order;
        }

        // Where a real player's eyes are, where they look, and whether this is a bad moment for them.
        internal struct Prey { internal Vector3 Eye, Look; internal bool Weak; }
        internal static Func<IEnumerable<Prey>> Preys;

        // Alone. Follows somebody out of sight, strikes at a good moment and runs when he is looked at.
        internal enum Hunt { Follow, Strike, Flee }
        internal Hunt Hunting { get; private set; }
        private float seenFor, goodFor, huntAt, moveAt, whisperAt;
        internal int Strikes, Flights;

        private static bool Sees(Vector3 from, Vector3 to)
        {
            foreach (var hit in Physics.RaycastAll(from, to - from, (to - from).magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (hit.distance > .35f && (hit.point - to).sqrMagnitude > .35f * .35f && !hit.rigidbody && !hit.collider.GetComponentInParent<Sosig>() && !hit.collider.GetComponentInParent<Player>()) return false;
            return true;
        }

        private void Stalk(Bot bot, float now)
        {
            var mind = bot.Mind;
            mind.Hold = true;
            var head = bot.Body.body.HeadLink.transform.position;
            var preys = Preys?.Invoke().ToList();
            if (preys == null || preys.Count == 0) { mind.Spray = null; return; }
            var prey = preys.OrderBy(p => (p.Eye - head).sqrMagnitude).First();
            var way = head - prey.Eye;
            float away = way.magnitude;
            bool open = away < 70 && Sees(prey.Eye, head);
            bool seen = open && preys.Any(p => Vector3.Angle(p.Look, head - p.Eye) < 14 && (p.Eye == prey.Eye || Sees(p.Eye, head)));
            seenFor = seen ? seenFor + .2f : Mathf.Max(0, seenFor - .1f);
            void To(Hunt next) { Hunting = next; huntAt = now; moveAt = 0; mind.Spray = null; Debug.Log($"[Bots] The Stalker: {next} at {away:F0} m, seen={seen}."); }

            if (Hunting != Hunt.Flee && seenFor >= .5f && !(Hunting == Hunt.Strike && away < 5))
            {
                Flights++;
                BotVoice.Say(bot, "seen");
                To(Hunt.Flee);
            }
            switch (Hunting)
            {
                case Hunt.Flee:
                    mind.Walk = mind.Crouch = false;
                    mind.Look = null;
                    if (now >= moveAt || (bot.Body.transform.position - mind.Goal).sqrMagnitude < 2)
                    {
                        moveAt = now + 3;
                        mind.Goal = Hide(bot, preys, prey.Eye, 14, 40, true) ?? mind.Goal;
                    }
                    // No way out. Then he fights.
                    if (seen && away < 4 && now > huntAt + 1.5f) { seenFor = 0; Strikes++; To(Hunt.Strike); }
                    else if (now > huntAt + 9 && !open) { seenFor = 0; To(Hunt.Follow); }
                    break;
                case Hunt.Follow:
                    mind.Crouch = away < 25 && !open;
                    mind.Walk = away < 30;
                    mind.Look = prey.Eye;
                    if (now >= moveAt || (bot.Body.transform.position - mind.Goal).sqrMagnitude < 2)
                    {
                        moveAt = now + 4;
                        mind.Goal = Hide(bot, preys, prey.Eye, away > 45 ? 30 : 20, away > 45 ? away : 40, false) ?? mind.Goal;
                    }
                    if (away < 25 && now > whisperAt)
                    {
                        if (whisperAt > 0) BotVoice.Say(bot, "stalk");
                        whisperAt = now + 20 + 20 * (float)random.NextDouble();
                    }
                    bool unaware = Vector3.Angle(prey.Look, way) > 65;
                    bool alone = !preys.Any(p => p.Eye != prey.Eye && (p.Eye - prey.Eye).sqrMagnitude < 15 * 15);
                    goodFor = away < 42 && unaware && (prey.Weak || alone) ? goodFor + .2f : 0;
                    if (goodFor >= 2 && now > huntAt + 8 && bot.Held) { goodFor = 0; Strikes++; bot.ShotsAtStrike = mind.Sprayed; To(Hunt.Strike); BotVoice.Say(bot, "strike"); }
                    break;
                case Hunt.Strike:
                    mind.Walk = away < 9;
                    mind.Crouch = false;
                    mind.Look = prey.Eye;
                    if (away > 14 || !open)
                    {
                        mind.Spray = null;
                        if (NavMesh.SamplePosition(prey.Eye + Vector3.down * 1.5f, out var near, 2.5f, NavMesh.AllAreas)) mind.Goal = near.position;
                    }
                    else
                    {
                        mind.Goal = bot.Body.transform.position;
                        mind.Spray = prey.Eye + Vector3.down * .35f;
                    }
                    // A few shots, then he is gone.
                    if (mind.Sprayed >= bot.ShotsAtStrike + 9 || now > huntAt + 40 || !bot.Held) To(Hunt.Flee);
                    break;
            }
        }

        // The calm squads stand by whoever fights: the others come from both sides.
        private float helpAt;
        private bool Help(List<Bot> up, float now)
        {
            if (style.Skittish) return false;
            var fighter = up.FirstOrDefault(m => m.Body.brain.HasMainThreat);
            if (fighter == null) return false;
            var threat = fighter.Body.brain.MainThreat.lastSeenPosition;
            bool fresh = now >= helpAt;
            if (fresh && now > helpAt + 6 && up.FirstOrDefault(m => m != fighter && !m.Body.brain.HasMainThreat) is { } comes) BotVoice.Say(comes, "help");
            if (fresh) helpAt = now + 1.5f;
            int side = 1;
            foreach (var bot in up)
            {
                if (bot.Body.brain.HasMainThreat || Away(bot)) continue;
                bot.Mind.Look = threat + Vector3.up;
                bot.Mind.Walk = Squad == Kind.Warden && (bot.Body.transform.position - threat).sqrMagnitude < 12 * 12;
                bot.Mind.Crouch = false;
                if (fresh)
                {
                    var from = Vector3.ProjectOnPlane(fighter.Body.transform.position - threat, Vector3.up).normalized;
                    var spot = threat + Quaternion.Euler(0, 70 * side, 0) * from * 6;
                    if (NavMesh.SamplePosition(spot, out var floor, 3, NavMesh.AllAreas) || NavMesh.SamplePosition(fighter.Body.transform.position, out floor, 3, NavMesh.AllAreas)) bot.Mind.Goal = floor.position;
                }
                side = -side;
            }
            return true;
        }

        // A place that nobody sees, at this distance from the prey.
        private Vector3? Hide(Bot bot, List<Prey> preys, Vector3 from, float least, float most, bool leave)
        {
            Vector3 here = bot.Body.transform.position;
            Vector3? best = null;
            float low = float.MaxValue;
            for (int i = 0; i < 14; i++)
            {
                var middle = leave ? here : from;
                var turn = Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * Mathf.Lerp(least, most, (float)random.NextDouble());
                if (!NavMesh.SamplePosition(middle + turn, out var spot, 4, NavMesh.AllAreas) || (spot.position - from).magnitude < least * .8f ||
                    !NavMesh.CalculatePath(here, spot.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete ||
                    preys.Any(p => Sees(p.Eye, spot.position + Vector3.up * 1.5f))) continue;
                float length = 0, close = 0;
                for (int c = 0; c + 1 < path.corners.Length; c++)
                {
                    length += (path.corners[c + 1] - path.corners[c]).magnitude;
                    // Not past the one he hides from.
                    if ((path.corners[c + 1] - from).magnitude < 6) close += 40;
                }
                if (length + close >= low) continue;
                low = length + close;
                best = spot.position;
            }
            return best;
        }
    }
}
