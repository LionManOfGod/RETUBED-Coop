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
            (Sprint, "SprintBob", "SprintBob", "Sprint Bob", "Bob your head to run faster. While it is on, the stick does not sprint."),
            ("local.retubed.hitfeedback", "HitFeedback", "HitFeedback", "Hit feedback and regen", "Hits sound as hard as they are, and health comes back slowly. In co-op the host's healing counts for everybody."),
            ("local.retubed.quietfacility", "QuietFacility", "QuietFacility.Plugin", "Quiet Facility", "Music only plays when enemies are after you."),
            ("local.retubed.dispenserammo", "DispenserAmmo", "DispenserAmmo", "Plain dispenser ammo", "Ammo dispensers give conventional rounds.")
        };
        // Always loaded, since its own page has a switch that works right away.
        private const string Sprint = "local.retubed.sprintbob";
        private static ConfigEntry<bool> bob;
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
                bool live = mod.Id == Sprint;
                var wanted = file.Bind("Extra mods", mod.Label, false, mod.Help + (live ? "" : " Changes after a restart.") + " Not used while the separate mod is installed.");
                if (Chainloader.PluginInfos.ContainsKey(mod.Id)) { Debug.Log($"[Extras] {mod.Label} is installed separately."); continue; }
                if (!live) rows.Add((mod.Label, wanted));
                if (!wanted.Value && !live) continue;
                try
                {
                    var type = Assembly.Load(Read(mod.File)).GetType(mod.Type, true);
                    var plugin = (BaseUnityPlugin)Chainloader.ManagerObject.AddComponent(type);
                    // The mod loader does this for the plugins it finds itself.
                    place.Invoke(plugin.Info, new object[] { typeof(Extras).Assembly.Location });
                    Chainloader.PluginInfos[mod.Id] = plugin.Info;
                    if (live && plugin.Config.TryGetEntry("Movement", "On", out bob))
                    {
                        bob.Value = wanted.Value;
                        bob.SettingChanged += (sender, change) => wanted.Value = bob.Value;
                    }
                    Debug.Log($"[Extras] {plugin.Info.Metadata.Name} {plugin.Info.Metadata.Version} is {(wanted.Value ? "on" : "loaded, but off")}.");
                }
                catch (Exception error) { Debug.LogError($"[Extras] {mod.Label} did not start: {error}"); }
            }
        }

        // Loaded, but switched off on its own page.
        internal static bool Idle(string id) => id == Sprint && bob != null && !bob.Value;
        // For the server's window. Both change after a restart.
        internal static IReadOnlyList<(string Label, ConfigEntry<bool> Setting)> Switches => rows;
        internal static bool Loaded(string label)
        {
            foreach (var mod in all) if (mod.Label == label) return Chainloader.PluginInfos.ContainsKey(mod.Id);
            return false;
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
            BobTrial(page);
        }

        // Clicks and pushes the stick for real, with Sprint Bob on, off, and on in a raid against strangers.
        internal static void BobTrial(ConfigPage page)
        {
            if (bob == null || !page.PortTabs.TryGetValue(Sprint, out var tab)) throw new InvalidOperationException("There is no Sprint Bob page.");
            tab.onClick.Invoke();
            Footlong.VendOS.UI.VendOSToggle power = null;
            int lines = 0;
            foreach (var part in page.PortTabRows(Sprint)) { lines++; if (!power) part.TryGetComponent(out power); }
            if (lines != 1) throw new InvalidOperationException($"The Sprint Bob page has {lines} rows.");
            if (!power || power.IsOn != bob.Value) throw new InvalidOperationException("The Sprint Bob switch is missing or wrong.");
            bool was = bob.Value;
            var walker = UnityEngine.Object.FindFirstObjectByType<Footlong.LocomotionController>();
            var step = AccessTools.Method(typeof(Footlong.LocomotionController), "FixedUpdate");
            var sprinting = AccessTools.PropertySetter(typeof(Footlong.LocomotionController), nameof(Footlong.LocomotionController.Sprinting));
            var cc = AccessTools.Field(typeof(Footlong.LocomotionController), "cc").GetValue(walker);
            var move = AccessTools.Field(cc.GetType(), "moveVector");
            var (toggle, mode, smooth, moved) = (walker.sprintToggle, walker.smoothMoveMode, walker.smoothMoveEnabled, move.GetValue(cc));
            // The head of a desktop player is as low as a crouching one's, which limits the speed.
            var crouch = AccessTools.Field(typeof(Footlong.LocomotionController), "speedClampByHeadHeight");
            var limited = crouch.GetValue(walker);
            var hooks = new Harmony("lionmanofgod.coop.bobtrial");
            var press = new HarmonyMethod(typeof(Extras), nameof(Press));
            string report = "";
            (bool Sprints, float Speed) Try(bool on, bool hold, bool before)
            {
                if (power.IsOn != on) { if (on) power.ToggleOn(); else power.ToggleOff(); }
                if (bob.Value != on) throw new InvalidOperationException("The Sprint Bob switch changed nothing.");
                walker.sprintToggle = !hold;
                sprinting.Invoke(null, new object[] { before });
                step.Invoke(walker, null);
                var got = (Footlong.LocomotionController.Sprinting, ((Vector3)move.GetValue(cc)).magnitude);
                report += $" {(on ? "on" : "off")}/{(hold ? "hold" : "toggle")}{(before ? "/already" : "")}={got.Sprinting},{got.magnitude:F1}";
                return got;
            }
            try
            {
                foreach (string name in new[] { "GetButton", "GetButtonDown" })
                    hooks.Patch(AccessTools.Method(typeof(Footlong.Input), name, new[] { typeof(Footlong.Input.XRKeyCode), typeof(Footlong.Input.XRHand) }), postfix: press);
                hooks.Patch(AccessTools.Method(typeof(Footlong.Input), "GetAxis2D", new[] { typeof(Footlong.Input.XRKeyCode), typeof(Footlong.Input.XRHand) }), postfix: new HarmonyMethod(typeof(Extras), nameof(Push)));
                crouch.SetValue(walker, AnimationCurve.Constant(0, 3, 1));
                walker.smoothMoveEnabled = true;
                walker.smoothMoveMode = Footlong.LocomotionController.SmoothMoveMode.Stick;
                var held = Try(false, true, false);
                var toggled = Try(false, false, false);
                var (onHeld, onToggled, onAlready) = (Try(true, true, false), Try(true, false, false), Try(true, false, true));
                // More boost than any bobbing gives.
                var motion = AccessTools.Field(Chainloader.PluginInfos[Sprint].Instance.GetType(), "motion").GetValue(null);
                AccessTools.PropertySetter(motion.GetType(), "Boost").Invoke(motion, new object[] { 50f });
                var top = Try(true, true, false);
                RaidMods.SetEven(true);
                var raid = Try(true, true, false);
                RaidMods.SetEven(false);
                if (!held.Sprints || !toggled.Sprints || !raid.Sprints || onHeld.Sprints || onToggled.Sprints || onAlready.Sprints ||
                    held.Speed <= onHeld.Speed + .5f || onHeld.Speed < .5f || raid.Speed < held.Speed - .1f || Mathf.Abs(top.Speed - 7) > .01f)
                    throw new InvalidOperationException("Stick sprint is wrong:" + report);
                Debug.Log("[OwnTrial] PASS Sprint Bob's switch turns the stick's sprint off and on:" + report);
            }
            finally
            {
                hooks.UnpatchSelf();
                RaidMods.SetEven(false);
                sprinting.Invoke(null, new object[] { false });
                (walker.sprintToggle, walker.smoothMoveMode, walker.smoothMoveEnabled) = (toggle, mode, smooth);
                crouch.SetValue(walker, limited);
                move.SetValue(cc, moved);
                if (power.IsOn != was) { if (was) power.ToggleOn(); else power.ToggleOff(); }
            }
        }
        private static void Press(ref bool __result) => __result = true;
        private static void Push(ref Vector2 __result) => __result = Vector2.up;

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
