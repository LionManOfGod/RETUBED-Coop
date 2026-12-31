using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Somebody stands where the Berserker cannot walk to or cannot reach: on a table, a shelf or a ledge.
    // After a second he jumps at them.
    internal sealed partial class RaidBots
    {
        private const float LeapFar = 12, LeapPatience = 1, Crouches = .35f;
        internal static int Leaps, LeapHits;

        // While he hunts. True when he has something better to do than to stand there.
        private bool Leap(Bot bot, Prey prey, Vector3 here, Vector3? feet, float now)
        {
            var rage = bot.Fury;
            var mind = bot.Mind;
            var body = bot.Body.body;
            var legs = bot.Body.brain.Locomotor.nav;
            var chest = body.links[2] ? body.links[2].transform.position : here + Vector3.up;
            var gap = prey.Eye - chest;
            float flat = Vector3.ProjectOnPlane(gap, Vector3.up).magnitude;
            if (now >= rage.PathAt)
            {
                rage.PathAt = now + .4f;
                rage.NoWay = feet == null || !NavMesh.CalculatePath(here, feet.Value, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete;
            }
            bool reaches = Mathf.Abs(gap.y) < 1.3f && flat < Reach && Sees(prey.Eye, chest);
            bool stands = legs && legs.enabled && Vector3.ProjectOnPlane(legs.velocity, Vector3.up).magnitude < .6f;
            if (reaches || !rage.NoWay && !stands || !body.FullyInControl || now < rage.StunnedUntil || bot.Body.brain.Locomotor.IsOnNavMeshLink) { rage.CannotSince = -1; rage.Ledge = null; return false; }
            if (rage.CannotSince < 0) rage.CannotSince = now;
            if (now < rage.CannotSince + LeapPatience) return false;
            if (Jump(here, prey.Eye) is { } high)
            {
                rage.State = Rage.Leap;
                rage.CannotSince = -1;
                rage.Ledge = null;
                rage.Mark = prey.Id;
                rage.High = high;
                rage.To = Beside(here, prey.Eye);
                rage.LaunchAt = now + Crouches;
                rage.Rush = .1f;
                mind.Goal = here;
                mind.Look = prey.Eye;
                Leaps++;
                BotVoice.Hush(bot);
                BotVoice.Say(bot, "charge");
                Debug.Log($"[Bots] The Berserker cannot reach somebody {gap.magnitude:F1} m away, {gap.y:F1} m higher, no way={rage.NoWay}. He jumps {high:F1} m high.");
                return true;
            }
            // Not from here. Somewhere around them he can.
            if (now >= rage.LedgeAt)
            {
                rage.LedgeAt = now + 1.5f;
                rage.Ledge = null;
                for (int i = 0; i < 14; i++)
                {
                    var spot = prey.Eye + Quaternion.Euler(0, (float)random.NextDouble() * 360, 0) * Vector3.forward * Mathf.Lerp(1.5f, 8, (float)random.NextDouble()) + Vector3.down * 1.8f;
                    if (!(Floor(spot, 4) is { } floor) || (floor - here).sqrMagnitude < .5f || Jump(floor, prey.Eye) == null ||
                        !NavMesh.CalculatePath(here, floor, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    rage.Ledge = floor;
                    break;
                }
            }
            if (!(rage.Ledge is { } ledge)) return false;
            mind.Goal = ledge;
            mind.Look = null;
            return true;
        }

        // Where his feet are when his fists are at their chest, a little on his side.
        private static Vector3 Beside(Vector3 from, Vector3 eye) => eye + Vector3.down * 1.6f - Vector3.ProjectOnPlane(eye - from, Vector3.up).normalized * .5f;

        // How high the arc has to be. Null when something is in the way of all of them.
        private static float? Jump(Vector3 from, Vector3 eye)
        {
            var to = Beside(from, eye);
            if ((to - from).magnitude > LeapFar || to.y - from.y > 7) return null;
            foreach (float high in new[] { .5f, 1.1f, 1.8f, 2.8f })
            {
                const int Parts = 8;
                bool free = true;
                for (int i = 0; i < Parts && free; i++)
                {
                    var a = Arc(from, to, high, i / (float)Parts) + Vector3.up * 1.1f;
                    var b = Arc(from, to, high, (i + 1) / (float)Parts) + Vector3.up * 1.1f;
                    free = !Physics.SphereCastAll(a, i == 0 || i == Parts - 1 ? .1f : .3f, b - a, (b - a).magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(Solid);
                }
                if (free) return high;
            }
            return null;
        }

        // Every picture of a jump.
        private void Hop(Bot bot, float now)
        {
            var rage = bot.Fury;
            if (rage.State != Rage.Leap) return;
            var body = bot.Body.body;
            if (!body.FullyInControl) { Rest(bot, now, .8f, "he fell"); return; }
            if (!rage.Dives)
            {
                if (now < rage.LaunchAt) return;
                rage.From = bot.Body.transform.position;
                rage.DivesAt = now;
                rage.Lasts = Mathf.Clamp((rage.To - rage.From).magnitude / 11, .35f, .9f);
                rage.Dives = true;
                bot.Body.brain.Locomotor.nav.updatePosition = false;
            }
            // Whoever jumps aside in time is safe.
            if (rage.Prey is { } prey && prey.Id == rage.Mark) rage.To = Vector3.MoveTowards(rage.To, Beside(rage.From, prey.Eye), Time.deltaTime * 1.5f);
            float share = Mathf.Clamp01((now - rage.DivesAt) / rage.Lasts);
            var at = Arc(rage.From, rage.To, rage.High, share);
            bot.Body.transform.position = at;
            var core = body.CoreLink ? body.CoreLink.transform.position : at;
            if ((core - at).magnitude > 4) body.Teleport(core, at + Vector3.up);
            // A moment longer up there, or his body would not be there yet.
            if (now > rage.DivesAt + rage.Lasts + .25f) Rest(bot, now, .6f, "he jumped and missed");
        }
    }
}
