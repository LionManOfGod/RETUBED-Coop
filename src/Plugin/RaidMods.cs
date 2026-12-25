using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Strangers only play against each other with mods that are known here. A mod cannot be taken
    // out of a running game safely, so the player has to turn others off in the launcher.
    // This keeps honest players fair. Somebody who changes this mod can also change what it says.
    internal static class RaidMods
    {
        private static readonly HashSet<string> known = new HashSet<string>
        {
            "lionmanofgod.coop", "local.retubed.dispenserammo", "local.retubed.facilityshuffle",
            "local.retubed.hitfeedback", "local.retubed.quietfacility", SprintId
        };
        private const string SprintId = "local.retubed.sprintbob";
        private static string found;
        internal static void Trial(string name) => found = name;

        // Names of what has to go, or "".
        internal static string Unknown()
        {
            if (found != null) return found;
            var names = new List<string>();
            var fine = new List<string>();
            foreach (var mod in Chainloader.PluginInfos.Values)
                if (known.Contains(mod.Metadata.GUID)) fine.Add(Path.GetDirectoryName(mod.Location)); else names.Add(mod.Metadata.Name);
            // Code that came in without saying who it is.
            foreach (var part in AppDomain.CurrentDomain.GetAssemblies())
            {
                string at = Where(part);
                if (at != "" && (Inside(at, Paths.PluginPath) || Inside(at, Paths.PatcherPluginPath)) && !fine.Any(f => Inside(at, f)) &&
                    !Chainloader.PluginInfos.Values.Any(m => string.Equals(Path.GetDirectoryName(m.Location), Path.GetDirectoryName(at), StringComparison.OrdinalIgnoreCase)))
                    names.Add(part.GetName().Name);
            }
            found = string.Join(", ", names.Distinct().OrderBy(n => n).Select(Plain));
            Debug.Log(found == "" ? "[Raid] Only known mods are loaded." : "[Raid] Mods that have to be off against strangers: " + found);
            return found;
        }

        private static string Where(System.Reflection.Assembly part) { try { return part.IsDynamic ? "" : part.Location ?? ""; } catch (NotSupportedException) { return ""; } }
        private static bool Inside(string file, string folder) => folder.Length > 3 && file.StartsWith(folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        private static string Plain(string name) => new string(name.Where(c => c >= 32 && c <= 126 && c != '<' && c != '>').Take(40).ToArray());

        // Sprint Bob runs faster than everybody else can. Off for the length of such a raid.
        private static object motion;
        private static System.Reflection.FieldInfo limit;
        private static float? before;
        internal static bool Even => before.HasValue;
        internal static void SetEven(bool on)
        {
            if (on == before.HasValue && !on) return;
            if (limit == null)
            {
                if (!on || !Chainloader.PluginInfos.TryGetValue(SprintId, out var mod) || !mod.Instance) return;
                motion = AccessTools.Field(mod.Instance.GetType(), "motion")?.GetValue(null);
                limit = motion == null ? null : AccessTools.Field(motion.GetType(), "maximum");
                if (limit?.FieldType != typeof(float)) { limit = null; return; }
            }
            if (on)
            {
                before ??= (float)limit.GetValue(motion);
                limit.SetValue(motion, 1f);
                return;
            }
            limit.SetValue(motion, before.Value);
            before = null;
        }
    }
}
