using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Whoever fights with the game's own head goes on shooting at the place where they last saw somebody, also when a
    // door has closed in between. The bots of the squads hold their fire until it is open, unless they can shoot it down. The game's own enemies stay
    // exactly as they are: the user wants it so.
    internal static class DoorFire
    {
        internal static int Held, Blind;
        private static readonly RaycastHit[] hits = new RaycastHit[32];

        internal static void Start(Harmony patch)
        {
            Held = Blind = 0;
            patch.Patch(AccessTools.Method(typeof(SosigBehavior), "FireGun"), prefix: new HarmonyMethod(typeof(DoorFire), nameof(May)));
        }

        private static bool May(SosigBrain ___brain, SosigGun gun, Vector3 aimPos)
        {
            if (!___brain || RaidBots.Of(___brain.sosig) == null || !gun || !gun.Muzzle || !Shut(gun.Muzzle.position, aimPos)) return true;
            // Somebody has just run through it. For a moment they shoot at the door.
            if (___brain.HasMainThreat && ___brain.MainThreat.TimeSinceSeen() < 2 && !Closed(gun.Muzzle.position, aimPos)) return true;
            if (Held++ == 0) Debug.Log("[Doors] A bot holds fire at a closed door.");
            return false;
        }

        // Any door that is not wide open.
        internal static bool Shut(Vector3 from, Vector3 to)
        {
            var way = to - from;
            int count = Physics.RaycastNonAlloc(from, way, hits, way.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!DoorSmash.Clear(hits[i].collider) && hits[i].collider.GetComponentInParent<Door>() is { } door && door && (!door.IsFullyOpen || DoorSmash.Is(door))) return true;
            return false;
        }

        internal static bool Closed(Vector3 from, Vector3 to)
        {
            var way = to - from;
            int count = Physics.RaycastNonAlloc(from, way, hits, way.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!DoorSmash.Clear(hits[i].collider) && hits[i].collider.GetComponentInParent<Door>() is { } door && door && !door.IsOpen && !((DoorDamage.On || DoorSmash.Burst != null) && DoorSmash.Breakable(door))) return true;
            return false;
        }
    }
}
