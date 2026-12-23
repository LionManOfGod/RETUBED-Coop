using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The flag overlay follows its host through travel until session teardown.
    internal sealed class HostMerchantFlags : IDisposable
    {
        private static HostMerchantFlags active;
        private readonly Dictionary<ExternalReference,int> values = new();
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.trial.hostmerchantflags");
        [ThreadStatic] private static bool nativeRoot;
        private object preparation;
        private bool initialized;

        private readonly PoseSession session;
        internal HostMerchantFlags(PoseSession session)
        {
            if (active != null || !HubShopRuntime.Authorized(session,true))
                throw new InvalidOperationException("Expected the active co-op shop host.");
            this.session = session;
            try
            {
                var redirect = new HarmonyMethod(typeof(HostMerchantFlags),nameof(RouteFlags));
                patch.Patch(AccessTools.Method(typeof(FlagManager),nameof(FlagManager.GetFlagValue)),transpiler:redirect);
                patch.Patch(AccessTools.Method(typeof(FlagManager),nameof(FlagManager.SetFlagValue)),transpiler:redirect);
                patch.Patch(AccessTools.Method(typeof(Store),"Start"),
                    transpiler:new HarmonyMethod(typeof(HostMerchantFlags),nameof(RouteRoot)));
                active = this;
            }
            catch { patch.UnpatchSelf(); throw; }
        }

        internal static bool Merchant(ExternalReference key) => CampaignTravel.RoomBit(key.RefId) is 2u or 4u or 8u or 16u;
        internal static bool Preserve(ExternalReference key) => !OwnSaves.Active && active?.initialized == true && Merchant(key);

        // CampaignOrders.TryPrepareHub calls this with the very same pending
        // instance used by Open. No bootstrapping from current solo progress.
        internal void Prepare(object pending,Dictionary<ExternalReference,int> saved)
        {
            if (active != this || !HubShopRuntime.Authorized(session,true))
                throw new InvalidOperationException("Stale host shop preparation.");
            if (ReferenceEquals(preparation,pending)) return;
            preparation = pending;
            values.Clear();
            if (saved != null)
                foreach (var p in saved) if (Merchant(p.Key)) values.Add(p.Key,p.Value);
            initialized = true;
        }

        internal static Dictionary<ExternalReference,int> Capture(Dictionary<ExternalReference,int> copy)
        {
            if (OwnSaves.Active || active?.initialized != true) return copy;
            foreach (var id in copy.Keys.Where(Merchant).ToArray()) copy.Remove(id);
            foreach (var pair in active.values) copy.Add(pair.Key,pair.Value);
            return copy;
        }

        internal Action<HubManager> BeforeProjection { get; set; }
        private HubNpc.HostShops projection;
        internal bool PrepareMerchants(HubManager hub)
        {
            if (active != this || !hub || !HubShopRuntime.Authorized(session,true)) return false;
            if (projection == null)
            {
                var shops = Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(s => s && s.gameObject.scene == hub.gameObject.scene).ToArray();
                if (shops.Length < 4 || shops.Any(s => !HostShopLifetime.Ready(s))) return false;
                if (Object.FindObjectsByType<StoreCheckOut>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Any(t => t && t.gameObject.scene == hub.gameObject.scene && !HostShopLifetime.Idle(t))) return false;
                if (Object.FindObjectsByType<StoreBox>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Any(b => b && b.gameObject.scene == hub.gameObject.scene && b.Purchasable && !b.Purchased &&
                        (!b.store || !b.TryGetComponent<Interactable>(out var item) ||
                         item.IsBeingHeldOrJointedBodyIsHeld || item.IsCompoundBody))) return false;
                var inspect = BeforeProjection;
                BeforeProjection = null;
                if (inspect != null && !HubShopRuntime.TrialSession(session,true))
                    throw new InvalidOperationException("Shop inspection is restricted to a disposable trial.");
                inspect?.Invoke(hub);
                var view = new HubNpc.HostShops(session,hub);
                if (!HostShopLifetime.Bind(view,hub.gameObject.scene.handle))
                    throw new InvalidOperationException("Overlapping host Hub scopes.");
                projection = view;
            }
            return projection.Apply(Visibility());
        }

        internal void LeaveHub()
        {
            if (projection == null) return;
            var old = projection;
            projection = null;
            if (HubShopRuntime.IsBound(old)) HostShopLifetime.Retire();
        }

        internal uint Visibility()
        {
            uint mask = 0, seen = 0;
            // On a player's own save the native flags are the only copy.
            var values = OwnSaves.Active ? CampaignOrders.LiveFlags().Flags : this.values;
            foreach (var flag in ContentLoadManager.GetAssetsOfType<FacilityFlagDef>())
            {
                if (!flag || !Merchant(flag.RefId)) continue;
                uint bit = CampaignTravel.RoomBit(flag.RefId.RefId);
                if ((seen & bit) != 0) throw new InvalidOperationException("Duplicate merchant flag.");
                seen |= bit;
                int value = values.TryGetValue(flag.RefId,out int saved) ? saved : flag.InitialValue;
                if (Mathf.Clamp(value,flag.MinValue,flag.MaxValue) >= 2) mask |= bit;
            }
            if (!initialized || seen != 30u) throw new InvalidOperationException("Incomplete merchant decisions.");
            return mask;
        }

        private static bool Routed(FacilityFlagDef flag) => !nativeRoot && flag && Preserve(flag.RefId);
        private static Dictionary<ExternalReference,int> Resolve(FlagManager.FlagsSaveData data,FacilityFlagDef flag) =>
            Routed(flag) ? active.values : data.Flags;

        // Preserve clamping, campaign overrides, allowDecrement, FlagUpdated
        // and EventTracker. Skip only SetDirtyAndSave on the private branch.
        private static IEnumerable<CodeInstruction> RouteFlags(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var flags = AccessTools.PropertyGetter(typeof(FlagManager.FlagsSaveData),"Flags");
            var save = AccessTools.DeclaredMethod(typeof(Footlong.Save.VersionedJsonSaveComponent),"SetDirtyAndSave",Type.EmptyTypes);
            int dictionaries = 0, writes = 0;
            foreach (var op in instructions)
            {
                if (op.Calls(flags))
                {
                    dictionaries++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                    yield return CodeInstruction.Call(typeof(HostMerchantFlags),nameof(Resolve));
                    continue;
                }
                if (op.Calls(save))
                {
                    writes++;
                    var native = generator.DefineLabel();
                    var resume = generator.DefineLabel();
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                    yield return CodeInstruction.Call(typeof(HostMerchantFlags),nameof(Routed));
                    yield return new CodeInstruction(OpCodes.Brfalse,native);
                    yield return new CodeInstruction(OpCodes.Pop);
                    yield return new CodeInstruction(OpCodes.Br,resume);
                    op.labels.Add(native);
                    yield return op;
                    var nop = new CodeInstruction(OpCodes.Nop);
                    nop.labels.Add(resume);
                    yield return nop;
                    continue;
                }
                yield return op;
            }
            bool setter = original.Name == nameof(FlagManager.SetFlagValue);
            if (dictionaries != (setter ? 2 : 1) || writes != (setter ? 1 : 0))
                throw new InvalidOperationException($"Changed native flag path in {original.Name}, reads={dictionaries} saves={writes}.");
        }

        // A returning Hub still has the session flag overlay. First let the
        // native store take its original solo branch. Reconcile separately.
        private static int ReadRoot(FacilityFlagDef flag,Store shop)
        {
            var hub = Object.FindFirstObjectByType<HubManager>(FindObjectsInactive.Include);
            if (!hub || !shop || hub.gameObject.scene != shop.gameObject.scene)
                return FlagManager.GetFlagValue(flag);
            if (!flag || !Merchant(flag.RefId)) return FlagManager.GetFlagValue(flag);
            bool before = nativeRoot;
            nativeRoot = true;
            try { return FlagManager.GetFlagValue(flag); }
            finally { nativeRoot = before; }
        }

        private static IEnumerable<CodeInstruction> RouteRoot(IEnumerable<CodeInstruction> instructions)
        {
            var get = AccessTools.Method(typeof(FlagManager),nameof(FlagManager.GetFlagValue));
            int count = 0;
            foreach (var op in instructions)
            {
                if (!op.Calls(get)) { yield return op; continue; }
                count++;
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                yield return CodeInstruction.Call(typeof(HostMerchantFlags),nameof(ReadRoot));
            }
            if (count != 1) throw new InvalidOperationException("Changed native shop startup.");
        }

        public void Dispose()
        {
            if (active != this) return;
            try { LeaveHub(); }
            finally
            {
                active = null;
                values.Clear();
                preparation = null;
                patch.UnpatchSelf();
            }
        }
    }
}
