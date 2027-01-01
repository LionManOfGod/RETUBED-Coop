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
            bool joined = session != null && (guest ? !session.MayPull || session.Server : session.LeaderHere);
            settings.FireLocked = joined;
            settings.Fire = joined && guest ? session.HostFriendlyFire ?? true : friendlyFire.Value;
            settings.Taken = TakenItems.Own.Entries;
            int action = settings.Input(SettingsTrial());
            if (action == HubSettings.FriendlyFire && !joined) friendlyFire.Value = !friendlyFire.Value;
            else if (settings.At(action) is { } entry)
                settings.Message = TakenItems.TakeBack(entry) ? entry.Name + " is in your inventory." : "That did not work. It is still listed here.";
        }

        private string SquadChoice => "Squads: " + (raidSquads != PoseSession.RaidSquads.Alone ? "pairs" : "alone");

        private void AttachRaidScreen()
        {
            if (!OwnSaves.Active) return;
            RaidScreen.Busy = () => RaidBusy;
            RaidScreen.Problem = RaidProblem;
            RaidScreen.Kind = KindText;
            RaidScreen.Choice = ChoiceText;
            RaidScreen.About = AboutText;
            RaidScreen.Status = RaidStatus;
            RaidScreen.NextKind = NextKind;
            RaidScreen.NextChoice = NextChoice;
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
