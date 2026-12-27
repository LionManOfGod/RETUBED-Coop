using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ConfigPage = Footlong.VendOS.ConfiguR.ConfiguR;

namespace RetubedCoop
{
    // LionManOfGod's other mods, inside this one. All are loaded, and each is off until the player
    // turns it on, on that mod's own page. They are the files of their own releases and keep their
    // IDs and settings files, so everything here that looks for them finds them the same way.
    // A mod that is also installed by itself wins.
    internal static class Extras
    {
        // Section and Name are where the mod keeps its own switch.
        private static readonly (string Id, string File, string Type, string Label, string Section, string Name, string Help)[] all =
        {
            (CampaignTravel.ShuffleId, "FacilityShuffle", "FacilityShuffle", "Facility Shuffle", "Options", "On", "Shuffles the facility's maps and sets level sizes, enemies and loot. In a room the host's choice counts."),
            (Sprint, "SprintBob", "SprintBob", "Sprint Bob", "Movement", "On", "Bob your head to run faster. Disables stick sprint while on."),
            ("local.retubed.hitfeedback", "HitFeedback", "HitFeedback", "Hit feedback and regen", "General", "On", "Hits sound as hard as they are, and health comes back slowly. In co-op the host's healing counts for everybody."),
            ("local.retubed.quietfacility", "QuietFacility", "QuietFacility.Plugin", "Quiet Facility", "General", "On", "Music only plays when enemies are after you."),
            ("local.retubed.dispenserammo", "DispenserAmmo", "DispenserAmmo", "Plain dispenser ammo", "General", "Conventional ammo", "Ammo dispensers give conventional rounds. The mod's own page sets which.")
        };
        private const string Sprint = "local.retubed.sprintbob";
        private static ConfigEntry<bool> bob;
        private static readonly Dictionary<string, (string Label, ConfigEntry<bool> Wanted, ConfigEntryBase Power)> live = new Dictionary<string, (string, ConfigEntry<bool>, ConfigEntryBase)>();

        // Facility Shuffle loads before this mod's own changes to the game, as it does when it is
        // installed separately. The others come after every installed plugin.
        internal static void OpenFirst(ConfigFile file) => Open(file, true);
        internal static void Open(ConfigFile file)
        {
            Open(file, false);
            // The separate mod shares its settings file with the one in here. Being off in here
            // must not leave it off when somebody installs it.
            foreach (var mod in all)
            {
                if (live.ContainsKey(mod.Id) || !Chainloader.PluginInfos.TryGetValue(mod.Id, out var own) || !own.Instance) continue;
                var left = LeftOff(file, mod.Label);
                if (!left.Value) continue;
                left.Value = false;
                var power = Power(own.Instance, mod.Section, mod.Name);
                if (power == null) continue;
                power.BoxedValue = power.DefaultValue;
                own.Instance.Config.Save();
            }
        }

        private static ConfigEntry<bool> LeftOff(ConfigFile file, string label) =>
            file.Bind("Extra mods", label + " switched off here", false, "Kept by the mod itself. The separate mod starts on again after this.");
        private static ConfigEntryBase Power(BaseUnityPlugin plugin, string section, string name)
        {
            var key = new ConfigDefinition(section, name);
            return plugin.Config.ContainsKey(key) ? plugin.Config[key] : null;
        }
        // The ammunition has three settings. The first is off for all of them.
        private static bool IsOn(ConfigEntryBase power) => Convert.ToInt32(power.BoxedValue) != 0;
        private static void Set(ConfigEntryBase power, bool on)
        {
            if (IsOn(power) != on) power.BoxedValue = on ? power.DefaultValue : Activator.CreateInstance(power.SettingType);
        }

        // Unity knows a component by the names of its class and assembly. With the separate mod loaded it would start that one
        // again. The build ID stays the same, so it still counts as the same Facility Shuffle.
        private static Assembly Renamed(string name)
        {
            using (var source = new MemoryStream(Read(name)))
            using (var made = Mono.Cecil.AssemblyDefinition.ReadAssembly(source))
            using (var result = new MemoryStream())
            {
                made.Name.Name = name + ".Coop";
                made.MainModule.Name = name + ".Coop.dll";
                made.Write(result);
                return Assembly.Load(result.ToArray());
            }
        }

        private static void Open(ConfigFile file, bool first)
        {
            var place = AccessTools.PropertySetter(typeof(PluginInfo), nameof(PluginInfo.Location));
            foreach (var mod in all)
            {
                if (mod.Id == CampaignTravel.ShuffleId != first) continue;
                var wanted = file.Bind("Extra mods", mod.Label, false, mod.Help + " Not used while the separate mod is installed.");
                Chainloader.PluginInfos.TryGetValue(mod.Id, out var separate);
                if (separate != null && (!first || !separate.Instance)) { Debug.Log($"[Extras] {mod.Label} is installed separately."); continue; }
                try
                {
                    var type = Assembly.Load(Read(mod.File)).GetType(mod.Type, true);
                    if (separate != null)
                    {
                        // Everybody in a room builds the same maps, so all need the same Facility Shuffle. The one in here
                        // takes over from a separate one of another version. It has the same settings file and stays as it was.
                        if (separate.Instance.GetType().Module.ModuleVersionId == type.Module.ModuleVersionId) { Debug.Log($"[Extras] {mod.Label} is installed separately."); continue; }
                        Debug.Log($"[Extras] {mod.Label} {separate.Metadata.Version} is installed separately. The version in here is used in its place.");
                        UnityEngine.Object.DestroyImmediate(separate.Instance);
                        var build = type.Module.ModuleVersionId;
                        type = Renamed(mod.File).GetType(mod.Type, true);
                        if (type.Module.ModuleVersionId != build) Debug.LogWarning($"[Extras] {mod.Label} has another build ID now.");
                        Chainloader.PluginInfos.Remove(mod.Id);
                    }
                    var plugin = (BaseUnityPlugin)Chainloader.ManagerObject.AddComponent(type);
                    if (plugin.GetType() != type) throw new InvalidOperationException($"Another copy of it started, from {plugin.GetType().Assembly.FullName}.");
                    // The mod loader does this for the plugins it finds itself.
                    place.Invoke(plugin.Info, new object[] { typeof(Extras).Assembly.Location });
                    Chainloader.PluginInfos[mod.Id] = plugin.Info;
                    if (separate != null) continue;
                    var power = Power(plugin, mod.Section, mod.Name) ?? throw new InvalidOperationException("It has no switch.");
                    var left = LeftOff(file, mod.Label);
                    Set(power, wanted.Value);
                    left.Value = !wanted.Value;
                    plugin.Config.SettingChanged += (sender, change) =>
                    {
                        if (change.ChangedSetting != power) return;
                        wanted.Value = IsOn(power);
                        left.Value = !wanted.Value;
                    };
                    wanted.SettingChanged += (sender, change) => Set(power, wanted.Value);
                    live[mod.Id] = (mod.Label, wanted, power);
                    if (mod.Id == Sprint) bob = (ConfigEntry<bool>)power;
                    Debug.Log($"[Extras] {plugin.Info.Metadata.Name} {plugin.Info.Metadata.Version} is {(wanted.Value ? "on" : "loaded, but off")}.");
                }
                catch (Exception error) { Debug.LogError($"[Extras] {mod.Label} did not start: {error}"); }
            }
        }

        // Loaded, but switched off.
        internal static bool Idle(string id) => live.TryGetValue(id, out var mod) && !IsOn(mod.Power);
        // For the server's window.
        internal static IEnumerable<(string Label, ConfigEntry<bool> Setting)> Switches => live.Values.Select(m => (m.Label, m.Wanted));

        // The switches as a player uses them, on the options screen that is open.
        internal static void Trial(ConfigPage page)
        {
            if (live.Count == 0) return;
            foreach (var mod in live)
            {
                if (mod.Key == Sprint) continue;
                string key = mod.Key == CampaignTravel.ShuffleId ? mod.Key + ".Shuffle: Options" : mod.Key;
                if (!page.PortTabs.TryGetValue(key, out var tab)) throw new InvalidOperationException("There is no page for " + mod.Value.Label);
                tab.onClick.Invoke();
                bool was = IsOn(mod.Value.Power);
                var before = mod.Value.Power.BoxedValue;
                var row = page.PortTabRows(key).First();
                if (row.TryGetComponent<Footlong.VendOS.UI.VendOSToggle>(out var toggle))
                {
                    if (toggle.IsOn != was) throw new InvalidOperationException("The page shows an extra mod wrong: " + mod.Value.Label);
                    if (was) toggle.ToggleOff(); else toggle.ToggleOn();
                    if (IsOn(mod.Value.Power) == was || mod.Value.Wanted.Value == was) throw new InvalidOperationException("The switch changed nothing: " + mod.Value.Label);
                    if (was) toggle.ToggleOn(); else toggle.ToggleOff();
                }
                else
                {
                    string names = "";
                    for (int i = 0; i < 3; i++)
                    {
                        row.GetComponentInChildren<UnityEngine.UI.Button>(true).onClick.Invoke();
                        names += " " + mod.Value.Power.BoxedValue;
                        if (mod.Value.Wanted.Value != IsOn(mod.Value.Power)) throw new InvalidOperationException("The switch changed nothing: " + mod.Value.Label);
                    }
                    Debug.Log("[Extras] The ammunition went through" + names);
                }
                if (!Equals(mod.Value.Power.BoxedValue, before)) throw new InvalidOperationException("The switch did not come back: " + mod.Value.Label);
            }
            Debug.Log($"[OwnTrial] PASS the options screen has {live.Count} working switches for the extra mods, on now: {string.Join(", ", live.Values.Where(m => IsOn(m.Power)).Select(m => m.Label).DefaultIfEmpty("none"))}.");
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
    }
}
