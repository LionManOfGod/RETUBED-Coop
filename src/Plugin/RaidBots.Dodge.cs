using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // The Stalker, the Sniper and the Berserker follow their own plans, so the game never makes them dodge. The other squads dodge by the game's rules.
    internal sealed partial class RaidBots
    {
        // The same as the game: a gun that points roughly at him.
        private const float Aimed = 45;
        // For tests: who stepped aside, and what he was doing.
        internal static System.Action<Bot, string> Stepped;

        private void Sidestep(Bot bot, float now)
        {
            if (!bot.Alive || now < bot.StepAt || Preys == null) return;
            var body = bot.Body.body;
            var legs = bot.Body.brain.Locomotor;
            if (!body.FullyInControl || body.Concussed || !legs.nav || !legs.nav.enabled || !legs.nav.isOnNavMesh || legs.IsOnNavMeshLink) return;
            string doing;
            Vector2 rest;
            if (bot.Fury is { } rage)
            {
                // Only on foot. A charge and a torpedo stay straight.
                if (rage.State != Rage.Hunt || now < rage.StunnedUntil) return;
                doing = "hunts";
                rest = new Vector2(3, 6);
            }
            else if (bot.Scope is { } scope)
            {
                // He holds still for a shot. That is the moment to hit him.
                if (scope.Why == "aims") return;
                doing = scope.Why;
                rest = new Vector2(1, 2.5f);
            }
            else
            {
                if (Hunting == Hunt.Follow || now < bot.SlashAt + Slashing) return;
                doing = Hunting.ToString();
                rest = new Vector2(.7f, 1.8f);
            }
            var chest = body.CoreLink.transform.position;
            var head = body.HeadLink ? body.HeadLink.transform.position : chest;
            foreach (var prey in Preys())
            {
                if (!Points(prey.Body, chest)) continue;
                var way = Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up);
                // Up close he fights.
                if (way.magnitude is < 2.5f or > 70 || !Sees(prey.Eye, head)) continue;
                var side = Vector3.Cross(Vector3.up, way.normalized) * (random.Next(2) == 0 ? 1 : -1);
                var here = legs.nav.nextPosition;
                if (NavMesh.Raycast(here, here + side * 1.3f, out _, NavMesh.AllAreas))
                {
                    side = -side;
                    if (NavMesh.Raycast(here, here + side * 1.3f, out _, NavMesh.AllAreas)) return;
                }
                bot.StepAt = now + Mathf.Lerp(rest.x, rest.y, (float)random.NextDouble());
                bot.Mind.StepAside(side);
                Stepped?.Invoke(bot, doing);
                return;
            }
        }

        private static bool Points(Unity.Entities.Entity who, Vector3 at)
        {
            var manager = AISystem.EM;
            return who != default && manager.Exists(who) && manager.HasComponent<ArmedComp>(who) && manager.GetComponentData<ArmedComp>(who).IsAimingFirearmAt(at, Aimed);
        }
    }
}
