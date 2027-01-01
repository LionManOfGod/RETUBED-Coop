using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        private readonly Wallets wallets;
        private bool reservedLoadout;
        private string selectedLoadout;
        private int soloBefore;
        private TMP_Text displayedMoney;
        private int displayedBalance = -1;
        private bool PaidTrial => LoadoutTrial && !client;
        private readonly string kitTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOADOUT");
        private bool LoadoutTrial => smoke && kitTrial is "1" or "default" or "short" or "lost" or "restart";

        private void PatchLoadout()
        {
            patch.Patch(AccessTools.Method(typeof(FacilityPanel),"GoToCampaignScreen"),
                postfix: new HarmonyMethod(typeof(CampaignTravel),nameof(CampaignOpened)));
            patch.Patch(AccessTools.Method(typeof(FacilityPanel),"GoToModeSelectionScreen"),
                prefix: new HarmonyMethod(typeof(CampaignTravel),nameof(LeaveOptions)));
            network.PickedLoadout = PickedLoadout;
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen),"SavePrefs"),
                prefix: new HarmonyMethod(typeof(CampaignTravel),nameof(KeepSoloPreferences)));
            patch.Patch(AccessTools.Method(typeof(LoadoutGridItem),"OnClick"),
                postfix: new HarmonyMethod(typeof(CampaignTravel),nameof(PickKit)));
            patch.Patch(AccessTools.Method(typeof(Facility), nameof(Facility.GetStartingEquipment)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(OwnRoll)));
            patch.Patch(AccessTools.Method(typeof(Facility), nameof(Facility.GetStartingEquipment)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(NoKit)));
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), "OnEnable"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(ClearDisplay)));
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), nameof(FacilityCampaignScreen.ReadyToGrind)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(LoadoutReady)));
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), nameof(FacilityCampaignScreen.RunStarted)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(LoadoutStarted)));
        }

        private static bool KeepSoloPreferences() => active?.guestPanel == null && active?.hostScreen == null;
        private FacilityKitView guestKits;
        private FacilityLoadout selectedGuestKit;
        private GameObject guestOverlay;
        private FacilityLoadout chosenKit;
        internal FacilityLoadout LocalKit => hostChoice ? hostChoice : RaidScreen.Pick ? RaidScreen.Pick : chosenKit;

        internal void RestoreKit(FacilityLoadout kit)
        {
            if (kit && kit.IsUnlocked()) chosenKit = kit;
        }

        private FacilityLoadout HostKit()
        {
            if (Unattended) return null;
            var mode = CampaignMode();
            var kit = LocalKit;
            return kit && kit.IsUnlocked() && Price(kit, mode) <= AvailableMoney ? kit : Scavenger(mode);
        }
        private FacilityCampaignScreen guestPanel;
        private FacilityPanel guestFacility;
        internal bool DefaultKitVisible => guestOverlay && guestOverlay.activeInHierarchy && guestKits != null &&
            selectedGuestKit && selectedGuestKit == Scavenger(CampaignMode());
        private int showKitAt;
        private bool triedKit;
        private int kitPictureAt;
        private static FacilityLoadout Scavenger(FacilityGameMode mode) =>
            mode.GetLoadouts().Select(x => x.GetAsset()).FirstOrDefault(x => x && !x.paid && x.name == "FLoadout_0_Scavenger");

        // A click on the native grid is a choice. A saved preference or automatic refresh isn't.
        private static void PickKit(LoadoutList ____list, FacilityLoadout ____loadout, bool ____locked)
        {
            var c = active;
            if (c == null || c.network.CampaignSeed.HasValue || ____locked ||
                !____loadout || !____loadout.IsUnlocked() || !____list || ____list.CurrentLoadout != ____loadout ||
                AccessTools.Field(typeof(LoadoutList),"_screen").GetValue(____list) is not FacilityCampaignScreen screen) return;
            if (!c.client)
            {
                if (c.hostScreen != screen || c.hostView == null || c.optionsPage.gameObject.activeSelf) return;
                c.hostChoice = ____loadout;
                c.hostOverlay.SetActive(true);
                c.hostView.Show(____loadout,Price(____loadout,CampaignMode()),c.AvailableMoney);
                return;
            }
            c.chosenKit = ____loadout;
            Debug.Log($"[Loadout] Selected {____loadout.name} locally.");
        }

        private void GuestKitPage()
        {
            if (!client || Asks || Rejoining != null || (!OwnSaves.Active && !LoadoutTrial) ||
                !network.ProfilesReady || network.Tracks.Count == 0) return;
            if (!guestPanel)
            {
                guestKits = null;
                guestOverlay = null;
                selectedGuestKit = null;
                var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
                if (!panel) return;
                if (LoadoutTrial && FieldVendos.TrialProfile("Guest"))
                    for (var t = panel.transform; t; t = t.parent) t.gameObject.SetActive(true);
                guestFacility = panel;
                if (panel.gameObject.activeInHierarchy) panel.GoToCampaignScreen();
                Debug.Log($"[Loadout] Guest panel open={panel.gameObject.activeInHierarchy}.");
                guestPanel = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel),"_campaignScreen").GetValue(panel);
                showKitAt = Time.frameCount + 3;
                return;
            }
            if (!guestFacility || !guestFacility.isActiveAndEnabled || Time.frameCount < showKitAt) return;
            if (!guestPanel.isActiveAndEnabled)
            {
                guestFacility.GoToCampaignScreen();
                showKitAt = Time.frameCount + 3;
                return;
            }
            if (!guestOverlay) guestOverlay = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen),"_loadoutOverlay").GetValue(guestPanel);
            var overlay = guestOverlay;
            if (guestKits != null && selectedGuestKit) guestKits.Show(selectedGuestKit,selectedGuestKit.paid ? selectedGuestKit.cost : 0,AvailableMoney);
            if (kitPictureAt != 0 && Time.frameCount >= kitPictureAt)
            {
                PresencePlugin.ShareRaidPicture(guestPanel.GetComponentInParent<FacilityPanel>(),"guest-kit.png");
                kitPictureAt = 0;
            }
            if (showKitAt == 0 && overlay.activeSelf) return;
            var list = (LoadoutList)AccessTools.Field(typeof(FacilityCampaignScreen),"_loadoutList").GetValue(guestPanel);
            var mode = CampaignMode();
            var selected = chosenKit ? chosenKit : Scavenger(mode);
            if (!selected) return;
            list.SetValue(selected);
            overlay.SetActive(true);
            selectedGuestKit = selected;
            guestKits ??= new FacilityKitView(guestPanel,overlay,true);
            guestKits.Show(selected,Price(selected,mode),AvailableMoney);
            if (showKitAt != 0) Debug.Log($"[Loadout] Guest selector opened with {selected.name}.");
            if (showKitAt != 0 && LoadoutTrial && FieldVendos.TrialProfile("Guest")) kitPictureAt = Time.frameCount + 12;
            showKitAt = 0;
            if (!LoadoutTrial || triedKit || kitTrial == "default" || !FieldVendos.TrialProfile("Guest")) return;
            var offer = mode.GetLoadouts().Select(x => x.GetAsset()).Last(x => x && x.paid && x.cost > 0);
            if (!offer.IsUnlocked()) FlagManager.SetFlagValue(offer.unlockFlag.GetAsset(),1);
            list.Refresh();
            var button = list.GetComponentsInChildren<LoadoutGridItem>(true)
                .Last(x => (FacilityLoadout)AccessTools.Field(typeof(LoadoutGridItem),"_loadout").GetValue(x) == offer);
            AccessTools.Method(typeof(LoadoutGridItem),"OnClick").Invoke(button,null);
            if (chosenKit != offer) throw new InvalidOperationException("Guest grid ignored the chosen kit.");
            triedKit = true;
        }

        private FacilityLoadout ownLoadout;
        private long loadoutUntil, soldUntil, soldNext;
        private bool soldLoadout;

        // Balances do not arrive while a guest is loading.
        private void PublishSales(long now)
        {
            if (network.DropKitRepliesForTrial && network.Tracks.Count == 1)
            {
                var id = network.Tracks.Keys.Single();
                if (network.LostKitApprovals < 2 || wallets.Balance(id) != 2000)
                    throw new InvalidOperationException("Unanswered kit purchase did not release its hold.");
                Debug.Log($"[Loadout] PASS lost approvals={network.LostKitApprovals} guest balance={wallets.Balance(id)}");
                network.DropKitRepliesForTrial = false;
            }
            if (!soldLoadout || now < soldNext) return;
            if (soldUntil == 0) soldUntil = now + 5000;
            soldNext = now + 500;
            soldLoadout = now < soldUntil;
            network.PublishBalances(wallets);
        }

        private static uint LoadoutId(FacilityLoadout item)
        {
            uint hash = 2166136261;
            foreach (char c in item.RefId.ToString()) hash = unchecked((hash ^ c) * 16777619);
            return hash == 0 ? 1 : hash;
        }

        internal static int KitBalance => active?.AvailableMoney ?? 0;
        internal static FacilityGameMode CampaignMode() => ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
            .Single(x => x.RefId.ToString() == "extref://footlong.base/FacilityGameMode/FGM_Campaign");

        // Host: the price comes from the host's own copy of the loadout.
        private static bool ValidLoadoutPrice(uint id, int price) =>
            CampaignMode().GetLoadouts().Select(x => x.GetAsset())
                .Any(item => item && LoadoutId(item) == id && Price(item,CampaignMode()) == price);

        private void GuestKitCommitted(ulong player,uint id)
        {
            soldLoadout = true;
            soldNext = soldUntil = 0;
            Debug.Log($"[Loadout] Guest entered with paid kit {id:X8}. Balance={wallets.Balance(player)}");
        }

        // Every player rolls items of their own from their selected kit.
        private static void OwnRoll(ref int seed)
        {
            if (active == null || !active.client) return;
            ulong id = active.network.LocalId;
            seed = unchecked((seed ^ (int)id ^ (int)(id >> 32)) * 16777619);
        }

        private static uint PickedLoadout()
        {
            if (active != null && (active.Unattended || active.network.LeaderHere) && active.askedLoadout != 0) return active.askedLoadout;
            var item = Facility.Run?.config?.GetLoadout();
            return item ? LoadoutId(item) : 0;
        }

        // Each guest owns their choice and pays from their own balance.
        private bool ChoosingLoadout(long now)
        {
            if (!client || Rejoining != null || Transit.ResumeStage > 0) return false;
            if (loadoutUntil == 0)
            {
                var mode = CampaignMode();
                var kit = LocalKit;
                var picked = kit && kit.IsUnlocked() ? kit : Scavenger(mode);
                loadoutUntil = now;
                if (LoadoutTrial)
                {
                    if (!guestPanel || showKitAt != 0 || !picked || (kitTrial == "default" ? chosenKit != null : !triedKit))
                        throw new InvalidOperationException($"Guest selection panel={guestPanel} wait={showKitAt} picked={picked} tried={triedKit}.");
                    soloBefore = network.LocalBalance;
                }
                if (!picked) return false;
                int price = Price(picked, mode);
                if (price > 0 && !network.AskLoadout(LoadoutId(picked), price, now))
                {
                    Debug.Log($"[Loadout] Cannot pay {price} for {picked.name}. Using the free loadout.");
                    ownLoadout = Scavenger(mode);
                    if (LoadoutTrial && kitTrial != "short") throw new InvalidOperationException("Unexpected unaffordable kit.");
                    return false;
                }
                ownLoadout = picked;
                if (price > 0) loadoutUntil = now + 8000;
            }
            if (loadoutUntil > now && network.LoadoutPaid == null) return true;
            if (network.LoadoutPaid != true && ownLoadout && Price(ownLoadout,CampaignMode()) > 0)
                ownLoadout = Scavenger(CampaignMode());
            network.CloseLoadout();
            Debug.Log($"[Loadout] Guest takes {(ownLoadout ? ownLoadout.name : "the free loadout")} paid={network.LoadoutPaid == true}");
            if (LoadoutTrial)
            {
                if (kitTrial == "lost" && soloBefore == 2000 && ownLoadout == Scavenger(CampaignMode()) && network.LoadoutPaid == null)
                {
                    Debug.Log("[Loadout] PASS unanswered purchase fell back to Scavenger.");
                    return false;
                }
                if (kitTrial == "default" && ownLoadout == Scavenger(CampaignMode()) && network.LoadoutPaid == null) return false;
                if (!ownLoadout || network.LoadoutPaid != true) throw new InvalidOperationException("The guest could not pay for its loadout.");
                Debug.Log($"[Loadout] PASS guest reserved {ownLoadout.cost} of {soloBefore} for {ownLoadout.name}");
            }
            return false;
        }

        private int AvailableMoney => client ? network.LocalBalance : wallets.Balance(network.LocalId);

        private static int Price(FacilityLoadout item, FacilityGameMode mode) =>
            item && item.paid && mode.payForLoadouts ? item.cost : 0;

        // The native campaign panel polls this every frame to control the lever.
        private static bool LoadoutReady(ExternalReference<FacilityGameMode> ___GameMode, bool ____inHistory,
            FacilityLoadout ____loadout, TMP_Text ____moneyText, GameObject ____startContainer, ref bool __result)
        {
            var c = active;
            if (c == null) return true;
            int available = c.AvailableMoney;
            if (____moneyText && (c.displayedMoney != ____moneyText || c.displayedBalance != available))
            {
                c.displayedMoney = ____moneyText;
                c.displayedBalance = available;
                ____moneyText.text = available.ToString("N0");
            }
            __result = false;
            if (!c.WaitingForBlueprints && c.HostConfirmed(____loadout) && !____inHistory && (!c.client || c.Asks) && !c.PanelGrinding && !c.reservedLoadout && !c.network.CampaignSeed.HasValue &&
                (c.client || c.network.PartyReady) && ____loadout)
            {
                var mode = ___GameMode.GetAsset();
                if (mode)
                {
                    int price = Price(____loadout,mode);
                    __result = price >= 0 && price <= available && ____loadout.IsUnlocked();
                }
            }
            if (____startContainer && ____startContainer.activeSelf != __result) ____startContainer.SetActive(__result);
            return false;
        }

        // OnEnable writes the solo amount before it polls the lever.
        private static void ClearDisplay()
        {
            if (active != null) active.displayedMoney = null;
        }

        private bool ReserveLoadout(FacilityRun.Config config, FacilityGameMode mode)
        {
            if (reservedLoadout || !mode || mode != config.GetMode()) return false;
            if (Transit.Requested)
            {
                if (!Transit.TryPrepareHost()) return false;
                var saved = Transit.Config;
                config.campaign = saved.campaign;
                config.randomizeSeed = false;
                config.seed = saved.seed;
                config.randomizeWeather = saved.randomizeWeather;
                config.weather = saved.weather;
                config.loadout = saved.loadout;
                config.disableRepopulation = saved.disableRepopulation;
                return true;
            }
            var item = config.GetLoadout();
            if (!item || !item.IsUnlocked()) return false;
            int price = Price(item,mode);
            if (price == 0) return true;
            if (!wallets.Reserve(network.LocalId,price)) return false;
            reservedLoadout = true;
            selectedLoadout = item.RefId.ToString();
            return true;
        }

        // Preserve the purchase chime without calling EconomyManager.SubtractCurrency.
        private static bool LoadoutStarted(TMP_Text ____moneyText, FMODUnity.EventReference ___payForLoadoutSound)
        {
            var c = active;
            if (c == null) return true;
            if (c.reservedLoadout && ____moneyText)
            {
                ____moneyText.text = c.AvailableMoney.ToString("N0");
                Singleton<Audio>.I.PlaySound(___payForLoadoutSound, ____moneyText.transform);
            }
            return false;
        }

        public void CommitLoadout()
        {
            if (!reservedLoadout) return;
            if (Facility.Run.config.GetLoadout()?.RefId.ToString() != selectedLoadout || !wallets.Commit(network.LocalId))
                throw new InvalidOperationException("Campaign loadout changed during launch.");
            reservedLoadout = false;
            if (!PaidTrial) return;
            if (AvailableMoney != 0 || EconomyManager.CurrentMoney != soloBefore)
                throw new InvalidOperationException("Loadout charged the wrong wallet.");
            Debug.Log("[Loadout] PASS paid campaign start and unchanged solo balance");
        }

        private void TrialLoadout(FacilityPanel panel, FacilityCampaignScreen screen, FacilityRun.Config config, FacilityGameMode mode)
        {
            var offers = mode.GetLoadouts().Select(x => x.GetAsset()).Where(x => x && x.paid && x.cost > 0).ToArray();
            Debug.Log($"[Loadout] Paid={mode.payForLoadouts} offers={offers.Length} unlocked={offers.Count(x => x.IsUnlocked())}");
            var item = offers.First();
            config.loadout = item.RefId;
            AccessTools.Field(typeof(FacilityCampaignScreen), "_loadout").SetValue(screen,item);
            soloBefore = EconomyManager.CurrentMoney;
            var start = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen), "_startContainer").GetValue(screen);
            var label = (TMP_Text)AccessTools.Field(typeof(FacilityCampaignScreen), "_moneyText").GetValue(screen);
            if (!item.IsUnlocked())
            {
                if (!wallets.Deposit(network.LocalId,uint.MaxValue-2,item.cost)) throw new InvalidOperationException("Fixture funding failed.");
                panel.GoToFacility(config,mode);
                if (reservedLoadout || screen.ReadyToGrind() || start.activeSelf || !wallets.Withdraw(network.LocalId,item.cost,() => true))
                    throw new InvalidOperationException("Locked loadout accepted.");
                FlagManager.SetFlagValue(item.unlockFlag.GetAsset(),1);
                if (!item.IsUnlocked()) throw new InvalidOperationException("Disposable profile failed to unlock offer.");
            }
            var list = (LoadoutList)AccessTools.Field(typeof(FacilityCampaignScreen),"_loadoutList").GetValue(screen);
            list.Refresh();
            var option = list.GetComponentsInChildren<LoadoutGridItem>(true)
                .Last(x => (FacilityLoadout)AccessTools.Field(typeof(LoadoutGridItem),"_loadout").GetValue(x) == item);
            AccessTools.Method(typeof(LoadoutGridItem),"OnClick").Invoke(option,null);
            if (!HostConfirmed(item)) throw new InvalidOperationException("Host selection failed.");
            if (screen.ReadyToGrind() || start.activeSelf) throw new InvalidOperationException("Unfunded lever enabled.");
            panel.GoToFacility(config,mode);
            if (reservedLoadout || !wallets.Deposit(network.LocalId,uint.MaxValue-1,item.cost) || !screen.ReadyToGrind() ||
                !start.activeSelf || label.text != item.cost.ToString("N0"))
                throw new InvalidOperationException("Loadout price check failed.");
            uint gift = uint.MaxValue - 20;
            network.DropKitRepliesForTrial = kitTrial == "lost" && FieldVendos.TrialProfile("Host");
            int amount = kitTrial == "restart" ? 2 * offers.Last().cost :
                kitTrial is "1" or "lost" ? offers.Last().cost : item.cost;
            if (kitTrial != "short") foreach (ulong player in network.Tracks.Keys)
                if (!wallets.Deposit(player,gift--,amount)) throw new InvalidOperationException("Guest funding failed.");
            network.PublishBalances(wallets);
            panel.GoToFacility(config,mode);
            if (!reservedLoadout || AvailableMoney != 0 || screen.ReadyToGrind() || start.activeSelf || label.text != 0.ToString("N0"))
                throw new InvalidOperationException("Missing loadout reservation.");
            Debug.Log($"[Loadout] Reserved {item.name} price={item.cost}");
        }
    }
}
