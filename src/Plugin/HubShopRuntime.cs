using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RetubedCoop
{
    // Install once during disposable pair Awake, before the initial Hub.
    // This is separate from the shorter SharedStores checkout patch lifetime.
    internal static class HubShopRuntime
    {
        private static readonly Dictionary<Store,int> busy = new();
        private static readonly HashSet<Store> failed = new();
        private static readonly HashSet<Store> started = new();
        private static readonly AccessTools.FieldRef<StoreCheckOut,bool> Scanning =
            AccessTools.FieldRefAccess<StoreCheckOut,bool>("scanning");
        private static readonly AccessTools.FieldRef<StoreCheckOut,int> Display =
            AccessTools.FieldRefAccess<StoreCheckOut,int>("_prevMoneyDisplay");
        private static HubNpc.ShopProjection bound;
        private static bool retiring, commerceReady, host;
        internal static uint? NativeVisibility(HubManager hub) => HubNpc.ShopProjection.NativeVisibility(hub);
        internal static bool IsBound(HubNpc.ShopProjection scope) => ReferenceEquals(scope,bound);
        internal static void VerifyGuards(Store shop)
        {
            if (bound == null || retiring || Faulted) throw new InvalidOperationException("Missing shop projection.");
            bound.VerifyGuards(shop);
        }
        internal static bool Installed(bool role) => patch != null && host == role;
        internal static bool AllowsCheckout(Store shop) => !host || bound?.Owns(shop) != true ||
            (ReadyForSales && bound.CanSell(shop));
        internal static bool ReadyForSales => host && bound != null && commerceReady && !retiring && !Faulted;
        internal static void AdmitSales()
        {
            if (!host || bound == null || retiring || Faulted) throw new InvalidOperationException("Cannot admit an inactive host store.");
            commerceReady = true;
        }
        internal static bool Pending => retiring;
        internal static bool Faulted { get; private set; }
        internal static void MerchantLost() { Faulted = true; commerceReady = false; }
        private static int scene;
        private static Harmony patch;

        internal static void Install(bool isHost)
        {
            if (patch != null || !FieldVendos.TrialProfile(isHost ? "Host" : "Guest") ||
                (isHost && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") != "1") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS") !=
                Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION")) return;
            host = isHost;
            patch = new Harmony(host ? "org.retubed.coop.trial.hostshops" : "org.retubed.coop.trial.guestshops");
            try
            {
                HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(HubShopRuntime),name);
                var machine = typeof(Store).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                    .Single(t => t.Name == "CG_RestockStoreAsync_d__16");
                patch.Patch(AccessTools.Method(machine,"MoveNext"),transpiler:Hook(nameof(ObserveRestockEnd)));
                patch.Patch(AccessTools.Method(typeof(Store),"RestockStoreAsync"),prefix:Hook(nameof(Restocking)));
                patch.Patch(AccessTools.Method(typeof(Store),"Start"),postfix:Hook(nameof(Started)));
                patch.Patch(AccessTools.Method(typeof(Store),"MerchantDied"),prefix:Hook(nameof(PermitDeath)));
                patch.Patch(AccessTools.Method(typeof(Store),"SaveCurrentStock"),prefix:Hook(nameof(PermitStock)));
                patch.Patch(AccessTools.Method(typeof(Store),"RestockStore"),prefix:Hook(nameof(PermitStock)));
                var scan = Hook(nameof(PermitScan));
                scan.priority = Priority.First;
                patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"Scan"),prefix:scan);
                SceneManager.sceneUnloaded += Unloaded;
            }
            catch { Dispose(); throw; }
        }

        private static void Started(Store __instance) => started.Add(__instance);
        private static void Restocking(Store __instance)
        {
            busy.TryGetValue(__instance,out int count);
            busy[__instance] = count+1;
        }
        private static void Finished(Store store,bool fault)
        {
            if (!store) return;
            if (fault || !busy.TryGetValue(store,out int count)) { failed.Add(store); return; }
            if (count == 1) busy.Remove(store); else busy[store] = count-1;
        }

        // Keep the native awaitable single-consumer. No additional await or continuation.
        private static IEnumerable<CodeInstruction> ObserveRestockEnd(IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            var field = AccessTools.Field(original.DeclaringType,"CG__4__this");
            if (field?.FieldType != typeof(Store)) throw new InvalidOperationException("Unexpected restock owner.");
            int success = 0, failure = 0;
            foreach (var op in instructions)
            {
                if (op.opcode == OpCodes.Call && op.operand is MethodInfo call &&
                    call.DeclaringType?.FullName == "UnityEngine.Awaitable+AwaitableAsyncMethodBuilder" &&
                    (call.Name == "SetResult" || call.Name == "SetException"))
                {
                    bool fault = call.Name == "SetException";
                    if (fault) failure++; else success++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                    yield return new CodeInstruction(OpCodes.Ldfld,field);
                    yield return new CodeInstruction(fault ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                    yield return CodeInstruction.Call(typeof(HubShopRuntime),nameof(Finished));
                }
                yield return op;
            }
            if (success != 1 || failure != 1) throw new InvalidOperationException("Unexpected restock state machine.");
        }

        internal static bool Ready(Store shop) => patch != null && shop && shop.didStart &&
            started.Contains(shop) && !busy.ContainsKey(shop) && !failed.Contains(shop);
        internal static bool Idle(StoreCheckOut till) => till && !Scanning(till) &&
            (!till.TryGetComponent<Interactable>(out var item) ||
                (!item.IsBeingHeldOrJointedBodyIsHeld && !item.IsCompoundBody));
        internal static void ResetDisplay(StoreCheckOut till) => Display(till) = int.MinValue;

        internal static bool Bind(HubNpc.ShopProjection slots,int handle)
        {
            if (slots == null || !Installed(slots.Host) || bound != null || retiring || Faulted) return false;
            commerceReady = false;
            bound = slots;
            scene = handle;
            return true;
        }

        private static bool PermitStock(Store __instance) => bound == null ||
            (host ? !bound.Owns(__instance) : !bound.Projected(__instance));
        private static bool PermitDeath(Store __instance)
        {
            if (bound?.Owns(__instance) != true) return true;
            MerchantLost();
            return false;
        }
        private static IEnumerator Skip() { yield break; }
        private static bool PermitScan(StoreCheckOut __instance,ref IEnumerator __result)
        {
            if (bound == null || (host ? AllowsCheckout(__instance.store) :
                !retiring || !bound.Projected(__instance.store))) return true;
            __result = Skip();
            return false;
        }

        // Call before SharedStores.Dispose and then once per station Update.
        // Do not rejoin or launch from the same scene while this returns false.
        internal static bool Retire()
        {
            if (bound == null) return true;
            retiring = true;
            if (!bound.TryRestore()) return false;
            ReleaseBinding();
            return true;
        }

        private static void ReleaseBinding()
        {
            var scope = bound;
            bound = null;
            retiring = commerceReady = false;
            scope?.DetachDeaths();
        }

        private static void Unloaded(Scene old)
        {
            bool Gone(Store s) => !s || s.gameObject.scene.handle == old.handle;
            foreach (var s in busy.Keys.Where(Gone).ToArray()) busy.Remove(s);
            started.RemoveWhere(Gone);
            failed.RemoveWhere(Gone);
            if (scene == old.handle) { ReleaseBinding(); Faulted = false; }
        }

        internal static void Dispose()
        {
            SceneManager.sceneUnloaded -= Unloaded;
            ReleaseBinding();
            patch?.UnpatchSelf();
            patch = null;
            host = Faulted = false;
            started.Clear();
            failed.Clear();
            busy.Clear();
        }
    }
}
