using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ConfigPage = Footlong.VendOS.ConfiguR.ConfiguR;

namespace RetubedCoop
{
    // LionManOfGod's other mods, inside this one. Each is off until the player turns it on.
    // They are the files of their own releases and keep their IDs and settings files, so
    // everything here that looks for them finds them the same way. A mod that is also
    // installed by itself wins, and its switch is not shown.
    internal static class Extras
    {
        private const string Key = "lionmanofgod.coop.extras";
        private static readonly (string Id, string File, string Type, string Label, string Help)[] all =
        {
            (CampaignTravel.ShuffleId, "FacilityShuffle", "FacilityShuffle", "Facility Shuffle", "Shuffles the facility's maps and sets level sizes, enemies and loot. Everybody in a room needs the same choice."),
            ("local.retubed.sprintbob", "SprintBob", "SprintBob", "Sprint Bob", "Bob your head to run faster."),
            ("local.retubed.hitfeedback", "HitFeedback", "HitFeedback", "Hit feedback and regen", "Hits sound as hard as they are, and health comes back slowly. In co-op the host's healing counts for everybody."),
            ("local.retubed.quietfacility", "QuietFacility", "QuietFacility.Plugin", "Quiet Facility", "Music only plays when enemies are after you."),
            ("local.retubed.dispenserammo", "DispenserAmmo", "DispenserAmmo", "Plain dispenser ammo", "Ammo dispensers give conventional rounds.")
        };
        private static readonly List<(string Label, ConfigEntry<bool> Setting)> rows = new List<(string, ConfigEntry<bool>)>();

        // Facility Shuffle loads before this mod's own changes to the game, as it does when it is
        // installed separately. The others come after every installed plugin.
        internal static void OpenFirst(ConfigFile file) => Open(file, true);
        internal static void Open(ConfigFile file)
        {
            Open(file, false);
            if (rows.Count > 0) ConfigPage.PortPagesRequested += Add;
        }

        private static void Open(ConfigFile file, bool first)
        {
            var place = AccessTools.PropertySetter(typeof(PluginInfo), nameof(PluginInfo.Location));
            foreach (var mod in all)
            {
                if (mod.Id == CampaignTravel.ShuffleId != first) continue;
                var wanted = file.Bind("Extra mods", mod.Label, false, mod.Help + " Changes after a restart. Not used while the separate mod is installed.");
                if (Chainloader.PluginInfos.ContainsKey(mod.Id)) { Debug.Log($"[Extras] {mod.Label} is installed separately."); continue; }
                rows.Add((mod.Label, wanted));
                if (!wanted.Value) continue;
                try
                {
                    var type = Assembly.Load(Read(mod.File)).GetType(mod.Type, true);
                    var plugin = (BaseUnityPlugin)Chainloader.ManagerObject.AddComponent(type);
                    // The mod loader does this for the plugins it finds itself.
                    place.Invoke(plugin.Info, new object[] { typeof(Extras).Assembly.Location });
                    Chainloader.PluginInfos[mod.Id] = plugin.Info;
                    Debug.Log($"[Extras] {plugin.Info.Metadata.Name} {plugin.Info.Metadata.Version} is on.");
                }
                catch (Exception error) { Debug.LogError($"[Extras] {mod.Label} did not start: {error}"); }
            }
        }

        internal static void Close() => ConfigPage.PortPagesRequested -= Add;

        // The switches as a player uses them, on the options screen that is open.
        internal static void Trial(ConfigPage page)
        {
            if (rows.Count == 0) return;
            page.PortTabs[Key].onClick.Invoke();
            int count = 0;
            foreach (var part in page.PortTabRows(Key))
            {
                if (!part.TryGetComponent<Footlong.VendOS.UI.VendOSToggle>(out var toggle)) continue;
                var setting = rows[count++].Setting;
                bool was = setting.Value;
                if (toggle.IsOn != was) throw new InvalidOperationException("The page shows an extra mod wrong: " + setting.Definition.Key);
                if (was) toggle.ToggleOff(); else toggle.ToggleOn();
                if (setting.Value == was) throw new InvalidOperationException("The switch changed nothing: " + setting.Definition.Key);
                if (was) toggle.ToggleOn(); else toggle.ToggleOff();
            }
            if (count != rows.Count) throw new InvalidOperationException($"The page has {count} of {rows.Count} extra mods.");
            Debug.Log($"[OwnTrial] PASS the options screen has {count} working switches for the extra mods.");
        }

        private static byte[] Read(string name)
        {
            using var stream = typeof(Extras).Assembly.GetManifestResourceStream("mods/" + name + ".dll");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private static void Add(ConfigPage page)
        {
            if (page.PortTabs.ContainsKey(Key)) return;
            page.PortAddPage(Key, "Extra mods");
            foreach (var (label, setting) in rows)
            {
                var row = page.PortAddRow(Key, page.PortTogglePrefab);
                row.SetValues(label + " (restart)", "Off", "On", () => setting.Value ? 1 : 0);
                row.OnChange.AddListener(value => setting.Value = value);
            }
            Debug.Log($"[Extras] Page added with {rows.Count} mods.");
        }
    }
}
