using System;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        // Presses the real campaign panel for a disposable own-save trial.
        internal void StartOwnTrial()
        {
            var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            CloseOptions();
            scriptedOpen = true;
            try { panel.GoToCampaignScreen(); }
            finally { scriptedOpen = false; }
            var screen = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel),"_currentScreen").GetValue(panel);
            var mode = System.Linq.Enumerable.Single(ContentLoadManager.GetAssetsOfType<FacilityGameMode>(),
                x => x.RefId.ToString() == "extref://footlong.base/FacilityGameMode/FGM_Campaign");
            var free = System.Linq.Enumerable.First(mode.GetLoadouts(),x => x.GetAsset() is { paid: false } item && item.IsUnlocked()).GetAsset();
            AccessTools.Field(typeof(FacilityCampaignScreen),"_loadout").SetValue(screen,free);
            var lever = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen),"_startContainer").GetValue(screen);
            if (!screen.ReadyToGrind() || !lever.activeSelf) throw new InvalidOperationException("The start handle is not available.");
            Load(-2000510018,false,0);
            if (!PanelGrinding && !Counting) throw new InvalidOperationException("The start handle did nothing.");
        }

        // Without a room: the game's own panel starts the level.
        internal static void StartSoloTrial()
        {
            const string prefix = "extref://footlong.base/";
            var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            panel.GoToCampaignScreen();
            var mode = System.Linq.Enumerable.Single(ContentLoadManager.GetAssetsOfType<FacilityGameMode>(), x => x.RefId.ToString() == prefix + "FacilityGameMode/FGM_Campaign");
            var road = System.Linq.Enumerable.Single(ContentLoadManager.GetAssetsOfType<FacilityCampaign>(), x => x.RefId.ToString() == prefix + "FCampaign_Main");
            var free = System.Linq.Enumerable.First(mode.GetLoadouts(),x => x.GetAsset() is { paid: false } item && item.IsUnlocked()).GetAsset();
            var screen = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel),"_currentScreen").GetValue(panel);
            AccessTools.Field(typeof(FacilityCampaignScreen),"_loadout").SetValue(screen,free);
            AccessTools.Field(typeof(FacilityCampaignScreen),"_campaign").SetValue(screen,road);
            panel.GoToFacility(new FacilityRun.Config { mode = mode.RefId, campaign = road.RefId, isMultiLevelRun = true,
                randomizeSeed = false, seed = -2000510018, loadout = free.RefId }, mode);
        }

        internal bool PullTrialHub()
        {
            var exit = TrialTarget(true);
            if (exit == null) return false;
            exit.Grinder.GrindPlayer();
            return true;
        }
    }
}
