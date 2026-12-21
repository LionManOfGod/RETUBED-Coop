using System;
using Footlong;
using HarmonyLib;

namespace RetubedCoop
{
    // Only interrupt shots from the local player's hands. NPCs have separate weapon logic.
    internal sealed class DownedFireGate : IDisposable
    {
        private readonly Harmony patch = new Harmony("org.retubed.coop.downed");
        private static Player owner;
        private static bool blocked;

        public DownedFireGate(Player player)
        {
            owner = player;
            patch.Patch(AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.Fire)),
                prefix: new HarmonyMethod(typeof(DownedFireGate), nameof(AllowShot)));
        }

        public void Set(Life phase) => blocked = phase != Life.Standing;

        private static bool AllowShot(FirearmBase __instance)
        {
            if (!blocked || !owner) return true;
            return (!owner.LeftInteractionHand || HeldGunView.Held(owner.LeftInteractionHand) != __instance) &&
                (!owner.RightInteractionHand || HeldGunView.Held(owner.RightInteractionHand) != __instance);
        }

        public void Dispose()
        {
            blocked = false;
            owner = null;
            patch.UnpatchSelf();
        }
    }
}
