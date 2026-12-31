using Footlong.AI;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // An enemy can aim at somebody whose body has just been removed. The game then fails in every frame before
    // it gets to choose another target, and that enemy stands still. Somebody without a body is no target.
    // Threat.GetPosition itself must stay unpatched: a patched method of a struct that returns a Vector3 writes
    // the answer over the struct here, and every enemy that saw somebody clearly forgot whom (0.30.0).
    internal static class LostTargets
    {
        private static bool said;

        internal static void Open(Harmony patches)
        {
            patches.Patch(AccessTools.Method(typeof(ThreatFilter), nameof(ThreatFilter.Include)), postfix: new HarmonyMethod(typeof(LostTargets), nameof(Choose)));
            patches.Patch(AccessTools.Method(typeof(Threat), nameof(Threat.IsValid)), postfix: new HarmonyMethod(typeof(LostTargets), nameof(Keep)));
            patches.Patch(AccessTools.Method(typeof(SosigBrain), nameof(SosigBrain.OnUpdate)), prefix: new HarmonyMethod(typeof(LostTargets), nameof(Look)));
        }

        // The fight asks where a target in sight is, before anything asks whether there still is one.
        // The squads do not see through a closed door either.
        private static void Look(SosigBrain __instance, ref Threat ____mainThreat)
        {
            if (____mainThreat.canSee && !There(AISystem.EM, ____mainThreat.entity)) ____mainThreat.canSee = false;
            if (____mainThreat.canSee && __instance.sosig && RaidBots.Of(__instance.sosig) != null && __instance.sosig.body.HeadLink && DoorFire.Shut(__instance.sosig.body.HeadLink.transform.position, ____mainThreat.GetPosition()))
            {
                ____mainThreat.canSee = false;
                if (DoorFire.Blind++ == 0) Debug.Log("[Doors] A closed door hides somebody from a boss.");
            }
        }

        private static void Choose(EntityManager __0, Entity __3, ref bool __result)
        {
            if (__result) __result = There(__0, __3);
        }

        private static void Keep(Threat __instance, ref bool __result)
        {
            if (__result) __result = There(AISystem.EM, __instance.entity);
        }

        private static bool There(EntityManager manager, Entity id)
        {
            if (manager.Exists(id) && manager.HasComponent<CombatTargetableComp>(id) && manager.GetComponentData<CombatTargetableComp>(id).TargetTransform) return true;
            if (!said) { said = true; Debug.Log("[Enemies] A target was gone. The enemy looks for another."); }
            return false;
        }
    }
}
