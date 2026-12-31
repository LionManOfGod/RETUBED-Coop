using System.Collections.Generic;
using System.Linq;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // What a squad knows together. Whoever sees somebody calls it out, and a moment later the others act on it:
    // one keeps shooting, one comes up beside him and one goes around. When they lose sight, they search together.
    internal sealed partial class RaidBots
    {
        internal enum Job { None, Shoot, Support, Flank, Search }
        private const float Forgets = 30, Searches = 22;
        internal int Callouts, Flanks, Arrived, Sweeps;
        private Vector3 contact;
        private float contactAt = -99, calledAt = -99, tellAt, planAt, searchAt = -99;
        private Bot caller;
        private bool swept = true;
        internal bool Knows => Time.timeSinceLevelLoad < contactAt + Forgets;

        // Seconds from the shout until the others understood it.
        private float Slow => Squad == Kind.Timmy ? 1.8f : Squad == Kind.Warden ? .7f : 1;

        // Every fifth of a second: who sees somebody, and does the squad know it already.
        private void Report(List<Bot> up, float now)
        {
            Bot sees = null;
            float near = float.MaxValue;
            foreach (var bot in up)
            {
                var brain = bot.Body.brain;
                if (!brain.HasMainThreat || !brain.MainThreat.canSee) continue;
                float away = (brain.MainThreat.GetPosition() - bot.Body.transform.position).sqrMagnitude;
                if (away < near) { near = away; sees = bot; }
            }
            if (sees == null) return;
            bool fresh = now > contactAt + 8;
            contact = sees.Body.brain.MainThreat.GetPosition();
            contactAt = now;
            swept = false;
            if (caller == null || !caller.Alive || !caller.Body.brain.HasMainThreat) caller = sees;
            if (!fresh) return;
            caller = sees;
            calledAt = now;
            tellAt = now + Slow;
            planAt = 0;
            Callouts++;
            BotVoice.Say(sees, "spotted");
            if (up.FirstOrDefault(m => m != sees) is { } answers) Later(Slow + .8f, answers, "help");
            Debug.Log($"[Bots] {sees.Name} calls out somebody {Mathf.Sqrt(near):F0} m away. {up.Count - 1} others hear it.");
        }

        // The orders of everybody who does not see the enemy himself. False: there is nothing to do together.
        private bool Together(List<Bot> up, float now)
        {
            if (!Knows || now < tellAt) return false;
            if (up.Any(m => m.Body.brain.HasMainThreat)) { searchAt = -99; return Fight(up, now); }
            // Wardens stay on the trail of a player. Whoever flees with the loot does not look back.
            // An alarm is worth more than somebody they lost.
            if (swept || leaving || quarry != null || Summoned) return false;
            if (searchAt < 0) { searchAt = now; planAt = 0; Sweeps++; Debug.Log($"[Bots] {They} lost sight of somebody and search."); }
            if (now > searchAt + Searches)
            {
                swept = true;
                searchAt = contactAt = -99;
                BotVoice.Say(up[0], "clear");
                return false;
            }
            Search(up, now);
            return true;
        }

        // Who goes around, how many at once, and for how long at most. Whoever arrived fights on from there.
        private const float Rounds = 9;
        private float flankAt;
        private bool Goes(Bot bot) => Squad != Kind.Timmy && !bot.Temper.Twin && bot.Held && !Away(bot) && !bot.Mind.Scared && !(Squad == Kind.Magpie && bot.Loot.Count > 0);

        private bool Fight(List<Bot> up, float now)
        {
            bool plan = now >= planAt;
            if (plan) planAt = now + 2;
            var fighter = caller != null && caller.Alive && caller.Body.brain.HasMainThreat ? caller : up.First(m => m.Body.brain.HasMainThreat);
            foreach (var bot in up)
            {
                if (bot.Job != Job.Flank) continue;
                bool there = (bot.Body.transform.position - bot.Mind.Goal).sqrMagnitude < 1.5f * 1.5f;
                if (!there && now < bot.FlankUntil && Goes(bot)) continue;
                bot.Job = Job.None;
                if (there) { Arrived++; Debug.Log($"[Bots] {bot.Name} is around them."); }
            }
            // Somebody always stays in front and keeps them busy.
            int most = Mathf.Min(Squad == Kind.Breaker ? 2 : 1, up.Count(m => !Away(m)) - 1), gone = up.Count(m => m.Job == Job.Flank);
            if (plan && gone < most && now >= flankAt)
                foreach (var bot in up.Where(m => m != fighter && m.Job != Job.Flank && Goes(m)).OrderBy(m => m.Body.brain.HasMainThreat))
                {
                    int side = bot.Number % 2 == 0 ? 1 : -1;
                    if (!(Around(bot, fighter, side) is { } flank)) continue;
                    bot.Job = Job.Flank;
                    bot.FlankUntil = now + Rounds;
                    bot.Mind.Goal = flank;
                    Flanks++;
                    Debug.Log($"[Bots] {bot.Name} goes around, {(flank - bot.Body.transform.position).magnitude:F0} m.");
                    if (++gone < most) continue;
                    flankAt = now + 6;
                    break;
                }
            foreach (var bot in up)
            {
                if (Away(bot) || bot.Mind.Scared) continue;
                bool sees = bot.Body.brain.HasMainThreat, around = bot.Job == Job.Flank;
                // On his way he fires in short bursts, and badly.
                bot.Mind.Pass = around;
                if (Squad != Kind.Timmy)
                {
                    bot.Mind.Cover = around && sees && bot.Body.brain.MainThreat.canSee ? contact : (Vector3?)null;
                    bot.Mind.CoverSpread = 1.1f;
                    bot.Mind.CoverFacing = false;
                }
                bot.Mind.Spray = null;
                bot.Mind.Crouch = false;
                if (around) { bot.Mind.Walk = false; bot.Mind.Look = null; continue; }
                if (sees) { bot.Job = Job.Shoot; continue; }
                // Everybody else comes up beside the shooter. A Timmy only knows one safe place: right next to the others.
                bot.Mind.Look = contact + Vector3.up;
                bot.Mind.Walk = Squad == Kind.Warden && (bot.Body.transform.position - contact).sqrMagnitude < 12 * 12;
                if (plan || bot.Job != Job.Support) bot.Mind.Goal = Beside(fighter, (bot.Number % 2 == 0 ? 1 : -1) * (Squad == Kind.Timmy ? 1.3f : 3)) ?? bot.Mind.Goal;
                bot.Job = Job.Support;
            }
            return true;
        }

        // A place from where he comes at them from another side, by a way that does not lead through the line of fire.
        private Vector3? Around(Bot bot, Bot fighter, int side)
        {
            var from = Vector3.ProjectOnPlane(fighter.Body.transform.position - contact, Vector3.up);
            if (from.sqrMagnitude < 1) return null;
            var here = bot.Body.transform.position;
            float far = Mathf.Clamp(from.magnitude * .7f, 4, 12);
            foreach (int turn in new[] { 100 * side, 70 * side, 140 * side, -100 * side })
            {
                if (!(Floor(contact + Quaternion.Euler(0, turn, 0) * from.normalized * far, 3) is { } spot)) continue;
                if (!Sees(spot + Vector3.up * 1.5f, contact + Vector3.up * .3f) || !Reachable(here, spot)) continue;
                var way = new NavMeshPath();
                if (!NavMesh.CalculatePath(here, spot, NavMesh.AllAreas, way)) continue;
                float length = 0;
                var corners = way.corners;
                for (int c = 1; c < corners.Length; c++) length += (corners[c] - corners[c - 1]).magnitude;
                if (length < 45) return spot;
            }
            return null;
        }

        private static Vector3? Beside(Bot mate, float side)
        {
            var at = mate.Body.transform.position;
            foreach (float far in new[] { side, -side, side * .5f })
                if (Floor(at + mate.Body.transform.right * far, 1) is { } spot && !NavMesh.Raycast(at, spot, out _, NavMesh.AllAreas)) return spot;
            return Floor(at, 1);
        }

        // Each looks at another place around where somebody was seen last. The first one looks right there.
        private void Search(List<Bot> up, float now)
        {
            bool plan = now >= planAt;
            if (plan) planAt = now + 7;
            int place = 0;
            foreach (var bot in up)
            {
                if (Away(bot) || bot.Mind.Scared) continue;
                bot.Mind.Spray = null;
                bot.Mind.Crouch = false;
                bot.Mind.Walk = (bot.Body.transform.position - contact).sqrMagnitude < 10 * 10;
                bool there = (bot.Body.transform.position - bot.Mind.Goal).sqrMagnitude < 1.5f * 1.5f;
                // At his place he looks around.
                bot.Mind.Look = there ? bot.Body.transform.position + Quaternion.Euler(0, now * 70 + place * 120, 0) * Vector3.forward * 5 + Vector3.up : (Vector3?)null;
                if (plan || bot.Job != Job.Search)
                {
                    bool first = place == 0 && now < searchAt + 6;
                    for (int i = 0; i < 6; i++)
                    {
                        var turn = Quaternion.Euler(0, place * 360f / up.Count + random.Next(-50, 50), 0) * Vector3.forward * (4 + 7 * (float)random.NextDouble());
                        if (!(Floor(first ? contact : contact + turn, 3) is { } spot) || !Reachable(bot.Body.transform.position, spot)) { first = false; continue; }
                        bot.Mind.Goal = spot;
                        break;
                    }
                    bot.Job = Job.Search;
                }
                place++;
            }
        }
    }
}
