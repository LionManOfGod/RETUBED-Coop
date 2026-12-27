using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using ConfigPage = Footlong.VendOS.ConfiguR.ConfiguR;

namespace RetubedCoop
{
    // This player's own co-op settings, as a page in the game's options screen.
    internal static class OptionsPage
    {
        private const string Key = "lionmanofgod.coop";
        private static readonly List<(string Label, ConfigEntry<bool> Setting)> switches = new List<(string, ConfigEntry<bool>)>();
        private static ConfigEntry<MicMode> microphone;
        private static TMP_Text mic;
        private static bool on;
        private static ConfigPage tried;
        private static long triedAt;

        internal static void Open(ConfigEntry<MicMode> talk, params (string Label, ConfigEntry<bool> Setting)[] rows)
        {
            microphone = talk;
            switches.Clear();
            switches.AddRange(rows);
            if (on) return;
            on = true;
            ConfigPage.PortPagesRequested += Add;
            microphone.SettingChanged += Changed;
        }

        internal static void Close()
        {
            if (!on) return;
            on = false;
            ConfigPage.PortPagesRequested -= Add;
            microphone.SettingChanged -= Changed;
        }

        private static void Add(ConfigPage page)
        {
            if (page.PortTabs.ContainsKey(Key)) return;
            page.PortAddPage(Key, "Co-op");
            foreach (var (label, setting) in switches)
            {
                var row = page.PortAddRow(Key, page.PortTogglePrefab);
                row.SetValues(label, "Off", "On", () => setting.Value ? 1 : 0);
                row.OnChange.AddListener(value => setting.Value = value);
            }
            var button = page.PortAddRow(Key, page.PortSettingButtonPrefab);
            mic = button.GetComponentInChildren<TMP_Text>(true);
            button.onClick.AddListener(() =>
            {
                microphone.Value = microphone.Value == MicMode.HoldLeftStick ? MicMode.AlwaysOn :
                    microphone.Value == MicMode.AlwaysOn ? MicMode.Off : MicMode.HoldLeftStick;
            });
            AddBosses(page);
            Name();
            Debug.Log($"[Options] Co-op page added with {switches.Count} toggles.");
        }

        private const string BossKey = "lionmanofgod.coop.bosses";
        private static void AddBosses(ConfigPage page)
        {
            if (page.PortTabs.ContainsKey(BossKey)) return;
            page.PortAddPage(BossKey, "Bosses");
            var power = page.PortAddRow(BossKey, page.PortTogglePrefab);
            power.SetValues("Bosses in normal levels", "Off", "On", () => RunSquads.On.Value ? 1 : 0);
            power.OnChange.AddListener(value => RunSquads.On.Value = value);
            for (int i = 0; i < RunSquads.Bosses.Length; i++) Slide(page, $"Level {i + 1} {RunSquads.Bosses[i].Name} (%)", RunSquads.Chances[i]);
            Slide(page, "Additional squads (100 = usual, %)", RunSquads.Others);
        }

        private static void Slide(ConfigPage page, string label, ConfigEntry<int> setting)
        {
            int Snap(float value) => Mathf.Clamp(Mathf.RoundToInt(value / 5) * 5, 0, 100);
            var row = page.PortAddRow(BossKey, page.PortFreeSliderPrefab);
            var slider = row.GetComponentInChildren<UnityEngine.UI.Slider>(true);
            slider.wholeNumbers = true;
            row.RoundToInt = true;
            row.SetOptions(label, 0, 100, () => Snap(setting.Value));
            // The number beside it only follows a change.
            slider.SetValueWithoutNotify(slider.value == 0 ? 100 : 0);
            slider.value = Snap(setting.Value);
            row.OnChange.AddListener(value =>
            {
                int now = Snap(value);
                if (setting.Value != now) setting.Value = now;
                if (slider.value != now) slider.value = now;
            });
        }

        // Opens the options screen on a machine in the Hub, as a player does, and uses the page.
        internal static bool Trial(long now)
        {
            if (!tried)
            {
                foreach (var page in UnityEngine.Object.FindObjectsByType<ConfigPage>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (page.GetComponentInParent<Footlong.VendOS.VendOS>(true) && page.GetComponentInParent<Footlong.Vendo>(true) is { } machine && !machine.name.StartsWith("Friend's vendo")) { tried = page; break; }
                if (!tried) throw new InvalidOperationException("No options screen in the Hub.");
                triedAt = now;
                for (var part = tried.GetComponentInParent<Footlong.VendOS.VendOS>(true).transform; part; part = part.parent) part.gameObject.SetActive(true);
                return false;
            }
            if (now - triedAt > 20000) throw new TimeoutException("The options screen never opened.");
            if (!tried.VendOS || now - triedAt < 1500) return false;
            if (!tried.PortInitialized)
            {
                if (triedAt > 0 && !opened) { opened = true; tried.VendOS.NavigateAppState(tried, null); }
                return false;
            }
            if (!tried.PortTabs.TryGetValue(Key, out var tab)) throw new InvalidOperationException("There is no Co-op page.");
            tab.onClick.Invoke();
            int count = 0;
            foreach (var part in tried.PortTabRows(Key))
            {
                if (!part.TryGetComponent<Footlong.VendOS.UI.VendOSToggle>(out var toggle)) continue;
                string label = toggle.GetComponentInChildren<TMP_Text>(true).text;
                var setting = switches.Find(s => Array.Exists(toggle.GetComponentsInChildren<TMP_Text>(true), t => t.text == s.Label)).Setting;
                if (setting == null || toggle.IsOn != setting.Value) throw new InvalidOperationException("The page shows a setting wrong: " + label);
                bool was = setting.Value;
                if (was) toggle.ToggleOff(); else toggle.ToggleOn();
                if (setting.Value == was) throw new InvalidOperationException("The toggle changed nothing: " + label);
                if (was) toggle.ToggleOn(); else toggle.ToggleOff();
                count++;
            }
            var before = microphone.Value;
            for (int i = 0; i < 3; i++) mic.GetComponentInParent<UnityEngine.UI.Button>(true).onClick.Invoke();
            if (count != switches.Count || microphone.Value != before) throw new InvalidOperationException($"The page has {count} toggles, microphone={microphone.Value}.");
            Debug.Log($"[OwnTrial] PASS the options screen has a Co-op page with {count} working toggles.");
            int slides = 0;
            foreach (var part in tried.PortTabRows(BossKey)) if (part.GetComponentInChildren<UnityEngine.UI.Slider>(true)) slides++;
            if (slides != RunSquads.Bosses.Length + 1) throw new InvalidOperationException($"The Bosses page has {slides} sliders.");
            Debug.Log("[OwnTrial] PASS the options screen has a Bosses page.");
            Extras.Trial(tried);
            return true;
        }
        private static bool opened;

        // The wrist menu's Voice page changes it too.
        private static void Changed(object sender, EventArgs change) => Name();

        private static void Name()
        {
            if (mic) mic.text = "Microphone: " + (microphone.Value == MicMode.HoldLeftStick ? "hold left stick" : microphone.Value == MicMode.AlwaysOn ? "always on" : "off");
        }
    }
}
