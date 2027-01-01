using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Footlong;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        internal enum CampaignDifficulty { Game, Easy, Normal, Hard }
        internal static ConfigEntry<CampaignDifficulty> CampaignLevel;
        internal static ConfigEntry<bool> FriendlySetting => friendlyFire;
    }

    internal sealed partial class CampaignTravel
    {
        internal static bool CampaignHost => active != null && !active.client && !active.network.Raid &&
            active.network.NextRaid == PoseSession.RaidSquads.Off && active.network.CampaignSeed.HasValue && !active.network.Sandbox;
        private RectTransform optionsPage;
        private FacilityCampaignScreen hostScreen;
        private FacilityKitView hostView;
        private FacilityLoadout hostChoice;
        private GameObject hostOverlay;
        private Button continueButton;
        private bool scriptedOpen;
        private int trialPageAt;
        private bool HostConfirmed(FacilityLoadout kit) => !hostScreen ||
            (hostView != null && hostChoice && hostChoice == kit && !optionsPage.gameObject.activeSelf);

        private void CloseOptions()
        {
            if (optionsPage) UnityEngine.Object.Destroy(optionsPage.gameObject);
            hostView?.Close();
            hostView = null;
            hostScreen = null;
            hostChoice = null;
            optionsPage = null;
        }

        private static void LeaveOptions() => active?.CloseOptions();

        private static void CampaignOpened(bool __runOriginal, FacilityPanel __instance, FacilityCampaignScreen ____campaignScreen)
        {
            var c = active;
            if (!__runOriginal || c == null || c.client || c.scriptedOpen || c.Unattended || c.network.CampaignSeed.HasValue ||
                (!OwnSaves.Active && !c.PaidTrial) || (c.smoke && !c.PaidTrial)) return;
            c.CloseOptions();
            c.hostScreen = ____campaignScreen;
            c.hostOverlay = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen),"_loadoutOverlay").GetValue(c.hostScreen);
            c.BuildOptions(__instance);
        }

        private void BuildOptions(FacilityPanel panel)
        {
            HubStyle.Find();
            var rect = (RectTransform)hostScreen.transform;
            float w = rect.rect.width, h = rect.rect.height;
            var root = optionsPage = HubStyle.Box(rect,"Campaign settings",0,0,w,h,HubStyle.Back).rectTransform;
            root.localPosition = rect.rect.center;
            HubStyle.Label(root,0,h*.435f,w*.5f,h*.09f,"CAMPAIGN",38,Color.white,true);
            RaidScreen.Button(root,-w*.39f,h*.435f,w*.16f,h*.08f,panel.GoToModeSelectionScreen).text = "Back";
            var labels = new List<Action>();
            int n = 0;
            void Add(string title,Func<string> value,Action click)
            {
                float x = n < 6 ? -w*.24f : w*.24f;
                float y = h*(.31f - .119f*(n++%6));
                var label = RaidScreen.Button(root,x,y,w*.465f,h*.103f,() => {
                    click();
                    foreach (var refresh in labels) refresh();
                });
                label.fontSize = 30;
                labels.Add(() => label.text = title + "    " + value());
            }
            void Toggle(string title, ConfigEntry<bool> entry, ConfigEntry<bool> power = null)
            {
                if (entry == null) return;
                Add(title,() => entry.Value && (power == null || power.Value) ? "ON" : "OFF",() => {
                    if (entry == LevelExtras.Doors && RunSquads.On.Value) return;
                    entry.Value = !entry.Value || (power != null && !power.Value);
                    if (power != null) power.Value = true;
                    if (RunSquads.On.Value) LevelExtras.Doors.Value = true;
                });
            }
            if (RunSquads.On.Value) LevelExtras.Doors.Value = true;
            Toggle("Bosses",RunSquads.On);
            Toggle("Destructible doors",LevelExtras.Doors);
            Toggle("Better guns at exits",LevelExtras.Guns);
            Toggle("Guaranteed shopkeepers",LevelExtras.Keepers);
            var level = PresencePlugin.CampaignLevel;
            Add("Difficulty",() => level.Value.ToString(),() => level.Value = (PresencePlugin.CampaignDifficulty)(((int)level.Value + 1)%4));
            Toggle("Friendly fire",PresencePlugin.FriendlySetting);
            if (Chainloader.PluginInfos.TryGetValue(ShuffleId,out var mod) && mod.Instance)
            {
                ConfigEntry<bool> Setting(string key) => mod.Instance.Config.TryGetEntry<bool>("Options",key,out var e) ? e : null;
                var power = Setting("On");
                foreach (var name in new[] { "Shuffle map order","Difficulty follows progress","Better loot chances","Gun rooms","New blueprints only","Keep taking blueprints" })
                    Toggle(name,Setting(name == "Better loot chances" ? "Tiered loot" : name == "New blueprints only" ? "Only new blueprints" : name),power);
            }
            if (n == 6) HubStyle.Label(root,w*.24f,0,w*.42f,h*.3f,"Facility Shuffle is unavailable.",30,HubStyle.Soft);
            foreach (var refresh in labels) refresh();
            var next = RaidScreen.Button(root,0,-h*.423f,w*.94f,h*.10f,OpenKits);
            next.text = "Continue";
            continueButton = next.transform.parent.GetComponent<Button>();
            Debug.Log($"[Loadout] Campaign settings={n}.");
        }

        private void OpenKits()
        {
            optionsPage.gameObject.SetActive(false);
            hostOverlay.SetActive(true);
            hostChoice = null;
            hostView ??= new FacilityKitView(hostScreen,hostOverlay,false,() => {
                hostChoice = null;
                hostOverlay.SetActive(false);
                optionsPage.gameObject.SetActive(true);
            });
            hostView.Show(null,0,AvailableMoney);
        }

        private bool TrialPage()
        {
            var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            if (!panel || !FieldVendos.TrialProfile("Host")) throw new InvalidOperationException("No lab host panel.");
            if (!hostScreen)
            {
                for (var t = panel.transform; t; t = t.parent) t.gameObject.SetActive(true);
                panel.GoToCampaignScreen();
                if (!hostScreen) throw new InvalidOperationException("Campaign options failed to open.");
                trialPageAt = Time.frameCount + 12;
                return false;
            }
            if (Time.frameCount < trialPageAt) return false;
            if (hostScreen.ReadyToGrind()) throw new InvalidOperationException("Lever enabled before choice.");
            if (hostView == null)
            {
                Button Option(string name) => optionsPage.GetComponentsInChildren<Button>().Single(b =>
                    b.GetComponentInChildren<TMPro.TMP_Text>().text.StartsWith(name + "    ",StringComparison.Ordinal));
                bool bosses = RunSquads.On.Value, doors = LevelExtras.Doors.Value;
                var toggle = Option("Bosses");
                var door = Option("Destructible doors");
                try
                {
                    if (bosses) toggle.onClick.Invoke();
                    if (LevelExtras.Doors.Value) door.onClick.Invoke();
                    if (RunSquads.On.Value || LevelExtras.Doors.Value) throw new InvalidOperationException("Cannot disable doors.");
                    toggle.onClick.Invoke();
                    door.onClick.Invoke();
                    if (!RunSquads.On.Value || !LevelExtras.Doors.Value) throw new InvalidOperationException("Bosses require doors.");
                }
                finally
                {
                    if (RunSquads.On.Value != bosses) toggle.onClick.Invoke();
                    if (LevelExtras.Doors.Value != doors) door.onClick.Invoke();
                }
                PresencePlugin.ShareRaidPicture(panel,"campaign-options.png");
                continueButton.onClick.Invoke();
                var back = hostOverlay.GetComponentsInChildren<Button>().Single(b =>
                    b.GetComponentInChildren<TMPro.TMP_Text>()?.text == "Back");
                back.onClick.Invoke();
                if (!optionsPage.gameObject.activeSelf || hostScreen.ReadyToGrind())
                    throw new InvalidOperationException("Campaign Back failed.");
                Debug.Log("[Loadout] PASS Bosses enabled doors and Back returned to options.");
                continueButton.onClick.Invoke();
                trialPageAt = Time.frameCount + 12;
                return false;
            }
            PresencePlugin.ShareRaidPicture(panel,"host-kit.png");
            Debug.Log("[Loadout] PASS Continue and lever blocked until selection");
            return true;
        }
    }
}
