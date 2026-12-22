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
        private bool PaidTrial => smoke && !client &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOADOUT") == "1";

        private void PatchLoadout()
        {
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), "OnEnable"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(ClearDisplay)));
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), nameof(FacilityCampaignScreen.ReadyToGrind)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(LoadoutReady)));
            patch.Patch(AccessTools.Method(typeof(FacilityCampaignScreen), nameof(FacilityCampaignScreen.RunStarted)),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(LoadoutStarted)));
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
            if (!____inHistory && !c.client && !c.PanelGrinding && !c.reservedLoadout && !c.network.CampaignSeed.HasValue &&
                c.network.ProfilesReady && c.network.Tracks.Count > 0 && ____loadout)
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
            if (screen.ReadyToGrind() || start.activeSelf) throw new InvalidOperationException("Unfunded lever enabled.");
            panel.GoToFacility(config,mode);
            if (reservedLoadout || !wallets.Deposit(network.LocalId,uint.MaxValue-1,item.cost) || !screen.ReadyToGrind() ||
                !start.activeSelf || label.text != item.cost.ToString("N0"))
                throw new InvalidOperationException("Loadout price check failed.");
            panel.GoToFacility(config,mode);
            if (!reservedLoadout || AvailableMoney != 0 || screen.ReadyToGrind() || start.activeSelf || label.text != 0.ToString("N0"))
                throw new InvalidOperationException("Missing loadout reservation.");
            Debug.Log($"[Loadout] Reserved {item.name} price={item.cost}");
        }
    }
}
