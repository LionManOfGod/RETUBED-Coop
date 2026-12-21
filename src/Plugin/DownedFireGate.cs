using System;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Keep tracking and the physics controller running. Gate only local player actions.
    internal sealed class DownedFireGate : IDisposable
    {
        private readonly Harmony patch = new Harmony("org.retubed.coop.downed");
        private static Player owner;
        private static bool blocked;

        public DownedFireGate(Player player)
        {
            owner = player;
            void Prefix(Type type, string method, string handler) =>
                patch.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(DownedFireGate), handler));
            try
            {
                Prefix(typeof(FirearmBase), nameof(FirearmBase.Fire), nameof(AllowShot));
                Prefix(typeof(InteractionHand), "Grab", nameof(AllowGrab));
                Prefix(typeof(InteractionHand), nameof(InteractionHand.DistanceGrab), nameof(AllowGrab));
                Prefix(typeof(LocomotionController), "Update", nameof(AllowInput));
                Prefix(typeof(LocomotionController), "FixedUpdate", nameof(AllowTravel));
            }
            catch { Dispose(); throw; }
        }

        public void Set(Life phase)
        {
            blocked = phase != Life.Standing;
            if (!blocked || !owner) return;
            if (owner.CharacterController) owner.CharacterController.SetMoveVector(Vector3.zero);
            Release(owner.LeftInteractionHand);
            Release(owner.RightInteractionHand);
        }

        internal static void Release(InteractionHand hand)
        {
            if (!hand || !hand.IsHoldingSomething) return;
            // A desktop glove can exist without an initialized physics body.
            // Skip only the hand collider reset in that case, keeping native drop events.
            var collider = hand.collider;
            if (!collider || AccessTools.Field(typeof(HandCollider), "rigidbody").GetValue(collider) is Rigidbody body && body)
            {
                hand.ForceDrop();
                return;
            }
            try { hand.collider = null; hand.ForceDrop(); }
            finally { hand.collider = collider; }
        }

        private static bool AllowGrab(InteractionHand __instance) =>
            !blocked || !owner || (__instance != owner.LeftInteractionHand && __instance != owner.RightInteractionHand);

        private static bool AllowInput(LocomotionController __instance, TeleportArc ___teleporter, ref bool ___oldInput)
        {
            if (!blocked || !owner || __instance != owner.LocomotionController) return true;
            // A teleport completes on release. Cancel its pending edge across a revive.
            ___oldInput = false;
            if (___teleporter) ___teleporter.state = TeleportArc.TeleportStates.Off;
            return false;
        }

        private static bool AllowTravel(LocomotionController __instance, ref float ___m_curArmSwingerImpetus)
        {
            if (!blocked || !owner || __instance != owner.LocomotionController) return true;
            ___m_curArmSwingerImpetus = 0;
            if (owner.CharacterController) owner.CharacterController.SetMoveVector(Vector3.zero);
            return false;
        }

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
