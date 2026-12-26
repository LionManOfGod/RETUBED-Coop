using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // The raid's squads in the game's normal levels. Each facility has its own squad, easy ones
    // first. They are nobody's friends: they fight the players and whoever works there.
    internal static class RunSquads
    {
        private const float Far = 90, Near = 80, Away = 45;
        internal static ConfigEntry<int> Chance;
        internal static readonly List<RaidBots> Bots = new List<RaidBots>();
        private static readonly HashSet<GameObject> sleeping = new HashSet<GameObject>();
        private static Harmony patch;
        private static float next;

        internal static RaidBots.Kind? Of(string level) => level switch
        {
            "Upper Reach" or "Infected Reach" => RaidBots.Kind.Timmy,
            "Offices" => RaidBots.Kind.Magpie,
            "Warehouses" => RaidBots.Kind.Warden,
            "Habs" => RaidBots.Kind.Breaker,
            "Stilts" => RaidBots.Kind.Stalker,
            _ => null
        };

        internal static RaidBots.Kind? Here(out string level)
        {
            level = Facility.Run?.GetCurrentLevel()?.GetLevel()?.displayName;
            // Everybody's daily run has to be the same.
            var mode = Facility.Run?.config?.GetMode();
            return mode && mode.name.IndexOf("Daily", StringComparison.OrdinalIgnoreCase) < 0 ? Of(level) : null;
        }

        internal static void Spawn(Facility facility, bool alone, List<Vector3> eyes)
        {
            if (!(Here(out string level) is { } kind)) return;
            int seed = Facility.Run.seed;
            foreach (char letter in level) seed = unchecked(seed * 31 + letter);
            var random = new System.Random(unchecked(seed ^ 0x52554e53));
            if (random.Next(100) >= Chance.Value) { Debug.Log($"[Bots] No squad in {level} this time."); return; }
            var rooms = facility.levelGen.level.layout.rooms.Where(r => r.instance && !Closed(r.instance)).Select(r => r.instance.transform.position).ToList();
            var path = new NavMeshPath();
            Vector3? start = null, spare = null;
            float most = 0;
            foreach (var room in rooms.OrderBy(_ => random.Next()))
            {
                float away = eyes.Min(e => (e - room).magnitude);
                if (away <= most && away < Away || !NavMesh.SamplePosition(room, out var floor, 4, NavMesh.AllAreas) || !NavMesh.SamplePosition(eyes[0], out var here, 4, NavMesh.AllAreas) ||
                    !NavMesh.CalculatePath(here.position, floor.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (away >= Away) { start = floor.position; break; }
                most = away;
                spare = floor.position;
            }
            if (start == null && most > 25) start = spare;
            if (start == null) { Debug.LogWarning($"[Bots] Nowhere to start in {level}."); return; }
            if (alone)
            {
                // A room brings these along.
                patch = new Harmony("lionmanofgod.coop.squads");
                Hush.Start(patch, false);
                GrenadeSense.Start(patch);
                TwinGuns.Start(patch);
            }
            Bots.Add(new RaidBots(kind, 0, start.Value, rooms, seed));
            Debug.Log($"[Bots] {kind} in {level}, {eyes.Min(e => (e - start.Value).magnitude):F0} m away.");
        }

        // Ways in and out, and whoever is locked up, stay as they are.
        private static bool Closed(RoomInstance room) => room.GetComponentInChildren<FacilitySpawnRoom>(true) || room.GetComponentInChildren<FacilityLevelExit>(true) ||
            room.GetComponentInChildren<TrappedNPC>(true);

        internal static void Tick(List<Vector3> eyes)
        {
            if (patch != null) { Hush.Tick(); GrenadeSense.Tick(); }
            if (Bots.Count == 0) return;
            if (Time.unscaledTime >= next && eyes.Count > 0)
            {
                next = Time.unscaledTime + .5f;
                foreach (var squad in Bots)
                {
                    // They wake up together.
                    var up = squad.Members.Where(m => m.Body).ToList();
                    if (up.Count == 0) continue;
                    float away = up.Min(m => eyes.Min(e => (e - m.Body.transform.position).magnitude));
                    foreach (var body in up.Select(m => m.Body.gameObject))
                        if (sleeping.Contains(body)) { if (away < Near) { sleeping.Remove(body); body.SetActive(true); } }
                        else if (away > Far && body.activeInHierarchy) { sleeping.Add(body); body.SetActive(false); }
                }
            }
            foreach (var squad in Bots) squad.Tick();
        }

        internal static void Leave()
        {
            foreach (var squad in Bots) squad.Dispose();
            Bots.Clear();
            sleeping.Clear();
            if (patch == null) return;
            patch.UnpatchSelf();
            patch = null;
            Hush.Clear();
        }
    }
}
