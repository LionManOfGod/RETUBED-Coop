using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Switches enemies far from every player off and on again. An agent that is switched off forgets its way,
    // while the game remembers where it last sent it and does not send it there twice. They stood still for good.
    internal static class EnemyRest
    {
        private static readonly System.Reflection.MethodInfo onLink = AccessTools.PropertySetter(typeof(SosigLocomotor), nameof(SosigLocomotor.IsOnNavMeshLink)),
            link = AccessTools.PropertySetter(typeof(SosigLocomotor), nameof(SosigLocomotor.OnNavMeshLink)),
            linkMore = AccessTools.PropertySetter(typeof(SosigLocomotor), nameof(SosigLocomotor.OnNavMeshLinkExt));
        internal static int Woken;
        private sealed class Range { internal float Metres; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Component, Range> ranges = new System.Runtime.CompilerServices.ConditionalWeakTable<Component, Range>();

        internal static void Sleep(GameObject thing)
        {
            var legs = thing.GetComponentInChildren<SosigLocomotor>();
            // In a doorway or on a ladder it would go on from a place that it no longer knows.
            if (legs && legs.IsOnNavMeshLink && legs.nav is { } nav && nav)
            {
                var at = legs.transform.position;
                if (nav.enabled && nav.isOnNavMesh) { nav.CompleteOffMeshLink(); nav.Warp(at); }
                onLink.Invoke(legs, new object[] { false });
                link.Invoke(legs, new object[] { null });
                linkMore.Invoke(legs, new object[] { null });
            }
            thing.SetActive(false);
            Noticed(thing, false);
        }

        // The game goes on seeing a body that is switched off. Others stood before it and stared, for good.
        private static void Noticed(GameObject thing, bool can)
        {
            Component body = thing.GetComponent<Sosig>();
            if (!body) body = thing.GetComponentInChildren<Weenie>(true);
            var self = body is Sosig sosig ? sosig.AIEntity : body is Weenie robot ? robot.AIEntity : Unity.Entities.Entity.Null;
            if (self == Unity.Entities.Entity.Null) return;
            var all = AISystem.EM;
            if (!all.Exists(self) || !all.HasComponent<AIEntity>(self)) return;
            var entry = all.GetComponentData<AIEntity>(self);
            if (!can)
            {
                if (entry.MaxPerceivedRange <= 0) return;
                ranges.Remove(body);
                ranges.Add(body, new Range { Metres = entry.MaxPerceivedRange });
                entry.MaxPerceivedRange = 0;
            }
            else if (ranges.TryGetValue(body, out var before)) entry.MaxPerceivedRange = before.Metres;
            else return;
            all.SetComponentData(self, entry);
        }

        internal static void Wake(GameObject thing)
        {
            thing.SetActive(true);
            Noticed(thing, true);
            var legs = thing.GetComponentInChildren<SosigLocomotor>();
            if (!legs || !(legs.nav is { } nav) || !nav) return;
            // As after a fall: the game turns it on in the next picture and sends it on its way again.
            nav.enabled = false;
            Woken++;
        }
    }
}
