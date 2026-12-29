using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The Breakers are on the guards' side, but they do not wait until a guard is out of the way, and they kill civilians.
    // The game never lets anybody see a target on the own side, so they are told of a civilian here. Players come first.
    internal sealed partial class RaidBots
    {
        private const float CullSight = 35, CullWalk = 70;
        private static readonly AccessTools.FieldRef<SosigBrain, Threat> threatOf = AccessTools.FieldRefAccess<SosigBrain, Threat>("_mainThreat");
        private readonly Dictionary<Bot, Sosig> victims = new Dictionary<Bot, Sosig>();
        private readonly List<Sosig> civilians = new List<Sosig>();
        private float civiliansAt, cullAt;
        private Vector3? cull;
        internal int Victims;
        internal static int ShotsPast;

        internal static void StartBreakers(Harmony patch)
        {
            ShotsPast = 0;
            patch.Patch(AccessTools.Method(typeof(SosigBehavior), "FriendlyFireRaycast"), postfix: new HarmonyMethod(typeof(RaidBots), nameof(MindsFriend)));
        }

        // Whether this one holds his fire for the other. A Breaker only does for the squads.
        internal static bool Spares(Sosig shooter, Sosig other) =>
            other && other.team == shooter.team && (!Ruthless(shooter) || Of(other) != null);

        private static bool Ruthless(Sosig body) => Of(body)?.Mates?.Squad == Kind.Breaker;

        private static void MindsFriend(SosigBehavior __instance, SosigGun gun, ref bool __result)
        {
            if (!__result || !gun || !__instance.brain) return;
            var shooter = __instance.brain.sosig;
            if (!Ruthless(shooter)) return;
            if (!Physics.Raycast(gun.Muzzle.position, gun.Muzzle.forward, out var hit, 100, Singleton<AIManager>.I.friendlyFireLayerMask)) return;
            if (Spares(shooter, Owner(hit))) return;
            ShotsPast++;
            __result = false;
        }

        private static Sosig Owner(RaycastHit hit)
        {
            var link = hit.rigidbody ? hit.rigidbody.GetComponentInChildren<SosigLink>() : null;
            if (!link) link = hit.collider.GetComponentInParent<SosigLink>();
            return link && link.body ? link.body.sosig : null;
        }

        // The game knows it as something that can be shot at. One that just woke up or goes to sleep is not there for a moment.
        private static bool Real(Sosig body)
        {
            var manager = AISystem.Instance.EntityManager;
            return manager.Exists(body.AIEntity) && manager.HasComponent<CombatTargetableComp>(body.AIEntity);
        }

        internal static bool Civilian(Sosig body) => body && body.profile && body.profile.IsCivilian && body.body && !body.body.Dead &&
            body.isActiveAndEnabled && body.team == AIManager.Team.Hostile && Of(body) == null && Real(body) && !SosigNPCSpawner.All.Any(s => s && s.Sosig == body);

        private void Cull(List<Bot> up, float now)
        {
            var first = up[0].Body.transform.position;
            if (now >= civiliansAt)
            {
                civiliansAt = now + 1;
                civilians.Clear();
                var all = Singleton<AIManager>.I;
                if (all) civilians.AddRange(all.sosigs.Where(s => s && (s.transform.position - first).sqrMagnitude < CullWalk * CullWalk && Civilian(s)));
            }
            civilians.RemoveAll(c => !c || c.body.Dead || !c.isActiveAndEnabled || !Real(c));
            foreach (var bot in up)
            {
                var brain = bot.Body.brain;
                ref var threat = ref threatOf(brain);
                victims.TryGetValue(bot, out var victim);
                bool own = victim && threat.entity == victim.AIEntity;
                if (own && (victim.body.Dead || !Real(victim)))
                {
                    if (victim.body.Dead) { Victims++; Debug.Log($"[Bots] {bot.Name} is done with a civilian."); }
                    victims.Remove(bot);
                    threat = default;
                    own = false;
                    victim = null;
                }
                // A player he has seen, or a monster.
                if (!own && brain.HasMainThreat) { victims.Remove(bot); continue; }
                var head = bot.Body.body.HeadLink.transform.position;
                var next = civilians.Where(c => (c.transform.position - head).sqrMagnitude < CullSight * CullSight).OrderBy(c => (c.transform.position - head).sqrMagnitude - (c == victim ? 25 : 0))
                    .Take(3).FirstOrDefault(c => Sees(head, c.body.links[1].transform.position));
                if (next && Real(next))
                {
                    victims[bot] = next;
                    threat.Update(next.AIEntity, true, false);
                }
                else if (own) threat.Update(threat.entity, false, false);
            }
            if (now < cullAt) return;
            cullAt = now + 3;
            cull = null;
            foreach (var one in civilians.OrderBy(c => (c.transform.position - first).sqrMagnitude).Take(4))
                if (Floor(one.transform.position, 2) is { } spot && Reachable(first, spot)) { cull = spot; break; }
        }
    }
}
