using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private HubSettings settings;

        private void UpdateSettings(Player actor)
        {
            if (settings == null || !settings.Visible) return;
            bool joined = session != null && guest;
            settings.Items = shareItems.Value == Sharing.Mode.On;
            settings.Gear = shareGear.Value;
            settings.FireLocked = joined;
            settings.Fire = joined ? session.HostFriendlyFire ?? true : friendlyFire.Value;
            settings.Taken = TakenItems.Own.Entries;
            int action = settings.Input(actor, SettingsTrial());
            if (action == HubSettings.ShareItems) shareItems.Value = settings.Items ? Sharing.Mode.Off : Sharing.Mode.On;
            else if (action == HubSettings.ShareGear) shareGear.Value = !shareGear.Value;
            else if (action == HubSettings.FriendlyFire && !joined) friendlyFire.Value = !friendlyFire.Value;
            else if (settings.At(action) is { } entry)
                settings.Message = TakenItems.TakeBack(entry) ? entry.Name + " is in your inventory." : "That did not work. It is still listed here.";
        }

        private string SquadChoice => "Squads: " + (raidSquads == PoseSession.RaidSquads.Together ? "together" : raidSquads == PoseSession.RaidSquads.Pairs ? "pairs" : "alone");
        private void NextSquads() => raidSquads = raidSquads == PoseSession.RaidSquads.Alone ? PoseSession.RaidSquads.Together : raidSquads + 1;

        private bool StartRaid()
        {
            RaidMode.WithBots = raidBots.Value;
            return campaign.LaunchRaid(raidSquads);
        }

        private string RaidProblem()
        {
            if (session != null && guest) return "The host starts the raid.";
            if (session == null || campaign == null) return "Host a room on the multiplayer screen first.";
            return !session.PartyReady ? "Waiting for a player to connect..." : session.CampaignSeed.HasValue || campaign.PanelGrinding ? "Starting..." : null;
        }

        private void AttachRaidScreen()
        {
            if (!OwnSaves.Active) return;
            RaidScreen.Problem = RaidProblem;
            RaidScreen.Squads = () => SquadChoice;
            RaidScreen.Bots = () => raidBots.Value ? "Bots: on" : "Bots: off";
            RaidScreen.NextSquads = NextSquads;
            RaidScreen.NextBots = () => raidBots.Value = !raidBots.Value;
            RaidScreen.Launch = StartRaid;
            try
            {
                RaidScreen.Start();
                foreach (var panel in FindObjectsByType<FacilityPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None)) RaidScreen.Attach(panel);
            }
            catch (System.Exception error) { Debug.LogError("[Raid] Could not add the raid to the facility screen. " + error); }
        }

        private int SettingsTrial()
        {
            int press = settingsPress;
            settingsPress = -1;
            return press;
        }
    }
}
