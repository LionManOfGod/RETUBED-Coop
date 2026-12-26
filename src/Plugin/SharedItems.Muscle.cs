using System.Collections.Generic;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private static SharedItems muscleHost;
        private Harmony muscleHooks;

        private void BindStrength()
        {
            muscleHooks = new Harmony("lionmanofgod.coop.strength");
            try
            {
                var route = new HarmonyMethod(typeof(SharedItems),nameof(RouteMelee));
                muscleHooks.Patch(AccessTools.Method(typeof(MeleeWeapon),"OnCollisionEnter"),transpiler:route);
                Jumps.Keep(muscleHooks,AccessTools.Method(typeof(MeleeWeapon),"OnCollisionEnter"));
                muscleHooks.Patch(AccessTools.Method(typeof(MeleeWeapon),"GetBluntDamageMultiplier"),transpiler:route);
                muscleHooks.Patch(AccessTools.Method(typeof(MeleeWeapon),nameof(MeleeWeapon.GetCutEffectivenessMultiplier)),transpiler:route);
                muscleHooks.Patch(AccessTools.Method(typeof(MeleeWeapon),nameof(MeleeWeapon.IsBeingUsedByPlayer)),
                    postfix:new HarmonyMethod(typeof(SharedItems),nameof(Used)));
                muscleHooks.Patch(AccessTools.Method(typeof(MeleeWeapon),nameof(MeleeWeapon.GetDamageSource)),
                    postfix:new HarmonyMethod(typeof(SharedItems),nameof(CreditMelee)));
                muscleHooks.Patch(AccessTools.Method(typeof(InVentO),"ThrowTriggerEnter"),
                    prefix:new HarmonyMethod(typeof(SharedItems),nameof(KeepGuestItem)));
                muscleHooks.Patch(AccessTools.Method(typeof(Throwable),"Grabbed"),
                    postfix:new HarmonyMethod(typeof(SharedItems),nameof(EndFlight)));
                muscleHost = this;
            }
            catch { muscleHooks.UnpatchSelf(); throw; }
        }

        // Match Throwable.IsStationary. Check outside the contact callback so a
        // collision that stops the weapon still receives the thrower's credit.
        private static bool AtRest(Rigidbody rb) => !rb || rb.isKinematic || rb.IsSleeping() ||
            rb.linearVelocity.sqrMagnitude + rb.angularVelocity.sqrMagnitude < .1f;

        private static void EndFlight(Throwable __instance)
        {
            if (muscleHost == null) return;
            var item = Primary(__instance.interactable);
            if (item && muscleHost.bodies.TryGetValue(item,out var body)) body.Thrower = null;
        }

        private static RemoteTarget MeleeHolder(MeleeWeapon weapon)
        {
            var host = muscleHost;
            if (host == null || !weapon) return null;
            var item = Primary(weapon.Interactable);
            if (!item || item.Root.IsBeingHeld || !host.bodies.TryGetValue(item,out var body) ||
                body.Lease.Stored || body.Suspended) return null;
            if (!body.Driven)
            {
                var source = body.Thrower;
                return body.Lease.Owner == 0 && source != null && source.Active && source.Member.Connected &&
                    item.Rigidbody && !item.Rigidbody.isKinematic ? source : null;
            }
            if (!host.targets.TryGetValue(body.Lease.Owner,out var target) || !target.Active) return null;
            return target;
        }

        private static void Used(MeleeWeapon __instance, ref bool __result) =>
            __result |= MeleeHolder(__instance) != null;

        private static void CreditMelee(MeleeWeapon __instance, ref DamageSource __result)
        {
            var holder = MeleeHolder(__instance);
            if (holder != null) __result.entity = holder.Id;
        }

        // The guest drives a kinematic host body with MovePosition. Allow its
        // native contact handler without changing physics on the actual body.
        private static bool IgnoreKinematic(Rigidbody body, MeleeWeapon weapon) =>
            body.isKinematic && MeleeHolder(weapon) == null;

        private static bool ReadStrength(IStatusEffectCollection effects, StatusEffectDef def,
            out StatusEffect effect, MeleeWeapon weapon)
        {
            var holder = MeleeHolder(weapon);
            if (holder == null || def != CommonStatusEffects.MuscleMeat)
                return effects.TryGetStatusEffect(def,out effect);
            effect = null;
            return muscleHost.patients.TryGetValue(holder.Member,out var patient) &&
                patient.Effects.TryGetStatusEffect(def,out effect);
        }

        private static IEnumerable<CodeInstruction> RouteMelee(IEnumerable<CodeInstruction> instructions)
        {
            var kinematic = AccessTools.PropertyGetter(typeof(Rigidbody),nameof(Rigidbody.isKinematic));
            var lookup = AccessTools.Method(typeof(IStatusEffectCollection),nameof(IStatusEffectCollection.TryGetStatusEffect));
            int edits = 0;
            foreach (var op in instructions)
            {
                if (!op.Calls(kinematic) && !op.Calls(lookup)) { yield return op; continue; }
                edits++;
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                yield return CodeInstruction.Call(typeof(SharedItems),op.Calls(kinematic) ? nameof(IgnoreKinematic) : nameof(ReadStrength));
            }
            if (edits != 1) throw new System.InvalidOperationException("Unknown melee collision or status path.");
        }

        internal static Vector3 ReleaseVelocity(Vector3 measured, float muscle) =>
            Vector3.ClampMagnitude(measured,8f) * Mathf.Sqrt(Mathf.Max(1f,muscle));

        // The Hub inventory swallows anything that enters it unheld. A guest's
        // grip is not a native one, so the host would take the item from them.
        private static bool KeepGuestItem(Collider __0)
        {
            if (muscleHost == null || !__0.attachedRigidbody || !__0.attachedRigidbody.TryGetComponent<Interactable>(out var item) ||
                !muscleHost.bodies.TryGetValue(item, out var body)) return true;
            return body.Thrower == null && (body.Lease.Owner == 0 || body.Lease.Owner == muscleHost.session.LocalId);
        }
    }
}
