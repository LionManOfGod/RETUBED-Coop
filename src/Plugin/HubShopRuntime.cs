using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Footlong.PortCompat;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RetubedCoop
{
    // Observe before the initial Hub. Bind later to the session chosen by
    // the station. Observation alone never changes native store behavior.
    // This is separate from the shorter SharedStores checkout patch lifetime.
    internal static class HubShopRuntime
    {
        private static readonly Dictionary<Store,int> busy = new();
        private static readonly HashSet<Store> failed = new();
        private static readonly HashSet<Store> started = new();
        private static readonly Dictionary<Store,int> menuOriginals = new();
        private static readonly AccessTools.FieldRef<StoreCheckOut,bool> Scanning =
            AccessTools.FieldRefAccess<StoreCheckOut,bool>("scanning");
        private static readonly AccessTools.FieldRef<StoreCheckOut,int> Display =
            AccessTools.FieldRefAccess<StoreCheckOut,int>("_prevMoneyDisplay");
        private static HubNpc.ShopProjection bound;
        private static bool retiring, commerceReady;
        private static HubShopRole role = new();
        private static bool host => role.IsHost;
        internal static uint? NativeVisibility(HubManager hub) => HubNpc.ShopProjection.NativeVisibility(hub);
        internal static bool IsBound(HubNpc.ShopProjection scope) => ReferenceEquals(scope,bound);
        internal static void VerifyGuards(Store shop)
        {
            if (!trialHost.HasValue || bound == null || Pending || Faulted)
                throw new InvalidOperationException("Missing trial shop projection.");
            bound.VerifyGuards(shop);
        }
        internal static bool Installed(bool isHost) => patch != null && role.Matches(isHost);
        internal static bool AllowsCheckout(Store shop) => !host || bound?.Owns(shop) != true ||
            (ReadyForSales && bound.CanSell(shop));
        internal static bool ReadyForSales => host && bound != null && commerceReady && !retiring && !role.Closing && !Faulted;
        internal static void AdmitSales()
        {
            if (!host || bound == null || retiring || role.Closing || Faulted) throw new InvalidOperationException("Cannot admit an inactive host store.");
            commerceReady = true;
        }
        internal static bool Pending => retiring || role.Closing;
        internal static bool Faulted { get; private set; }
        internal static void MerchantLost() { Faulted = true; commerceReady = false; }
        private static int scene;
        private static Harmony patch;

        // The observer lives across sessions. A menu launch ID identifies the
        // redirected profile, while each Connect creates a distinct room session.
        private static Guid menuLaunch;
        private static string menuProfile;
        private static bool? trialHost;

        private static string MenuProfile(Guid launchId,string folder)
        {
            string Env(string key) => Environment.GetEnvironmentVariable("RETUBED_COOP_" + key);
            if (launchId == Guid.Empty || Env("SESSION") != launchId.ToString("D") ||
                Env("MENU") != "1" || Env("SMOKE") != "0" || Env("PAIR") != "0" ||
                !string.IsNullOrEmpty(Env("HOST")) || (!RecompPaths.Redirected && !OwnSaves.Active) ||
                string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(Env("DATA")) ||
                !string.IsNullOrEmpty(Env("TRIAL_HUB_SHOPS")) ||
                !string.IsNullOrEmpty(Env("TRIAL_SHOP_RESCUED")) ||
                Env("TRIAL_HOST_STOCK") == "1" || Env("TRIAL_MENU") == "1")
                throw new InvalidOperationException("Expected an isolated co-op station.");
            var profile = new DirectoryInfo(folder);
            bool Same(string other) => string.Equals(profile.FullName,Path.GetFullPath(other),StringComparison.OrdinalIgnoreCase);
            if (OwnSaves.Active)
            {
                if (!profile.Exists || !Same(Env("DATA")) || !Same(RecompPaths.PersistentDataPath))
                    throw new InvalidOperationException("Unexpected save folder.");
                return profile.FullName;
            }
            if (profile.Name != launchId.ToString("D") || profile.Parent?.Name != "profiles" ||
                profile.Parent.Parent?.Name != "lab" || profile.Parent.Parent.Parent?.Name != "build" ||
                !Same(Env("DATA")) || !Same(RecompPaths.PersistentDataPath))
                throw new InvalidOperationException("Unexpected co-op station profile.");
            for (var current = profile; current != null; current = current.Parent)
                if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Unverified co-op station directory.");
            return profile.FullName;
        }

        internal static void ObserveMenu(Guid launchId,string profileFolder)
        {
            if (patch != null) throw new InvalidOperationException("Shop observer already installed.");
            var profile = MenuProfile(launchId,profileFolder);
            Observe(station:true);
            menuLaunch = launchId;
            menuProfile = profile;
        }

        internal static void ClaimMenu(PoseSession session,Guid launchId,string profileFolder)
        {
            if (trialHost.HasValue || launchId == Guid.Empty || launchId != menuLaunch ||
                !string.Equals(menuProfile,MenuProfile(launchId,profileFolder),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Shop observer belongs to another station.");
            // Store.Start and HubManager initialization order may differ on a
            // newly loaded Hub. Never classify dormant generation templates.
            foreach (var root in UnityEngine.Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if (root && root.didStart && !menuOriginals.ContainsKey(root)) ObserveMenuStore(root);
            // Never suppress the save belonging to an already-started solo
            // payment. Held scanners with no payment still use the idle wait.
            if (UnityEngine.Object.FindObjectsByType<StoreCheckOut>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Any(t => t && t.store && menuOriginals.ContainsKey(t.store) && Scanning(t)))
                throw new InvalidOperationException("Finish the current shop purchase before connecting.");
            Claim(session);
        }

        // Keep the existing disposable reader and projected-host gates separate.
        internal static void ObserveTrial(bool expectedHost)
        {
            string token = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS");
            if (patch != null || !Guid.TryParseExact(token,"D",out var id) || id == Guid.Empty ||
                token != Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                !FieldVendos.TrialProfile(expectedHost ? "Host" : "Guest") ||
                expectedHost && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") != "1")
                throw new InvalidOperationException("Invalid disposable shop observer.");
            Observe(station:false);
            trialHost = expectedHost;
        }

        private static void Observe(bool station)
        {
            patch = new Harmony("lionmanofgod.coop.trial.hubshopobserver");
            try
            {
                HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(HubShopRuntime),name);
                var machine = typeof(Store).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                    .Single(t => t.Name == "CG_RestockStoreAsync_d__16");
                patch.Patch(AccessTools.Method(machine,"MoveNext"),transpiler:Hook(nameof(ObserveRestockEnd)));
                patch.Patch(AccessTools.Method(typeof(Store),"RestockStoreAsync"),prefix:Hook(nameof(Restocking)));
                patch.Patch(AccessTools.Method(typeof(Store),"Start"),prefix:Hook(nameof(ObserveMenuStore)),
                    postfix:Hook(nameof(Started)));
                patch.Patch(AccessTools.Method(typeof(Store),"MerchantDied"),prefix:Hook(nameof(PermitDeath)));
                patch.Patch(AccessTools.Method(typeof(Store),"SaveCurrentStock"),prefix:Hook(nameof(PermitStock)));
                patch.Patch(AccessTools.Method(typeof(Store),"RestockStore"),prefix:Hook(nameof(PermitStock)));
                var scan = Hook(nameof(PermitScan));
                scan.priority = Priority.First;
                patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"Scan"),prefix:scan);
                if (station)
                    patch.Patch(AccessTools.Method(typeof(StoreCheckOut),"UpdateStatic"),prefix:Hook(nameof(PermitStatic)));
                SceneManager.sceneUnloaded += Unloaded;
            }
            catch { Dispose(); throw; }
        }

        internal static void ClaimTrial(PoseSession session)
        {
            if (session == null || !trialHost.HasValue || menuLaunch != Guid.Empty ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS") !=
                Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION"))
                throw new InvalidOperationException("Expected a disposable shop observer.");
            bool isHost = session.HostEndpoint == null;
            if (trialHost != isHost || !FieldVendos.TrialProfile(isHost ? "Host" : "Guest") ||
                isHost && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") != "1")
                throw new InvalidOperationException("Unexpected trial role.");
            Claim(session);
        }

        private static void Claim(PoseSession session)
        {
            if (session == null || !session.CampaignEnabled || session.Playing ||
                session.Sandbox || session.Returning || session.CampaignSeed.HasValue ||
                patch == null || bound != null || Pending || Faulted ||
                !role.Claim(session,session.HostEndpoint == null))
                throw new InvalidOperationException("Hub shop observer cannot accept this session.");
        }

        internal static bool TrialSession(PoseSession session,bool isHost) =>
            trialHost == isHost && role.Owns(session,isHost);

        internal static bool Authorized(PoseSession session,bool isHost) =>
            patch != null && role.Owns(session,isHost) && !Pending && !Faulted &&
            session.CampaignEnabled && !session.Playing && !session.Sandbox && !session.Returning &&
            (session.HostEndpoint == null) == isHost;

        internal static object ProjectionStamp(PoseSession session,bool isHost,HubManager hub)
        {
            if (!Authorized(session,isHost) || !hub || hub.gameObject.scene != SceneManager.GetActiveScene() ||
                bound != null) throw new InvalidOperationException("Unexpected Hub shop owner or scene.");
            return role.Stamp;
        }

        internal static bool Projecting(PoseSession session,bool isHost) =>
            Authorized(session,isHost) && bound != null && Current(bound);

        internal static bool Current(HubNpc.ShopProjection scope) =>
            scope != null && ReferenceEquals(scope,bound) && ReferenceEquals(scope.Stamp,role.Stamp) &&
            role.Matches(scope.Host) && !Pending && !Faulted && scene == SceneManager.GetActiveScene().handle;

        internal static bool CanRoll(PoseSession session,Store source) =>
            Projecting(session,true) && source && bound.Owns(source);

        internal static void Close(PoseSession session)
        {
            if (!role.Close(session)) return;
            commerceReady = false;
            // Keep suppression in place even if setup failed before the
            // normal scene retirement path was reached.
            if (bound != null) retiring = true;
            else DrainStopped(); // A clean ReopenHub can Connect again this frame.
        }

        internal static bool DrainStopped()
        {
            if (role.Neutral) return bound == null && !retiring && !Faulted;
            if (!role.Closing) return false; // Never retire an active session here.
            bool restored = Retire();
            bool drained = !host || HostShopRoll.Drain();
            // A failed startup may still have an initial native inventory roll.
            // Keep its late SaveCurrentStock suppressed until the native await ends.
            if (menuLaunch != Guid.Empty && menuOriginals.Keys.Any(busy.ContainsKey)) drained = false;
            return role.Finish(restored,drained,Faulted);
        }

        // Identify only real merchant roots in the Hub. Store.Start can
        // restock synchronously, before the normal readiness postfix.
        private static void ObserveMenuStore(Store __instance)
        {
            if (menuLaunch == Guid.Empty || !__instance || !__instance.storeDef.TryGetAsset(out var def)) return;
            string id = CampaignTravel.RoomBit(def.facilityFlag.RefId) switch
            {
                2u => "Store_Starter",
                4u => "StoreHub_1_PocketMeat",
                8u => "StoreHub_2_FashionMeat",
                16u => "StoreHub_3_HoardingMeat",
                _ => null
            };
            if (id == null || __instance.storeDef.RefId != "extref://footlong.base/Store/" + id) return;
            int handle = __instance.gameObject.scene.handle;
            if (UnityEngine.Object.FindObjectsByType<HubManager>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Any(h => h && h.gameObject.scene.handle == handle))
                menuOriginals[__instance] = handle;
        }

        private static bool WaitingForBinding(Store shop) =>
            menuLaunch != Guid.Empty && !role.Neutral && bound == null &&
            !ReferenceEquals(shop,null) && menuOriginals.ContainsKey(shop);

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
            if (slots == null || !Installed(slots.Host) || bound != null || Pending || Faulted ||
                !ReferenceEquals(slots.Stamp,role.Stamp) || handle != SceneManager.GetActiveScene().handle ||
                slots.Scene != handle) return false;
            commerceReady = false;
            bound = slots;
            scene = handle;
            return true;
        }

        private static bool PermitStock(Store __instance) => bound == null
            ? !WaitingForBinding(__instance)
            : (host ? !bound.Owns(__instance) : !bound.Projected(__instance));
        private static bool PermitDeath(Store __instance)
        {
            if (bound?.Owns(__instance) != true)
            {
                if (!WaitingForBinding(__instance)) return true;
                // No projection exists to identify the faulting scene yet.
                // Block both SetFlagValue and ClearSavedStore as one decision.
                scene = menuOriginals[__instance];
            }
            MerchantLost();
            return false;
        }
        private static IEnumerator Skip() { yield break; }
        // Preserve nearbyBoxes while waiting. Skipping only Scan would still
        // consume the overlap and play the native scan sound.
        private static bool PermitStatic(StoreCheckOut __instance) => !WaitingForBinding(__instance.store);
        private static bool PermitScan(StoreCheckOut __instance,ref IEnumerator __result)
        {
            if (bound == null ? !WaitingForBinding(__instance.store) :
                (host ? AllowsCheckout(__instance.store) : !retiring || !bound.Projected(__instance.store))) return true;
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
            foreach (var p in menuOriginals.Where(p => p.Value == old.handle).ToArray()) menuOriginals.Remove(p.Key);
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
            role = new HubShopRole();
            trialHost = null;
            menuProfile = null;
            menuLaunch = Guid.Empty;
            Faulted = false;
            menuOriginals.Clear();
            started.Clear();
            failed.Clear();
            busy.Clear();
        }
    }
}
