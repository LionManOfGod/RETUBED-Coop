using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Levers in a room whose host nobody plays.
    internal sealed partial class CampaignTravel
    {
        private const uint RandomWeather = 256, FixedSeed = 512, WithBots = 256;
        private bool Unattended => !client && network.Server;
        // Guest: the levers work here, by way of the server.
        private bool Asks => client && network.MayPull && !network.CampaignSeed.HasValue;
        // The kind of loadout the player who pulled had chosen. Everybody pays their own.
        private uint askedLoadout;
        private bool asking;
        // Host of a room that another player leads: the levers are theirs.
        private bool Held
        {
            get
            {
                if (client || asking || goNow || pull != null || !network.LeaderHere) return false;
                Notice = (network.NameOf(network.LeaderId) ?? "Another player") + " leads this room and pulls the levers.";
                return true;
            }
        }

        private void AskCampaign(FacilityRun.Config config)
        {
            var asked = PullOf(config);
            if (asked.Kind != 0) network.PullLever(asked);
        }

        private PoseSession.LeverPull PullOf(FacilityRun.Config config)
        {
            int index = Array.IndexOf(Campaigns(), config.GetCampaign());
            if (index < 0) return default;
            var item = config.GetLoadout();
            return new PoseSession.LeverPull(PoseSession.Lever.Campaign, (uint)index | (config.randomizeWeather ? RandomWeather : 0) |
                (config.randomizeSeed ? 0 : FixedSeed), (uint)config.seed, item ? LoadoutId(item) : 0);
        }

        private void AskRange(SceneDef place)
        {
            Notice = null;
            if (place && SandboxMaps().Contains(place)) network.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Range, (uint)MapKey(place)));
            else Notice = OnePlayer;
        }

        internal void AskRaid(PoseSession.RaidSquads squads, bool bots) =>
            network.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Raid, (uint)squads | (bots ? WithBots : 0)));

        // Everybody left, or somebody pulled again: the countdown ends without a level.
        internal void CallOff()
        {
            if (!Counting) return;
            counted = null;
            network.CountLevel(time, false);
            Debug.Log("[Server] Called off.");
        }

        private PoseSession.LeverPull PullOf(SceneDef place) => place && SandboxMaps().Contains(place) ? new PoseSession.LeverPull(PoseSession.Lever.Range, (uint)MapKey(place)) : default;

        // The room came back to this PC. What the lever was for starts here after all.
        internal bool LaunchAfter(PoseSession.LeverPull asked)
        {
            if (client || PanelGrinding || Counting || network.CampaignSeed.HasValue || !network.PartyReady) return false;
            AtOnce = asking = true;
            try { return Launch(asked); }
            finally { AtOnce = asking = false; }
        }

        // Server: true when this pull needs no other try.
        internal bool LaunchAsked(PoseSession.LeverPull asked)
        {
            if (!Unattended && !network.LeaderHere || PanelGrinding || Counting || network.CampaignSeed.HasValue || !network.PartyReady) return false;
            askedLoadout = 0;
            asking = true;
            try { return Launch(asked); }
            finally { asking = false; }
        }

        private bool Launch(PoseSession.LeverPull asked)
        {
            if (asked.Kind == PoseSession.Lever.Campaign)
            {
                var all = Campaigns();
                int index = (int)(asked.A & 255);
                if (index >= all.Length) return true;
                int seed = (asked.A & FixedSeed) != 0 ? (int)asked.B : BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0);
                Load(seed, false, 0, all[index], (asked.A & RandomWeather) != 0, HostKit());
                askedLoadout = asked.C;
            }
            else if (asked.Kind == PoseSession.Lever.Raid)
            {
                var squads = (PoseSession.RaidSquads)(asked.A & 255);
                if (squads != PoseSession.RaidSquads.Together && squads != PoseSession.RaidSquads.Pairs && squads != PoseSession.RaidSquads.Alone) return true;
                RaidMode.WithBots = (asked.A & WithBots) != 0;
                LaunchRaid(squads);
            }
            else if (asked.Kind == PoseSession.Lever.Range)
            {
                var place = SandboxMaps().FirstOrDefault(s => MapKey(s) == (int)asked.A);
                if (!place) return true;
                var panel = Panels().FirstOrDefault(p => Mode(p) == place.GameMode && Machine(p) && Machine(p).isActiveAndEnabled);
                if (panel)
                {
                    panel.LoadSceneDefPage(place);
                    panel.GoToDestination();
                }
                else LaunchPlace(place);
            }
            return true;
        }

        // The desktop Hub can come with that machine switched off.
        private void LaunchPlace(SceneDef place)
        {
            if (!AllowSandbox() || !CountFirst(() => LaunchPlace(place))) return;
            sandboxMap = place;
            network.StartSandbox(MapKey(place), time);
        }

        // Nobody is there to take a starting kit, and a spare one would lie about for the others.
        private static bool NoKit(ref FacilitySpawnRoom.StartingEquipment __result)
        {
            if (active?.Unattended != true) return true;
            __result = null;
            return false;
        }

        // As a guest does it: the facility screen, a free loadout, the lever.
        internal void OpenLeaderTrial()
        {
            var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            for (var t = panel.transform; t; t = t.parent) t.gameObject.SetActive(true);
            panel.GoToCampaignScreen();
        }

        internal void PullServerTrial(int seed)
        {
            var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            if (client || !hostScreen) panel.GoToCampaignScreen();
            var screen = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel), "_currentScreen").GetValue(panel);
            var mode = CampaignMode();
            var road = ContentLoadManager.GetAssetsOfType<FacilityCampaign>().Single(x => x.RefId.ToString() == "extref://footlong.base/FCampaign_Main");
            var free = mode.GetLoadouts().First(x => x.GetAsset() is { paid: false } item && item.IsUnlocked()).GetAsset();
            if (hostScreen == screen && hostScreen)
            {
                if (screen.ReadyToGrind()) throw new InvalidOperationException("Lever enabled before Continue.");
                continueButton.onClick.Invoke();
                free = mode.GetLoadouts().Select(x => x.GetAsset()).First(x => x && !x.paid && x.IsUnlocked() && x != Scavenger(mode));
                var list = (LoadoutList)AccessTools.Field(typeof(FacilityCampaignScreen), "_loadoutList").GetValue(screen);
                list.Refresh();
                var option = list.GetComponentsInChildren<LoadoutGridItem>(true)
                    .Last(x => (FacilityLoadout)AccessTools.Field(typeof(LoadoutGridItem), "_loadout").GetValue(x) == free);
                AccessTools.Method(typeof(LoadoutGridItem), "OnClick").Invoke(option, null);
                if (!HostConfirmed(free)) throw new InvalidOperationException("Transfer trial did not select a kit.");
                Debug.Log("[Loadout] Leader chose " + free.name);
            }
            else AccessTools.Field(typeof(FacilityCampaignScreen), "_loadout").SetValue(screen, free);
            AccessTools.Field(typeof(FacilityCampaignScreen), "_campaign").SetValue(screen, road);
            var lever = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen), "_startContainer").GetValue(screen);
            if (!screen.ReadyToGrind() || !lever.activeSelf) throw new InvalidOperationException($"No start handle. Selected={screen.GetConfig().GetLoadout()} expected={free} party={network.PartyReady} waiting={WaitingForBlueprints} grinding={PanelGrinding}.");
            panel.GoToFacility(new FacilityRun.Config { mode = mode.RefId, campaign = road.RefId, isMultiLevelRun = true,
                randomizeSeed = false, seed = seed, loadout = free.RefId }, mode);
        }

        internal string PullRangeTrial(string name = "")
        {
            var panel = Panels().First(p => Machine(p) && Machine(p).isActiveAndEnabled && SandboxMaps().Any(s => s.GameMode == Mode(p) && s.name.Contains(name)));
            var place = SandboxMaps().First(s => s.GameMode == Mode(panel) && s.name.Contains(name));
            panel.LoadSceneDefPage(place);
            panel.GoToDestination();
            return place.RefId.ToString();
        }
    }
}
