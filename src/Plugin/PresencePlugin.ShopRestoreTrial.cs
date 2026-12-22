using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private ShopRestoreTrial shopRestore;

        private void BeginShopRestoreTrial(int? nativeScene = null, Func<bool> hostReady = null, Func<bool> hostRetired = null)
        {
            string selected = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_RESCUED");
            if (string.IsNullOrEmpty(selected)) return;
            string role = guest ? "Guest" : "Host";
            bool independent = selected is "slot" or "empty";
            if (!smoke || !pair || !FieldVendos.TrialProfile(role) || !independent && selected is not ("host" or "guest") ||
                independent != (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") == "1") ||
                (independent && !guest && (!nativeScene.HasValue || hostReady == null || hostRetired == null)) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS") !=
                    Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                campaign.Rejoining != null || campaign.Transit.Requested || session.Sandbox ||
                session.CampaignSeed.HasValue || hubNpc?.HiddenTest != true || shopRestore != null)
                throw new InvalidOperationException("Unexpected shop visibility trial context.");
            shopRestore = new ShopRestoreTrial(nativeScene ?? sceneHandle,guest,
                independent ? selected == "empty" : selected == role.ToLowerInvariant(),
                selected is "host" or "slot",guest || independent,hostReady,hostRetired);
        }

        // Called after the original hidden-NPC observation window.
        private bool CheckShopRestoreTrial(uint? mask)
        {
            if (shopRestore == null) return true;
            if (!mask.HasValue || !shopRestore.Ready) return false;
            shopRestore.Connected(mask);
            return true;
        }

        private IEnumerator FinishShopRestoreTrial()
        {
            // StopSession has returned. Give deferred native operations two frames
            // to settle, then retry the relevant lifetime owner until retired.
            yield return null;
            yield return null;
            float deadline = Time.unscaledTime + 3f;
            bool done = false;
            while (!done && Time.unscaledTime < deadline)
            {
                try { done = shopRestore.Retired(); }
                catch (Exception error)
                {
                    Logger.LogError(error);
                    Application.Quit(1);
                    yield break;
                }
                yield return null;
            }
            try
            {
                if (!done || session != null || !shopRestore.Retired())
                    throw new InvalidOperationException("Shop cleanup did not complete.");
                shopRestore.Restored();
                shopRestore = null;
                repeatShop?.Retired();
            }
            catch (Exception error)
            {
                Logger.LogError(error);
                Application.Quit(1);
                yield break;
            }
            if (repeatShop?.Cycle == 1)
            {
                yield return RepeatShopJoin();
                yield break;
            }
            Application.Quit();
        }

        private sealed class ShopRestoreTrial
        {
            private const string Key = "extref://footlong.base/Store/Store_Starter";
            private const string Flag = "extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat";
            private readonly Store shop;
            private readonly SosigNPCSpawner npc;
            private readonly Sosig actor;
            private readonly StoreCheckOut[] tills;
            private readonly List<StoreBox> native;
            private readonly bool registered, initial, show, guest;
            private readonly string role;
            private readonly int scene;
            private bool connected;
            private readonly StoreBox[] originals;
            private readonly int[] quantities;
            private readonly (string Item,string Section,int Price)[] originalStock, savedStock;
            private readonly Func<bool> hostReady, hostRetired;

            internal Store RepeatStore => shop;
            internal SosigNPCSpawner RepeatMerchant => npc;
            internal StoreCheckOut[] RepeatTills => tills;
            internal bool Ready => hostReady?.Invoke() ?? true;
            internal bool Retired()
            {
                if (!guest) return hostRetired?.Invoke() ?? true;
                if (GuestShopLifetime.Faulted) throw new InvalidOperationException("Guest shop cleanup failed.");
                return HubShopRuntime.DrainStopped();
            }

            internal ShopRestoreTrial(int scene,bool guest,bool initial,bool show,bool trackStock,Func<bool> hostReady,Func<bool> hostRetired)
            {
                this.guest = guest;
                this.scene = scene;
                this.show = show;
                this.initial = initial;
                this.hostReady = hostReady;
                this.hostRetired = hostRetired;
                role = guest ? "Guest" : "Host";
                shop = Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Single(s => s && s.gameObject.scene.handle == scene && s.storeDef.RefId == Key);
                npc = AccessTools.Field(typeof(Store),"merchant").GetValue(shop) as SosigNPCSpawner;
                tills = shop.GetComponentsInChildren<StoreCheckOut>(true);
                native = (List<StoreBox>)AccessTools.Field(typeof(Store),"boxesForSale").GetValue(shop);
                if (!shop.didStart || !npc || !shop.storeDef.TryGetAsset(out var def) ||
                    def.facilityFlag.RefId != Flag || native == null || tills.Length != 2 ||
                    tills.Count(t => t.type == StoreCheckOut.Type.Static) != 1 ||
                    tills.Count(t => t.type == StoreCheckOut.Type.Handheld) != 1)
                    throw new InvalidOperationException("Missing native Starter store.");
                registered = SosigNPCSpawner.All.Contains(npc);
                actor = npc.Sosig;
                if (!initial && actor) throw new InvalidOperationException("Unexpected seller before joining.");
                Observe(initial);
                if (trackStock)
                {
                    originals = native.ToArray();
                    if ((originals.Length > 0) != initial || originals.Distinct().Count() != originals.Length)
                        throw new InvalidOperationException("Missing or duplicated original Starter inventory.");
                    quantities = originals.Select(b => b.ContentsQuantity).ToArray();
                    originalStock = CopyStock(shop.SaveState());
                    savedStock = SavedStock();
                    CheckStock(true);
                }
                Log("native",initial);
            }

            // Read the raw dictionary. FlagManager.GetFlagValue would hide the
            // distinction between an absent key and an explicitly saved 1.
            private void Observe(bool visible)
            {
                var manager = Object.FindFirstObjectByType<FlagManager>();
                if (!manager) throw new InvalidOperationException("Missing native flag manager.");
                var location = manager.SaveDataLocation;
                if (!SaveManager.CurrentProfile.TryGetComponent<FlagManager.FlagsSaveData>(
                    location.Namespace,location.Name,out var data) ||
                    !shop || !npc || shop.gameObject.scene.handle != scene ||
                    !ReferenceEquals(AccessTools.Field(typeof(Store),"merchant").GetValue(shop),npc) ||
                    shop.gameObject.activeSelf != visible || shop.isActiveAndEnabled != visible ||
                    npc.isActiveAndEnabled != visible ||
                    tills.Any(t => !t || t.store != shop || t.isActiveAndEnabled != visible))
                    throw new InvalidOperationException("Unexpected Starter shop or scanner state.");
                var values = data.Flags.Where(p => p.Key.RefId == Flag).ToArray();
                if (initial ? values.Length != 1 || values[0].Value != 2 : values.Length != 0)
                    throw new InvalidOperationException("Starter rescue progress changed.");
                var seller = npc.Sosig;
                if (visible)
                {
                    if (!npc.Alive || !seller || !seller.isActiveAndEnabled || HubNpc.SuppressedActor(seller) ||
                        !SosigNPCSpawner.All.Contains(npc) || shop.DisallowCheckout() ||
                        tills.Any(t => !t.didStart))
                        throw new InvalidOperationException("Missing active Starter merchant or usable checkout.");
                }
                else if (seller && !HubNpc.SuppressedActor(seller))
                    throw new InvalidOperationException("Hidden Starter merchant still available.");
            }

            // Store.SaveState returns a new list without writing to the manager.
            // Copy saved entries as values too, so in-place edits cannot change the baseline.
            private static (string Item,string Section,int Price)[] CopyStock(Store.SavedState state) =>
                state.boxes.Select(b => (b.item.RefId,b.sectionID,b.price)).ToArray();

            private (string Item,string Section,int Price)[] SavedStock()
            {
                var manager = Object.FindFirstObjectByType<StoreManager>();
                if (!manager) throw new InvalidOperationException("Missing native store manager.");
                var location = manager.SaveDataLocation;
                if (!SaveManager.CurrentProfile.TryGetComponent<StoreManager.StoreSaveData>(
                    location.Namespace,location.Name,out var data))
                    throw new InvalidOperationException("Missing native store save component.");
                // Distinguish an absent entry (including restock Always) from sold out.
                return data.storeStates.TryGetValue(shop.storeDef,out var state) ? CopyStock(state) : null;
            }

            private void CheckStock(bool active)
            {
                if (originals == null) return;
                var current = AccessTools.Field(typeof(Store),"boxesForSale").GetValue(shop);
                if (!ReferenceEquals(current,native) || !native.SequenceEqual(originals) ||
                    originals.Any(b => !b || b.store != shop || b.gameObject.activeSelf != active ||
                        b.isActiveAndEnabled != active || b.Purchased || !b.Purchasable))
                    throw new InvalidOperationException("Original Starter inventory changed.");
                var saved = SavedStock();
                if (originalStock.Length != originals.Length ||
                    !native.Select(b => b.ContentsQuantity).SequenceEqual(quantities) ||
                    !originalStock.SequenceEqual(CopyStock(shop.SaveState())) ||
                    (savedStock == null ? saved != null : saved == null || !savedStock.SequenceEqual(saved)))
                    throw new InvalidOperationException("Original Starter contents or saved stock changed.");
            }

            internal void Connected(uint? mask)
            {
                if (mask != (show ? 2u : 0u) || connected)
                    throw new InvalidOperationException("Wrong host Starter availability.");
                Observe(show);
                CheckStock(false);
                connected = true;
                Log("connected",show);
                if (show && !initial)
                {
                    HubShopRuntime.VerifyGuards(shop);
                    Debug.Log($"[ShopGuard] PASS role={role} foreignChild=refused heldLink=refused unchanged=True");
                }
            }

            internal void Restored()
            {
                Observe(initial);
                if (!connected || registered != SosigNPCSpawner.All.Contains(npc) ||
                    (initial && (!actor || actor != npc.Sosig)))
                    throw new InvalidOperationException("Original seller, registration or inventory changed.");
                CheckStock(true);
                Log("restored",initial);
            }

            private void Log(string phase,bool visible) =>
                Debug.Log($"[ShopRestore] PASS {phase} role={role} local={(initial ? "2" : "absent")} visible={visible}");
        }
    }
}
