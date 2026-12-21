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

        private static Action scriptedDeath;
        private Vector3? grounded;
        private bool recoverFall;

        public DownedFireGate(Player player, Action onDeath)
        {
            owner = player;
            scriptedDeath = () =>
            {
                if (owner.CharacterController && !owner.CharacterController.IsGrounded) recoverFall = true;
                onDeath();
            };
            void Prefix(Type type, string method, string handler) =>
                patch.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(DownedFireGate), handler));
            try
            {
                Prefix(typeof(Player), "Died", nameof(AllowDeath));
                Prefix(typeof(FirearmBase), nameof(FirearmBase.Fire), nameof(AllowShot));
                Prefix(typeof(InteractionHand), "Grab", nameof(AllowGrab));
                Prefix(typeof(InteractionHand), nameof(InteractionHand.DistanceGrab), nameof(AllowGrab));
                Prefix(typeof(LocomotionController), "Update", nameof(AllowInput));
                Prefix(typeof(LocomotionController), "FixedUpdate", nameof(AllowTravel));
            }
            catch { Dispose(); throw; }
        }

        private static bool AllowDeath(Player __instance)
        {
            if (!owner || owner != __instance) return true;
            __instance.SetHealth(1);
            scriptedDeath();
            return false;
        }

        public void Set(Life phase)
        {
            blocked = phase != Life.Standing;
            if (!owner) return;
            // Do not teleport during the native character physics callback.
            if (recoverFall)
            {
                recoverFall = false;
                if (grounded.HasValue && owner.transform.position.y < grounded.Value.y - .5f)
                    owner.Teleport(grounded.Value, owner.transform.forward);
            }
            if (!blocked)
            {
                if (owner.CharacterController && owner.CharacterController.IsGrounded)
                    grounded = owner.transform.position;
                return;
            }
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
            scriptedDeath = null;
            owner = null;
            patch.UnpatchSelf();
        }
    }
}
