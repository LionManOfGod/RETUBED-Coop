using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using Footlong.VendOS.ItemSpawner;
using HarmonyLib;
using UnityEngine;
using Terminal = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    internal static class FieldVendos
    {
        internal static bool TrialProfile(string role)
        {
            string path = Environment.GetEnvironmentVariable("RETUBED_COOP_DATA");
            if (string.IsNullOrEmpty(path) || Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_CAMPAIGN") != "1") return false;
            var profile = new DirectoryInfo(path);
            return profile.Parent?.Name == "profiles" && profile.Parent.Parent?.Name == "Pair" + role &&
                profile.Parent.Parent.Parent?.Name == "lab" && Guid.TryParse(profile.Name,out var id) &&
                id != Guid.Empty && id.ToString() == Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION");
        }

        // Match the station ID used by LevelRecycler. Never sort by generated stock.
        private static uint StationId(Vector3 position)
        {
            uint id = 2166136261;
            foreach (float value in new[] { position.x, position.y, position.z })
                id = unchecked((id ^ (uint)Mathf.RoundToInt(value * 100)) * 16777619);
            return id;
        }

        internal static void Census(PoseSession session, CombatItems items, bool guest)
        {
            string role = guest ? "Guest" : "Host";
            if (!session.Playing || session.Sandbox || !TrialProfile(role)) return;
            var stations = UnityEngine.Object.FindObjectsByType<Terminal>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(t => t && t.Vendo && t.Vendo.isActiveAndEnabled && !t.InHubMode && t.UseResources)
                .Select(t => (Terminal: t, Id: StationId(t.Vendo.transform.position))).OrderBy(s => s.Id).ToArray();
            int ports = 0, chips = 0, entries = 0, unsupported = 0;
            string prefix = $"[FieldVendos] role={role} stage={session.StageNumber}";
            string Describe(ItemDef def)
            {
                if (def && items.TryGetId(def,out uint id) && items.TryGetValue(id,out var resolved) && resolved == def)
                    return $"{id:X8}|{def.RefId}";
                unsupported++;
                return def ? $"unknown|{def.RefId}" : "missing";
            }

            // InstanceSeed's public getter would generate a random seed for a new object.
            var seedField = AccessTools.Field(typeof(SerializableObjectRoot), "_instanceSeed");
            var socketsField = AccessTools.Field(typeof(Vendo), "_chipSockets");
            var xpField = AccessTools.Field(typeof(ItemSpawner), "_lastExperience");
            var rewardsField = AccessTools.Field(typeof(ItemSpawner), "_levelUpRewardsItems");
            for (int index = 0; index < stations.Length; index++)
            {
                var station = stations[index];
                var machine = station.Terminal.Vendo;
                var sockets = (CHIPSocket[])socketsField.GetValue(machine);
                string key = $"{prefix} station={index} id={station.Id:X8}";
                // The field spawner permits either personal XP rewards or chip stock.
                // Observe its actual cache without forcing initialization or rolling loot.
                var app = station.Terminal.AllApps.OfType<ItemSpawner>().FirstOrDefault(a => a);
                int xp = app ? (int)xpField.GetValue(app) : -1;
                var rewards = app ? (List<ItemDef>)rewardsField.GetValue(app) : null;
                var personal = new HashSet<ItemDef>(rewards ?? Enumerable.Empty<ItemDef>());
                Debug.Log($"{key} ports={sockets.Length} cachedXP={xp} xpItems={personal.Count}");
                for (int port = 0; port < sockets.Length; port++)
                {
                    ports++;
                    var socket = sockets[port];
                    var chip = socket.CurrentChip;
                    string slot = $"{key} port={port} locked={socket.SocketLocked} seated={socket.HasLockedChip}";
                    if (!chip)
                    {
                        Debug.Log($"{slot} chip=empty");
                        continue;
                    }
                    chips++;
                    var root = chip.GetComponent<SerializableObjectRoot>();
                    int seed = root ? (int)seedField.GetValue(root) : 0;
                    string content = Describe(root && root.ItemDef.TryGetAsset(out var def) ? def : null);
                    entries += chip.StoredItems.Count;
                    var stock = string.Join(",",chip.StoredItems.Select(Describe));
                    var apps = string.Join(",",chip.StoredApps);
                    Debug.Log($"{slot} chip={content} seed={seed} broken={chip.IsBroken} " +
                        $"xpOverlap={chip.StoredItems.Count(personal.Contains)} stock=[{stock}] apps=[{apps}]");
                }
            }
            Debug.Log($"{prefix} stations={stations.Length} unique={stations.Select(s => s.Id).Distinct().Count()} " +
                $"ports={ports} chips={chips} entries={entries} unsupported={unsupported}");
        }
    }
}
