using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // Raid as a mode on the facility's own screen, beside Campaign, Free Play and Daily Run.
    // The lever starts it. Everything here is made from copies of that screen's own parts.
    internal sealed class RaidScreen : FacilityPanelScreen
    {
        internal static Func<string> Problem = () => "Host a room on the multiplayer screen first.";
        internal static Func<string> Squads = () => "", Bots = () => "";
        internal static Action NextSquads, NextBots;
        internal static Func<bool> Launch;
        private static Harmony patch;
        private TMP_Text squads, bots, start;
        private FacilityPanel panel;
        internal static RaidScreen Shown { get; private set; }

        private static readonly AccessTools.FieldRef<FacilityPanel, FacilityPanelScreen> current = AccessTools.FieldRefAccess<FacilityPanel, FacilityPanelScreen>("_currentScreen");
        private static T Part<T>(FacilityPanel panel, string name) => (T)AccessTools.Field(typeof(FacilityPanel), name).GetValue(panel);

        internal static void Start()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.raidscreen");
            foreach (var name in new[] { nameof(FacilityPanel.GoToModeSelectionScreen), nameof(FacilityPanel.GoToCampaignScreen), nameof(FacilityPanel.GoToFreePlayScreen), nameof(FacilityPanel.GoToDailyRunScreen) })
                patch.Patch(AccessTools.Method(typeof(FacilityPanel), name), prefix: new HarmonyMethod(typeof(RaidScreen), nameof(Leave)));
            patch.Patch(AccessTools.Method(typeof(FacilityPanel), nameof(FacilityPanel.GoToFacility), Type.EmptyTypes), prefix: new HarmonyMethod(typeof(RaidScreen), nameof(PullLever)));
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
        }

        private static void Leave() { if (Shown) Shown.Close(); }

        private static bool PullLever(FacilityPanel __instance)
        {
            if (!(current(__instance) is RaidScreen screen)) return true;
            if (!screen.ReadyToGrind() || Launch?.Invoke() != true) AccessTools.Method(typeof(HubPanel), "DoErrorSound").Invoke(__instance, null);
            return false;
        }

        // Adds the card and the page behind it. Once for each time the Hub loads.
        internal static RaidScreen Attach(FacilityPanel panel)
        {
            var modes = Part<FacilityModeSelectScreen>(panel, "_modeSelectScreen");
            var campaign = Part<FacilityCampaignScreen>(panel, "_campaignScreen");
            var cards = modes ? modes.GetComponentsInChildren<FacilityModeButton>(true) : null;
            if (cards == null || cards.Length == 0 || !campaign) return null;
            var old = panel.GetComponentInChildren<RaidScreen>(true);
            if (old) return old;

            var page = new GameObject("RaidScreen", typeof(RectTransform));
            page.SetActive(false);
            var rect = (RectTransform)page.transform;
            rect.SetParent(campaign.transform.parent, false);
            rect.SetSiblingIndex(campaign.transform.GetSiblingIndex() + 1);
            var like = (RectTransform)campaign.transform;
            rect.anchorMin = like.anchorMin;
            rect.anchorMax = like.anchorMax;
            rect.offsetMin = like.offsetMin;
            rect.offsetMax = like.offsetMax;
            // The laser and the finger find buttons through the same parts as on the other pages.
            page.AddComponent<Canvas>();
            foreach (var caster in campaign.GetComponents<GraphicRaycaster>()) page.AddComponent(caster.GetType());
            foreach (var caster in campaign.GetComponents<UnityEngine.EventSystems.BaseRaycaster>())
                if (!page.GetComponent(caster.GetType())) page.AddComponent(caster.GetType());
            var screen = page.AddComponent<RaidScreen>();
            screen.panel = panel;
            screen.Fill(campaign);

            // A copy of a mode's card, with its own words and picture.
            var card = Instantiate(cards[0].gameObject, cards[0].transform.parent);
            card.name = "Raid";
            var words = card.GetComponentInChildren<TMP_Text>(true);
            if (card.TryGetComponent<FacilityModeButton>(out var native)) DestroyImmediate(native);
            words.text = "Raid\n<size=28><color=#ddd>Multiplayer. Squads fight over one big facility.\nGet in, take what you find, get out.</color></size>";
            var art = card.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i.sprite && i.sprite.name.StartsWith("icon_gamemode"));
            if (art) art.color = new Color(1, .42f, .3f);
            foreach (var button in card.GetComponentsInChildren<Button>(true))
            {
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(screen.Choose);
            }
            Debug.Log("[Raid] Added to the facility's modes.");
            return screen;
        }

        private void Fill(FacilityCampaignScreen campaign)
        {
            HubStyle.Find();
            var back = HubStyle.Box(transform, "Main", 0, 0, 0, 0, new Color(.2f, .2f, .2f, .6f)).rectTransform;
            back.anchorMin = Vector2.zero;
            back.anchorMax = Vector2.one;
            back.offsetMin = new Vector2(20, 20);
            back.offsetMax = new Vector2(-20, -72);
            HubStyle.Label(back, 0, 208, 1340, 110,
                "Up to four squads start in different corners of one large facility and fight over what is in it. Leave through an exit to keep what you carry. Die and it stays behind.",
                32, HubStyle.Soft);
            squads = Button(back, -345, 40, 660, 120, () => { NextSquads?.Invoke(); Write(); });
            bots = Button(back, 345, 40, 660, 120, () => { NextBots?.Invoke(); Write(); });
            var bar = HubStyle.Box(back, "Start", 0, -246, 1350, 64, new Color(0, .533f, 1, .255f));
            start = HubStyle.Label(bar.transform, 0, 0, 1330, 60, "", 36, Color.white);
        }

        private static TMP_Text Button(Transform parent, float x, float y, float w, float h, UnityEngine.Events.UnityAction press)
        {
            var box = HubStyle.Box(parent, "Option", x, y, w, h, Color.white);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box;
            var colors = button.colors;
            colors.normalColor = colors.selectedColor = new Color(.27f, .28f, .3f);
            colors.highlightedColor = new Color(.36f, .4f, .46f);
            colors.pressedColor = HubStyle.Accent;
            button.colors = colors;
            button.onClick.AddListener(press);
            var label = HubStyle.Label(box.transform, 0, 0, w - 30, h - 10, "", 40, Color.white);
            label.raycastTarget = false;
            return label;
        }

        internal void Choose()
        {
            panel.GoToModeSelectionScreen();
            Part<FacilityModeSelectScreen>(panel, "_modeSelectScreen").Close();
            current(panel) = this;
            Part<GameObject>(panel, "_backButton").SetActive(true);
            Open();
        }

        public override void Open()
        {
            gameObject.SetActive(true);
            Shown = this;
            Part<TMP_Text>(panel, "_titleText").text = "Raid";
            Write();
        }

        public override void Close()
        {
            gameObject.SetActive(false);
            if (Shown == this) Shown = null;
        }

        private void Update() => Write();

        private void Write()
        {
            squads.text = Squads();
            bots.text = Bots();
            start.text = Problem() ?? "PULL LEVER TO BEGIN";
        }

        // Never asked for: the lever goes through Launch.
        public override FacilityRun.Config GetConfig() => null;
        public override bool ReadyToGrind() => Problem() == null;
    }
}
