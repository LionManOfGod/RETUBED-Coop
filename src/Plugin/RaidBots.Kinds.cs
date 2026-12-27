using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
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
            // For a squad whose members have names of their own.
            internal string[] Names;
            internal int Least, Most;
            // Seconds at a closed door, and between two who go in.
            internal float Door, Gap;
            internal bool Quiet, Skittish;
            // Nobody hears the first one's steps or the doors he opens.
            internal bool Silent;
            // One for each member.
            internal Temper[] Each;
        }

        // What makes one member different from the next. The stats are the game's own, from 1 to 10. Health is the same for all.
        internal sealed class Temper
        {
            // Speed; strength and recoil; eyes and ears; reflexes; aim; pain and stagger; nerve.
            internal int Alacrity, Brawn, Perception, Reflex, Aim, Grit, Nerve;
            // Degrees that the hands add to the gun's own spread.
            internal float Shaking;
            internal Vector2Int Burst;
            internal Vector2 Pause;
            // How much he moves about in a fight, and how many seconds he runs when he is hurt. Zero never runs.
            internal float Roam, Fear;
            // His kit. One of the guns, chosen by chance.
            internal string[] Guns, Wears;
            // Drops a live grenade when he dies.
            internal bool Grenade;
            // Throws one grenade after the other.
            internal bool Bomber;
            // Big guns, one in each hand.
            internal bool Twin;
            // Has no gun, only brass knuckles.
            internal bool Fists;
            internal bool Vest;
            // One slow shot at a time, from far away.
            internal bool Scoped;
            internal Temper(int alacrity, int brawn, int perception, int reflex, int aim, int grit, int nerve, float shaking, int least, int most, float shortest, float longest, float roam, float fear)
            {
                Alacrity = alacrity; Brawn = brawn; Perception = perception; Reflex = reflex; Aim = aim; Grit = grit; Nerve = nerve;
                Shaking = shaking; Burst = new Vector2Int(least, most); Pause = new Vector2(shortest, longest); Roam = roam; Fear = fear;
            }
            internal void Give(SosigStatsProfile stats)
            {
                stats.Alacrity = Alacrity; stats.Brawn = Brawn; stats.Perception = Perception; stats.Reflex = Reflex;
                stats.Coordination = Aim; stats.Grit = Grit; stats.Nerve = Nerve;
            }
            public override string ToString() => $"speed={Alacrity} strength={Brawn} senses={Perception} reflex={Reflex} aim={Aim} grit={Grit} nerve={Nerve} fear={Fear}";
        }

        private static readonly Style[] styles =
        {
            new Style { Name = "Timmy", Shirt = "timmy-", Least = 3, Most = 4, Door = 3, Gap = 1.6f,
                Skittish = true,
                Each = new[]
                {
                    // Thinks he is in charge, until something moves.
                    new Temper(4, 3, 3, 2, 2, 2, 2, 3.5f, 8, 30, .3f, .8f, 3, 5)
                        { Guns = new[] { "G17Gen3" }, Wears = new[] { "SosigHeadwear_MediumHelmet", "SosigBackpack_RifleBagLong" } },
                    // Cheerful. Hits nothing, but nothing gets him down for long.
                    new Temper(5, 2, 2, 3, 1, 5, 4, 4.5f, 6, 20, .3f, .9f, 4, 2)
                        { Guns = new[] { "Model37_Stakeout" }, Wears = new[] { "SosigHeadwear_BaseballCap_Yellow", "SosigBackpack_FoodBag" } },
                    // His feet hurt, so he is slow, and every scratch is a drama. Too lazy to let go of the trigger.
                    new Temper(2, 4, 2, 1, 2, 1, 3, 3.5f, 15, 50, .6f, 1.4f, 1, 4)
                        { Guns = new[] { "HPoint380" }, Wears = new[] { "SosigHeadwear_HardHat", "SosigBackpack_WorkPack" } },
                    // Hears everything, shoots at all of it and runs the furthest.
                    new Temper(7, 1, 8, 7, 1, 1, 1, 5, 20, 50, .2f, .5f, 4.5f, 8)
                        { Guns = new[] { "PPC" }, Wears = new[] { "SosigHeadwear_LightEyepro", "SosigBackpack_HSling" } },
                } },
            new Style { Name = "Warden", Shirt = "wardens", Least = 3, Most = 3, Door = 2, Gap = 1.2f,
                Quiet = true,
                Each = new[]
                {
                    // The leader. Sharp all round, two or three rounds at a time.
                    new Temper(5, 5, 7, 6, 8, 6, 9, .7f, 2, 3, .5f, 1, .6f, 0)
                        { Guns = new[] { "SCARL", "M4A1" }, Wears = new[] { "SosigHeadwear_MediumHelmet", "SosigBackpack_HEDCSling" } },
                    // Bored. In no hurry and slow to notice, but he does not flinch and does not miss much.
                    new Temper(3, 5, 4, 3, 8, 8, 10, .6f, 1, 3, .8f, 1.6f, .3f, 0)
                        { Guns = new[] { "AKM", "AK74" }, Wears = new[] { "SosigHeadwear_BaseballCap_Gray", "SosigBackpack_HSling" } },
                    // By the book. Watches and listens, and always shoots three.
                    new Temper(5, 4, 9, 6, 6, 5, 7, 1, 3, 3, .6f, .9f, .8f, 0)
                        { Guns = new[] { "M4A1", "SCARL_CQC" }, Wears = new[] { "SosigHeadwear_LightHelmet", "SosigBackpack_Rack" } },
                } },
            new Style { Name = "Breaker", Shirt = "breakers", Least = 3, Most = 3, Door = .4f, Gap = .35f,
               
                Each = new[]
                {
                    // Charges in first and sprays.
                    new Temper(8, 7, 3, 6, 3, 7, 10, 2.6f, 12, 30, .2f, .5f, 2.4f, 0)
                        { Guns = new[] { "P90_USG", "P90_Tactical" }, Wears = new[] { "SosigHeadwear_OldGasMask1", "SosigBackpack_Russo" }, Grenade = true },
                    // Laughs when he is hit. Pain hardly slows him.
                    new Temper(6, 6, 4, 5, 5, 10, 9, 1.8f, 6, 14, .3f, .7f, 1.6f, 0)
                        { Guns = new[] { "SterlingMk4", "SterlingMk5", "SterlingMk7" }, Wears = new[] { "SosigHeadwear_OldGasMask2", "SosigBackpack_Bandito" }, Bomber = true },
                    // Slow and heavy. Hard to move. A gun with a big magazine in each hand, and he holds both triggers down.
                    new Temper(3, 10, 5, 3, 7, 9, 10, 3.2f, 18, 40, .4f, .9f, .4f, 0)
                        { Twin = true, Guns = new[] { "M4A1", "SCARL_CQC", "AKM" }, Wears = new[] { "SosigHeadwear_OperatorGasmask", "SosigBackpack_WorkPack" } },
                } },
            new Style { Name = "Magpie", Shirt = "magpies", Least = 2, Most = 2, Door = .8f, Gap = .6f,
                Skittish = true,
                Each = new[]
                {
                    // Greedy. Good eyes for anything worth having, and bullets cost money.
                    new Temper(5, 4, 7, 5, 5, 4, 5, 2, 3, 8, .5f, 1.1f, 2.5f, 3)
                        { Guns = new[] { "P90_Tactical", "SCARL_CQC" }, Wears = new[] { "SosigHeadwear_BaseballCap_Green", "SosigBackpack_WorkPack" } },
                    // Nervous. Quick on his feet, mostly away from here.
                    new Temper(8, 2, 6, 7, 3, 2, 1, 2.8f, 6, 14, .3f, .9f, 4, 7)
                        { Guns = new[] { "Vz61Skorpion", "SterlingMk7" }, Wears = new[] { "SosigHeadwear_BaseballCap_Gray", "SosigBackpack_FoodBag" } },
                } },
            new Style { Name = "Stalker", Names = new[] { "Stalker", "Berserker", "Sniper" }, Shirt = "", Least = 3, Most = 3, Door = .3f, Gap = .3f,
                Quiet = true, Silent = true,
                Each = new[]
                {
                    // Quiet, quick and patient. He hears and sees you first, but he cannot take much.
                    new Temper(8, 5, 9, 8, 8, 3, 6, .7f, 3, 6, .3f, .6f, .6f, 0)
                        { Guns = new[] { "Vz61Skorpion", "Vz68Skorpion", "SterlingMk5" }, Wears = new[] { "SosigHeadwear_BaseballCap_Gray", "SosigBackpack_RifleBagShort" } },
                    // Loud, fast and hard to stop. The best helmet, face shield and vest there are. The vest takes the place of a shirt.
                    new Temper(10, 10, 6, 9, 1, 10, 10, 0, 1, 1, 1, 1, 0, 0)
                        { Fists = true, Vest = true, Guns = new[] { "BrassKnuckles_Beat" }, Wears = new[] { "SosigHeadwear_MediumHelmet", "SosigHeadwear_FaceShield", BotGear.Vest, BotGear.Trousers } },
                    // Patient. Sees everything far away, and is helpless when somebody stands next to him.
                    new Temper(6, 3, 10, 5, 10, 3, 5, 0, 1, 1, 3, 5, 0, 0)
                        { Scoped = true, Guns = new[] { "M24A2" }, Wears = new[] { "SosigHeadwear_BaseballCap_Green", "SosigBackpack_RifleBagLong" } },
                } },
        };
        internal static Style StyleOf(int kind) => styles[kind];
        internal static bool HasTwo(int kind, int number) => TemperOf(kind, number) is { } one && (one.Twin || one.Fists);
        internal static Temper TemperOf(int kind, int number) => styles[kind].Each[Mathf.Clamp(number, 1, styles[kind].Each.Length) - 1];
        // Only the first one sneaks.
        internal static bool Silent(int kind, int number) => styles[kind].Silent && number == 1;
        internal static string NameOf(int kind, int number) => "Bot " + (styles[kind].Names is { } own ? own[Mathf.Clamp(number, 1, own.Length) - 1] : styles[kind].Name + (styles[kind].Most > 1 ? " " + number : ""));

        // The order in which the squads get their places in a raid, by the raid's number.
        internal static Kind[] Drawn(int seed)
        {
            var random = new System.Random(unchecked(seed ^ 0x53515544));
            var order = Enumerable.Range(0, Kinds).OrderBy(_ => random.Next()).Select(k => (Kind)k).ToArray();
            string wanted = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BOTS");
            return Enum.TryParse(wanted, true, out Kind first) ? new[] { first }.Concat(order.Where(k => k != first)).ToArray() : order;
        }

        // Where a real player's eyes are, where they look, and whether this is a bad moment for them.
        internal struct Prey { internal Vector3 Eye, Look; internal bool Weak, Hurt; internal ulong Id; }
        internal static Func<IEnumerable<Prey>> Preys;

        // Alone. Follows somebody out of sight, strikes at a good moment and runs when he is looked at.
        internal enum Hunt { Follow, Strike, Flee }
        internal Hunt Hunting { get; private set; }
        private float seenFor, goodFor, huntAt, moveAt, whisperAt;
        internal int Strikes, Flights;
        private ulong chosen;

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
            if (preys == null || preys.Count == 0) { mind.Spray = mind.Cover = null; return; }
            // Whoever is alone or badly hurt is worth a longer way. He does not change his mind all the time.
            var prey = preys.OrderBy(p => (p.Eye - head).magnitude - (p.Hurt ? 30 : 0) - (preys.Any(o => o.Id != p.Id && (o.Eye - p.Eye).sqrMagnitude < 15 * 15) ? 0 : 30) - (p.Id == chosen ? 12 : 0)).First();
            chosen = prey.Id;
            var way = head - prey.Eye;
            float away = way.magnitude;
            bool open = away < 70 && Sees(prey.Eye, head);
            bool seen = open && preys.Any(p => Vector3.Angle(p.Look, head - p.Eye) < 14 && (p.Eye == prey.Eye || Sees(p.Eye, head)));
            seenFor = seen ? seenFor + .2f : Mathf.Max(0, seenFor - .1f);
            void To(Hunt next) { Hunting = next; huntAt = now; moveAt = 0; mind.Spray = mind.Cover = null; Debug.Log($"[Bots] The Stalker: {next} at {away:F0} m, seen={seen}."); }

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
                    // He keeps running and shoots back whenever the way is free.
                    mind.CoverSpread = .6f;
                    mind.CoverFacing = true;
                    mind.Cover = open && bot.Held ? prey.Eye + Vector3.down * .35f : (Vector3?)null;
                    if (now >= moveAt || (bot.Body.transform.position - mind.Goal).sqrMagnitude < 2)
                    {
                        moveAt = now + 3;
                        mind.Goal = Hide(bot, preys, prey.Eye, 14, 40, true) ?? mind.Goal;
                    }
                    // No way out. Then he fights.
                    if (seen && away < 4 && now > huntAt + 1.5f) { seenFor = 0; Strikes++; bot.ShotsAtStrike = mind.Sprayed; To(Hunt.Strike); }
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
                    if (mind.Sprayed >= bot.ShotsAtStrike + 9 || mind.Sprayed >= bot.ShotsAtStrike + 3 && !open || now > huntAt + 40 || !bot.Held) To(Hunt.Flee);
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
