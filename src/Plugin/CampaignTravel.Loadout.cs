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
        private bool LoadoutTrial => smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOADOUT") == "1";

        private void PatchLoadout()
        {
            network.PickedLoadout = PickedLoadout;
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

        private FacilityLoadout ownLoadout;
        private long loadoutUntil, soldUntil, soldNext, pickUntil;
        private bool soldLoadout;

        // Balances do not arrive while a guest is loading.
        private void PublishSales(long now)
        {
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

        private static FacilityGameMode CampaignMode() => ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
            .Single(x => x.RefId.ToString() == "extref://footlong.base/FacilityGameMode/FGM_Campaign");

        // Host: the price comes from the host's own copy of the loadout.
        private bool ChargeLoadout(ulong player, uint id, int price)
        {
            var item = ContentLoadManager.GetAssetsOfType<FacilityLoadout>().FirstOrDefault(x => x && LoadoutId(x) == id);
            if (!item || Price(item, CampaignMode()) != price || !wallets.Withdraw(player, price, () => true)) return false;
            soldLoadout = true;
            Debug.Log($"[Loadout] Player={player} paid {price} for {item.name}");
            return true;
        }

        // Every player rolls items of their own from the kind the host picked.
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

        // Guest: the kind of loadout the host picked for this run.
        // True while the host has not answered about it or about the money.
        private bool ChoosingLoadout(long now)
        {
            if (!client || Rejoining != null || Transit.ResumeStage > 0) return false;
            if (loadoutUntil == 0)
            {
                if (pickUntil == 0) pickUntil = now + 8000;
                if (!network.AskHostLoadout(now) && now < pickUntil) return true;
                uint kind = network.HostLoadout;
                var picked = kind == 0 ? null : ContentLoadManager.GetAssetsOfType<FacilityLoadout>().FirstOrDefault(x => x && LoadoutId(x) == kind);
                var mode = CampaignMode();
                loadoutUntil = now;
                if (LoadoutTrial)
                {
                    if (!picked || !picked.paid) throw new InvalidOperationException("The guest did not learn the host's loadout.");
                    if (!picked.IsUnlocked()) FlagManager.SetFlagValue(picked.unlockFlag.GetAsset(), 1);
                    soloBefore = network.LocalBalance;
                }
                Debug.Log($"[Loadout] The host picked {(picked ? picked.name : "nothing known")}.");
                if (!picked) return false;
                int price = Price(picked, mode);
                if (price > 0 && !network.AskLoadout(LoadoutId(picked), price, now))
                {
                    Debug.Log($"[Loadout] Cannot pay {price} for {picked.name}. Using the free loadout.");
                    return false;
                }
                ownLoadout = picked;
                if (price > 0) loadoutUntil = now + 8000;
            }
            if (loadoutUntil <= now && network.LoadoutPaid == null && ownLoadout && Price(ownLoadout, CampaignMode()) > 0) ownLoadout = null;
            if (loadoutUntil > now && network.LoadoutPaid == null) return true;
            if (loadoutUntil > now && network.LoadoutPaid == false) ownLoadout = null;
            network.CloseLoadout();
            Debug.Log($"[Loadout] Guest takes {(ownLoadout ? ownLoadout.name : "the free loadout")} paid={network.LoadoutPaid == true}");
            if (LoadoutTrial)
            {
                if (!ownLoadout || network.LoadoutPaid != true) throw new InvalidOperationException("The guest could not pay for its loadout.");
                Debug.Log($"[Loadout] PASS guest paid {ownLoadout.cost} of {soloBefore} for {ownLoadout.name}");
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
            if (!____inHistory && (!c.client || c.Asks) && !c.PanelGrinding && !c.reservedLoadout && !c.network.CampaignSeed.HasValue &&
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
            if (screen.ReadyToGrind() || start.activeSelf) throw new InvalidOperationException("Unfunded lever enabled.");
            panel.GoToFacility(config,mode);
            if (reservedLoadout || !wallets.Deposit(network.LocalId,uint.MaxValue-1,item.cost) || !screen.ReadyToGrind() ||
                !start.activeSelf || label.text != item.cost.ToString("N0"))
                throw new InvalidOperationException("Loadout price check failed.");
            uint gift = uint.MaxValue - 20;
            foreach (ulong player in network.Tracks.Keys)
                if (!wallets.Deposit(player,gift--,item.cost)) throw new InvalidOperationException("Guest funding failed.");
            network.PublishBalances(wallets);
            panel.GoToFacility(config,mode);
            if (!reservedLoadout || AvailableMoney != 0 || screen.ReadyToGrind() || start.activeSelf || label.text != 0.ToString("N0"))
                throw new InvalidOperationException("Missing loadout reservation.");
            Debug.Log($"[Loadout] Reserved {item.name} price={item.cost}");
        }
    }
}
