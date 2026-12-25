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
            panel.GoToCampaignScreen();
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

        internal bool PullTrialHub()
        {
            var exit = TrialTarget(true);
            if (exit == null) return false;
            exit.Grinder.GrindPlayer();
            return true;
        }
    }
}
