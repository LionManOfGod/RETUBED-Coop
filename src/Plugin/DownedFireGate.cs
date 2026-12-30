using System;
using Footlong;
using Footlong.AI;
using Unity.Entities;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Keep tracking and the physics controller running. Gate only local player actions.
    internal sealed class DownedFireGate : IDisposable
    {
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.downed");
        private static Player owner;
        private static bool blocked;
        private static float hostVisibleSince;
        internal static string State => $"{blocked}/{hostVisibleSince:F1}";

        private static Action scriptedDeath;
        private readonly FallRecovery fall = new FallRecovery();

        private static Dictionary<ulong,RemoteTarget> peers;

        public DownedFireGate(Player player, Dictionary<ulong,RemoteTarget> hostTargets, Action onDeath)
        {
            owner = player;
            peers = hostTargets;
            scriptedDeath = () =>
            {
                fall.Request(owner);
                onDeath();
            };
            void Prefix(Type type, string method, string handler) =>
                patch.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(DownedFireGate), handler));
            try
            {
                if (peers != null)
                {
                    patch.Patch(AccessTools.Method(typeof(ThreatFilter), nameof(ThreatFilter.Include)),
                        postfix: new HarmonyMethod(typeof(DownedFireGate), nameof(FilterCandidate)));
                    patch.Patch(AccessTools.Method(typeof(Threat), nameof(Threat.IsValid)),
                        postfix: new HarmonyMethod(typeof(DownedFireGate), nameof(FilterMemory)));
                }
                Prefix(typeof(Player), "Died", nameof(AllowDeath));
                Prefix(typeof(PneumaticStation), nameof(PneumaticStation.LeaveLeverPulled), nameof(AllowLever));
                Prefix(typeof(PneumaticStation), nameof(PneumaticStation.SummonContainer), nameof(AllowLever));
                Prefix(typeof(PlayerHitbox), nameof(PlayerHitbox.MeleeHit), nameof(Melee));
                Prefix(typeof(CloseDoorsWhenPlayerEnters), "OnTriggerEnter", nameof(LocalTrigger));
                Prefix(typeof(EventOnPlayerEnter), "OnTriggerEnter", nameof(LocalTrigger));
                Prefix(typeof(FirearmBase), nameof(FirearmBase.Fire), nameof(AllowShot));
                Prefix(typeof(InteractionHand), "Grab", nameof(AllowGrab));
                Prefix(typeof(InteractionHand), nameof(InteractionHand.DistanceGrab), nameof(AllowGrab));
                Prefix(typeof(LocomotionController), "Update", nameof(AllowInput));
                Prefix(typeof(LocomotionController), "FixedUpdate", nameof(AllowTravel));
            }
            catch { Dispose(); throw; }
        }

        // Native sight queries include recent observations. Also invalidate an already
        // selected threat when there is no other candidate to replace it.
        private static bool Eligible(Entity id, float seen = float.PositiveInfinity)
        {
            if (peers == null) return true;
            if ((blocked || seen < hostVisibleSince) && owner && owner.AIEntity == id) return false;
            foreach (var peer in peers.Values)
                if (peer.Id == id) return peer.Active && seen >= peer.VisibleSince;
            return true;
        }

        private static void FilterCandidate(Entity __3, ref bool __result)
        {
            if (__result) __result = Eligible(__3);
        }

        private static void FilterMemory(Threat __instance, ref bool __result)
        {
            if (__result) __result = Eligible(__instance.entity, __instance.lastSeenTime);
        }

        private static bool LocalTrigger(Collider __0) => !__0 || !__0.GetComponent<RemoteHitbox>();

        private static bool Melee(PlayerHitbox __instance, Footlong.Damage.DamageSummary __0)
        {
            if (__instance is not RemoteHitbox remote) return true;
            remote.ReceiveMelee(__0);
            return false;
        }

        private static bool AllowDeath(Player __instance)
        {
            if (!owner || owner != __instance) return true;
            __instance.SetHealth(1);
            scriptedDeath();
            return false;
        }

        public void Set(Life phase, bool keeps = false)
        {
            if (blocked && phase == Life.Standing) hostVisibleSince = Time.timeSinceLevelLoad;
            blocked = phase != Life.Standing;
            if (!owner) return;
            // Do not teleport during the native character physics callback.
            fall.Resolve(owner);
            if (!blocked)
            {
                fall.Record(owner);
                return;
            }
            if (owner.CharacterController) owner.CharacterController.SetMoveVector(Vector3.zero);
            // Out of the raid alive: what is in these hands goes home.
            if (keeps) return;
            LetFall(owner.LeftInteractionHand);
            LetFall(owner.RightInteractionHand);
            // A strapped item would fly back to its holster. It lies there until its owner stands again.
            fallenItems.RemoveAll(i => !i || !i.IsHarnessed);
            foreach (var item in fallenItems) item.suppressReharness.Set(.5f);
        }

        // Everybody leaves. Strapped things that lie beside a downed player go along.
        internal void Gather()
        {
            foreach (var item in fallenItems.ToArray())
                if (item && item.IsHarnessed && !item.IsInStorage && !item.interactable.IsBeingHeld) item.HarnessedTo.Store(item, false);
        }

        private readonly List<Storable> fallenItems = new List<Storable>();
        internal static int Fell;

        private void LetFall(InteractionHand hand)
        {
            if (!hand || !hand.IsHoldingSomething) return;
            var held = hand.HoldingInteractable;
            string name = held ? held.name : "something";
            foreach (var item in new[] { held, held ? held.Root : null })
                if (item && item.GetComponent<Storable>() is Storable storable && storable && !fallenItems.Contains(storable)) fallenItems.Add(storable);
            Release(hand);
            Fell++;
            Debug.Log($"[Down] Dropped {name}.");
        }

        internal static void Release(InteractionHand hand)
        {
            if (!hand || !hand.IsHoldingSomething) return;
            WithHandCollider(hand, () => hand.ForceDrop());
        }

        internal static void WithHandCollider(InteractionHand hand, System.Action action)
        {
            // A desktop glove can exist without an initialized physics body.
            // Skip only the hand collider reset in that case, keeping native drop events.
            var collider = hand ? hand.collider : null;
            if (!collider || AccessTools.Field(typeof(HandCollider), "rigidbody").GetValue(collider) is Rigidbody body && body)
            {
                action();
                return;
            }
            try { hand.collider = null; action(); }
            finally { hand.collider = collider; }
        }

        // Gate player input only. A tube already in flight must finish.
        private static bool AllowLever() => !blocked || !owner;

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
            hostVisibleSince = 0;
            scriptedDeath = null;
            owner = null;
            peers = null;
            patch.UnpatchSelf();
        }
    }
}
