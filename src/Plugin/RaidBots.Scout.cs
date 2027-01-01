using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // What the Stalker and his two friends know. He looks for people like every other boss: from room to room, after shots
    // and alarms. For thirty seconds after he last saw somebody he knows where they are, wherever they go. His friends hear from him where somebody is only while he
    // sees them, and the Berserker also from the Sniper. Else they know what their own eyes tell them, and for a while where that was.
    internal sealed partial class RaidBots
    {
        private const float Remembers = 20, Follows = 30, Eyesight = 70, Comes = 150;
        internal static int Spottings, Tips;
        private readonly Dictionary<ulong, float> spotted = new Dictionary<ulong, float>();
        private readonly Dictionary<(int Bot, ulong Id), (Prey Who, float When)> memory = new Dictionary<(int, ulong), (Prey, float)>();
        private Bot Scout => Members.FirstOrDefault(m => m.Number == Boss && m.Alive && m.Body.isActiveAndEnabled);

        private static Vector3 HeadOf(Bot bot) => bot.Body.body.HeadLink ? bot.Body.body.HeadLink.transform.position : bot.Body.transform.position + Vector3.up * 1.6f;

        // Nobody has eyes in the back of the head. Whoever looks right at him he notices, and so he does when it hurts.
        private static bool Notices(Bot bot, Prey one, float far)
        {
            var head = HeadOf(bot);
            var way = one.Eye - head;
            if (way.sqrMagnitude > far * far) return false;
            bool turned = Vector3.Angle(Vector3.ProjectOnPlane(bot.Body.transform.forward, Vector3.up), Vector3.ProjectOnPlane(way, Vector3.up)) < 85 || way.sqrMagnitude < 5 * 5;
            return (turned || bot.Body.brain.memory.TimeSinceHit < 1) && Sees(one.Eye, head) || Watches(one, head);
        }

        internal bool Aware(Bot bot, ulong id) => bot.Number == Boss ? spotted.TryGetValue(id, out float seen) && Time.timeSinceLevelLoad < seen + Follows : memory.TryGetValue((bot.Number, id), out var last) && Time.timeSinceLevelLoad < last.When + Remembers;
        internal void TrialForget() { spotted.Clear(); memory.Clear(); }
        // All three know of them.
        internal void TrialSpot(ulong id)
        {
            spotted[id] = Time.timeSinceLevelLoad;
            if (Preys != null) foreach (var one in Preys()) if (one.Id == id) foreach (var bot in Members) if (bot.Number != Boss) memory[(bot.Number, id)] = (one, Time.timeSinceLevelLoad);
        }

        private List<Prey> Known(Bot bot, float now)
        {
            var all = Preys?.Invoke().ToList();
            if (all == null) return new List<Prey>();
            var scout = Scout;
            foreach (ulong lost in spotted.Where(s => now > s.Value + Follows).Select(s => s.Key).ToArray())
            {
                spotted.Remove(lost);
                Debug.Log("[Bots] The Stalker has lost a player.");
            }
            if (bot == scout)
            {
                foreach (var one in all)
                {
                    if (!Notices(bot, one, Eyesight)) continue;
                    bool news = !spotted.ContainsKey(one.Id);
                    spotted[one.Id] = now;
                    if (!news) continue;
                    Spottings++;
                    Debug.Log($"[Bots] The Stalker has spotted a player {(one.Eye - HeadOf(bot)).magnitude:F0} m away.");
                }
                return all.Where(p => spotted.ContainsKey(p.Id)).ToList();
            }
            var known = new List<Prey>();
            var head = HeadOf(bot);
            foreach (var one in all)
            {
                var key = (bot.Number, one.Id);
                bool had = memory.TryGetValue(key, out var last) && now < last.When + Remembers;
                bool sees = Notices(bot, one, bot.Scope != null ? 110 : Eyesight);
                Bot teller = null;
                if (!sees)
                {
                    if (scout != null && Notices(scout, one, Eyesight)) teller = scout;
                    else if (bot.Fury != null) teller = Members.FirstOrDefault(m => m.Scope != null && m.Alive && m.Body.isActiveAndEnabled && Notices(m, one, 110));
                }
                bool told = teller != null;
                if (sees || told)
                {
                    if (told && !had) { Tips++; Debug.Log($"[Bots] {teller.Name} tells {bot.Name} where a player is, {(one.Eye - head).magnitude:F0} m away."); }
                    memory[key] = (one, now);
                    known.Add(one);
                }
                else if (had)
                {
                    // He looks where they were, and nobody is there.
                    if ((last.Who.Eye - head).sqrMagnitude < 40 * 40 && (last.Who.Eye - one.Eye).sqrMagnitude > 3 * 3 && Sees(last.Who.Eye, head)) memory.Remove(key);
                    else known.Add(last.Who);
                }
            }
            return known;
        }

        // He knows of nobody: on to the next room, or to where it rings or where somebody shoots.
        // Each of them looks on his own, in rooms of his own.
        private sealed class Quest { internal Vector3 Goal, Been; internal float At, From, Refused; }
        private readonly Dictionary<int, Quest> searches = new Dictionary<int, Quest>();
        internal int Prowled;
        private void Prowl(Bot bot, float now)
        {
            var mind = bot.Mind;
            var here = bot.Body.transform.position;
            if (!searches.TryGetValue(bot.Number, out var own)) searches[bot.Number] = own = new Quest { Goal = here };
            mind.Spray = mind.Cover = null;
            mind.Look = null;
            Wonder(new List<Bot> { bot }, now);
            var want = now < own.Refused ? null : Summoned ? summons : Curious ? noise : (Vector3?)null;
            if (want == own.Been) want = null;
            if (want is { } there)
            {
                if ((here - there).sqrMagnitude < 2.5f * 2.5f) { own.Been = there; want = null; if (Summoned) StopResponding(); }
                else if (!Reachable(here, there)) { own.Refused = now + 6; want = null; }
                else own.Goal = there;
            }
            bool stuck = now > own.From + 45;
            if (want == null && now >= own.At && ((here - own.Goal).sqrMagnitude < 2.5f * 2.5f || stuck || !Reachable(here, own.Goal)))
            {
                own.At = now + 1;
                if (!stuck) Rooms++;
                for (int i = 0; i < 6; i++)
                {
                    var near = rooms.Where(r => (r - here).sqrMagnitude > 25).OrderBy(r => (r - here).sqrMagnitude).Skip(random.Next(8)).FirstOrDefault();
                    if (near == default || !(Floor(near, 4) is { } spot) || !Reachable(here, spot)) continue;
                    own.Goal = spot;
                    own.From = now;
                    Prowled++;
                    break;
                }
            }
            mind.Goal = own.Goal;
            mind.Crouch = false;
            // To an alarm he runs.
            mind.Walk = !(want != null && Summoned);
        }
    }
}
