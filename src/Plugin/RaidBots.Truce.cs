using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    // The squads fight each other and the guards, but in a raid they did so before any player came near: after three
    // minutes only the Timmies were left. So a squad belongs to the guards' side until a player is close to it.
    // Then everybody is its enemy again, and players still walk into fights between squads.
    internal sealed partial class RaidBots
    {
        private const float Meets = 50, Parts = 70;
        internal bool Truce { get; private set; }
        internal int Truces;
        private float truceAt;

        private void Side(float now)
        {
            if (now < truceAt) return;
            truceAt = now + .5f;
            if (Preys == null) return;
            var up = Members.Where(m => m.Alive && m.Body).ToList();
            if (up.Count == 0) return;
            float nearest = float.MaxValue;
            foreach (var prey in Preys()) foreach (var bot in up) nearest = Mathf.Min(nearest, (prey.Eye - bot.Body.transform.position).sqrMagnitude);
            bool truce = nearest > (Truce ? Meets * Meets : Parts * Parts);
            var team = truce ? AIManager.Team.Hostile : Team;
            // Whoever joined or woke up since gets it too.
            foreach (var bot in up)
            {
                if (bot.Body.team == team) continue;
                var manager = AISystem.Instance.EntityManager;
                var self = bot.Body.AIEntity;
                if (!manager.Exists(self) || !manager.HasComponent<AITeam>(self)) continue;
                bot.Body.team = team;
                manager.SetComponentData(self, new AITeam { Team = (int)team });
            }
            if (truce == Truce) return;
            Truce = truce;
            if (truce) Truces++;
            Debug.Log($"[Bots] {They} {(truce ? "leave the others alone, nobody is near" : $"fight everybody, a player is {Mathf.Sqrt(nearest):F0} m away")}.");
        }
    }
}
