using System;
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
        internal static Func<string> Kind = () => "", Choice = () => "", About = () => "", Status = () => null;
        internal static Action NextKind, NextChoice;
        internal static Func<bool> Launch;
        private static Harmony patch;
        private TMP_Text kind, choice, about, start;
        private FacilityPanel panel;
        private GameObject card, settings, kits;
        private Button next;
        private LoadoutList kitList;
        private FacilityKitView kitView;
        private FacilityLoadout selected;
        internal static FacilityLoadout Pick => Shown && Shown.kits && Shown.kits.activeSelf ? Shown.selected : null;
        internal static Func<bool> Busy = () => false;

        // For trials: a real click on the card, with everything that listens to it. True if the raid's page is what the lever uses then.
        internal bool TrialCard()
        {
            chosen = -1;
            panel.GoToModeSelectionScreen();
            var target = card.GetComponentInChildren<Button>(true).gameObject;
            var click = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { button = UnityEngine.EventSystems.PointerEventData.InputButton.Left };
            UnityEngine.EventSystems.ExecuteEvents.Execute(target, click, UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(target, click, UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(target, click, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
            bool good = current(panel) == this && Shown == this;
            Debug.Log($"[OwnTrial] {(good ? "PASS" : "FAIL")} the raid's card opens the raid: the lever uses {(current(panel) ? current(panel).GetType().Name : "nothing")}");
            return good;
        }
        internal static RaidScreen Shown { get; private set; }

        private static readonly AccessTools.FieldRef<FacilityPanel, FacilityPanelScreen> current = AccessTools.FieldRefAccess<FacilityPanel, FacilityPanelScreen>("_currentScreen");
        private static T Part<T>(FacilityPanel panel, string name) => (T)AccessTools.Field(typeof(FacilityPanel), name).GetValue(panel);

        internal static void Start()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.raidscreen");
            patch.Patch(AccessTools.Method(typeof(LoadoutGridItem),"OnClick"),
                postfix:new HarmonyMethod(typeof(RaidScreen),nameof(ChooseKit)));
            foreach (var name in new[] { nameof(FacilityPanel.GoToModeSelectionScreen), nameof(FacilityPanel.GoToCampaignScreen), nameof(FacilityPanel.GoToFreePlayScreen), nameof(FacilityPanel.GoToDailyRunScreen) })
                patch.Patch(AccessTools.Method(typeof(FacilityPanel), name), prefix: new HarmonyMethod(typeof(RaidScreen), nameof(Leave)));
            patch.Patch(AccessTools.Method(typeof(FacilityPanel), nameof(FacilityPanel.GoToFacility), Type.EmptyTypes), prefix: new HarmonyMethod(typeof(RaidScreen), nameof(PullLever)));
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
        }

        // One click on the raid's card must not open another page as well.
        private static int chosen = -1;
        private static bool Leave()
        {
            if (Time.frameCount == chosen) { Debug.Log("[Raid] Kept the raid's page."); return false; }
            if (Shown) Shown.Close();
            return true;
        }

        private static bool PullLever(FacilityPanel __instance)
        {
            Debug.Log($"[Raid] Lever pulled on {(current(__instance) ? current(__instance).GetType().Name : "no page")}.");
            if (!(current(__instance) is RaidScreen screen)) return true;
            chosen = -1;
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
            // The copied card must not also open the page that the first card belongs to.
            foreach (var trigger in card.GetComponentsInChildren<UnityEngine.EventSystems.EventTrigger>(true))
            {
                Debug.Log("[Raid] The card also had " + string.Join(", ", trigger.triggers.Select(t => $"{t.eventID}:{string.Join("+", Enumerable.Range(0, t.callback.GetPersistentEventCount()).Select(i => t.callback.GetPersistentMethodName(i)))}")));
                trigger.triggers = trigger.triggers.Where(t => t.eventID == UnityEngine.EventSystems.EventTriggerType.PointerEnter || t.eventID == UnityEngine.EventSystems.EventTriggerType.PointerExit).ToList();
            }
            Debug.Log("[Raid] Card parts: " + string.Join(", ", card.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b).Select(b => b.name + "/" + b.GetType().Name)));
            screen.card = card;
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
            settings = back.gameObject;
            about = HubStyle.Label(back, 0, 208, 1340, 120, "", 32, HubStyle.Soft);
            kind = Button(back, -345, 40, 660, 120, () => { NextKind?.Invoke(); Write(); });
            choice = Button(back, 345, 40, 660, 120, () => { NextChoice?.Invoke(); Write(); });
            var go = Button(back,0,-231,1350,84,OpenKits);
            go.text = "Continue";
            next = go.transform.parent.GetComponent<Button>();
            var bar = HubStyle.Box(back, "Start", 0, -110, 1350, 64, new Color(0, .533f, 1, .255f));
            start = HubStyle.Label(bar.transform, 0, 0, 1330, 60, "", 36, Color.white);
        }

        internal static TMP_Text Button(Transform parent, float x, float y, float w, float h, UnityEngine.Events.UnityAction press)
        {
            var box = HubStyle.Box(parent, "Option", x, y, w, h, Color.white);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box;
            var colors = button.colors;
            colors.normalColor = colors.selectedColor = new Color(.27f, .28f, .3f);
            colors.highlightedColor = new Color(.36f, .4f, .46f);
            colors.pressedColor = HubStyle.Accent;
            colors.disabledColor = new Color(.16f,.17f,.18f);
            colors.fadeDuration = 0;
            button.colors = colors;
            button.onClick.AddListener(press);
            var label = HubStyle.Label(box.transform, 0, 0, w - 30, h - 10, "", 40, Color.white);
            label.raycastTarget = false;
            return label;
        }

        private void OpenKits()
        {
            if (Busy()) return;
            settings.SetActive(false);
            selected = null;
            if (!kits)
            {
                // Keep the original grid, its preview loaders and its VR targets. The
                // raid owns a separate list so refreshes cannot change campaign prefs.
                var campaign = Part<FacilityCampaignScreen>(panel,"_campaignScreen");
                var template = (GameObject)AccessTools.Field(typeof(FacilityCampaignScreen),"_loadoutOverlay").GetValue(campaign);
                kits = Instantiate(template,transform,false);
                // The original sits in the right column of the campaign page.
                // Preserve that column when parenting it to the full raid page.
                var area = (RectTransform)kits.transform;
                area.anchorMin = new Vector2(.34f,.10f);
                area.anchorMax = new Vector2(.985f,.9f);
                area.offsetMin = area.offsetMax = Vector2.zero;
                foreach (var label in kits.GetComponentsInChildren<TMP_Text>(true))
                    if (label.text == "LOADOUT_HEADER") label.text = "Select Loadout";
                kitList = kits.GetComponentInChildren<LoadoutList>(true);
                // A campaign opened earlier may already have populated the template.
                foreach (var item in kitList.GetComponentsInChildren<LoadoutGridItem>(true))
                {
                    item.gameObject.SetActive(false);
                    Destroy(item.gameObject);
                }
                kitView = new FacilityKitView(campaign,kits,false,ShowSettings);
            }
            kits.SetActive(true);
            foreach (var item in kitList.GetComponentsInChildren<LoadoutGridItem>(true))
                item.gameObject.SetActive(false);
            kitList.Refresh();
            kitList.SetValue(null);
            Write();
        }

        private static void ChooseKit(LoadoutList ____list, FacilityLoadout ____loadout, bool ____locked)
        {
            if (!Shown || !Shown.kits || !Shown.kits.activeSelf || ____list != Shown.kitList ||
                ____locked || !____loadout || !____loadout.IsUnlocked() || ____list.CurrentLoadout != ____loadout || Busy()) return;
            Shown.selected = ____loadout;
            Shown.Write();
        }

        private void ShowSettings()
        {
            if (Busy() && kits && kits.activeSelf) return;
            selected = null;
            if (kits) kits.SetActive(false);
            settings.SetActive(true);
            Write();
        }

        internal void TrialPvE()
        {
            TrialSelect();
            if (!ReadyToGrind()) throw new InvalidOperationException("Room kit failed to enable lever.");
            var back = kits.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<TMP_Text>().text == "Back");
            back.onClick.Invoke();
            if (ReadyToGrind() || Pick || !settings.activeSelf) throw new InvalidOperationException("Stale kit after Back.");
            kind.transform.parent.GetComponent<Button>().onClick.Invoke();
            choice.transform.parent.GetComponent<Button>().onClick.Invoke();
            if (kind.text != "Mode: PvE" || choice.text != "Bots: on" || ReadyToGrind() ||
                settings.GetComponentsInChildren<Button>().Length != 3)
                throw new InvalidOperationException("Unexpected PvE controls or early lever.");
            Debug.Log("[Loadout] PASS raid Back cleared selection and PvE kept bots on.");
        }

        internal void TrialSelect()
        {
            if (ReadyToGrind()) throw new InvalidOperationException("Raid ready before Continue.");
            next.onClick.Invoke();
            if (ReadyToGrind() || kitList.CurrentLoadout) throw new InvalidOperationException("Missing raid loadout gate.");
            var free = kitList.GetComponentsInChildren<LoadoutGridItem>(true).Last(x =>
                ((FacilityLoadout)AccessTools.Field(typeof(LoadoutGridItem),"_loadout").GetValue(x))?.name == "FLoadout_0_Scavenger");
            AccessTools.Method(typeof(LoadoutGridItem),"OnClick").Invoke(free,null);
            if (!selected || selected != kitList.CurrentLoadout) throw new InvalidOperationException("Raid selection failed.");
            Debug.Log("[Loadout] PASS raid Continue and Scavenger selection.");
        }

        internal void Choose()
        {
            Debug.Log("[Raid] The page was chosen.");
            panel.GoToModeSelectionScreen();
            Part<FacilityModeSelectScreen>(panel, "_modeSelectScreen").Close();
            current(panel) = this;
            Part<GameObject>(panel, "_backButton").SetActive(true);
            Open();
            chosen = Time.frameCount;
        }

        public override void Open()
        {
            gameObject.SetActive(true);
            Shown = this;
            ShowSettings();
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
            kind.text = Kind();
            choice.text = Choice();
            about.text = About();
            start.text = Problem() ?? Status() ?? "";
            var bar = start.transform.parent.gameObject;
            if (bar.activeSelf != (start.text.Length > 0)) bar.SetActive(start.text.Length > 0);
            if (kits && kits.activeSelf)
                kitView.Show(selected,Cost,CampaignTravel.KitBalance,Problem() ?? Status());
        }

        // Never asked for: the lever goes through Launch.
        public override FacilityRun.Config GetConfig() => null;
        private int Cost => selected && selected.paid && CampaignTravel.CampaignMode().payForLoadouts ? selected.cost : 0;
        private bool Affordable => selected && Cost <= CampaignTravel.KitBalance;
        public override bool ReadyToGrind() => kits && kits.activeSelf && selected && selected.IsUnlocked() &&
            (Affordable || Busy()) && Problem() == null;
    }
}
