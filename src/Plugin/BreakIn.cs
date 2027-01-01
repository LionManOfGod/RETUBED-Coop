using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Somebody forced a door that a card, coins or a lock keeps shut. Up to two squads respond.
    // If hardly any of them are left, another squad comes out of a spawner.
    internal static class BreakIn
    {
        internal const int Few = 2;
        internal const float Rings = 30;
        private const float Clear = 10;
        private static readonly HashSet<Door> forced = new HashSet<Door>();
        // Where it still rings, and until when. Everybody hears it.
        internal static readonly Dictionary<Door, float> Ringing = new Dictionary<Door, float>();
        // For trials.
        internal static int Calls, Reinforced;

        internal static void Start() { forced.Clear(); Ringing.Clear(); }

        // Host. Each door calls them once.
        internal static bool Ring(Door door, IReadOnlyCollection<RaidBots> squads, IReadOnlyCollection<Vector3> eyes, Func<RaidBots.Kind, Vector3, RaidBots> send)
        {
            if (!door || !forced.Add(door)) return false;
            Calls++;
            var at = door.transform.position;
            Ringing[door] = Time.timeSinceLevelLoad + Rings;
            int left = squads.Sum(s => s.Members.Count(m => m.Alive));
            Debug.Log($"[Alarm] {door.name} was forced at {at}. {left} bosses hear it.");
            // Without bosses in this level the guards come, as with the game's own alarm.
            if (send == null) { if (SecuritySystem.Exists) Singleton<SecuritySystem>.I.Alert(at); return true; }
            RaidBots.Dispatch(squads, at);
            if (left > Few) { Debug.Log("[Alarm] Enough bosses remain in this level."); return true; }
            if (RaidBots.Full) { Debug.Log("[Alarm] Both response slots are occupied."); return true; }
            if (!(Spawner(door, eyes) is { } start)) { Debug.LogWarning("[Alarm] No spawner is free for another squad."); return true; }
            var fresh = send((RaidBots.Kind)UnityEngine.Random.Range(0, RaidBots.Kinds), start);
            if (fresh == null) { Debug.LogWarning("[Alarm] The level declined the reinforcement request."); return true; }
            Reinforced++;
            if (!fresh.Summon(at)) Debug.LogWarning("[Alarm] The new squad could not take the call.");
            Debug.Log($"[Alarm] The {fresh.Squad} squad comes out of a spawner, {(start - at).magnitude:F0} m away.");
            return true;
        }

        // Any spawner where no player stands, and from which the door can be walked to.
        private static Vector3? Spawner(Door door, IReadOnlyCollection<Vector3> eyes)
        {
            var at = door.transform.position;
            var way = DoorSmash.Through(door);
            var path = new NavMeshPath();
            // FacilitySpawnRoom is the players' entrance. The enemy machines are
            // registered separately, including those beside security doors.
            var machines = SosigExtruder.All.Where(e => e && e.isActiveAndEnabled && e.canSpawnEnemies &&
                !e.Extruding && !e.repopulateCooldownTimer).Select(e => e.transform.position);
            var entrances = UnityEngine.Object.FindObjectsByType<FacilitySpawnRoom>(FindObjectsSortMode.None)
                .Select(r => r.transform.position);
            // A closed portal can put its center on the locked side of the navmesh.
            var approaches = new[] { at + way * 2, at - way * 2, at };
            var places = machines.OrderBy(p => (p - at).sqrMagnitude).Concat(entrances.OrderBy(p => (p - at).sqrMagnitude)).ToArray();
            foreach (var place in places)
            {
                if (!NavMesh.SamplePosition(place, out var floor, 5, NavMesh.AllAreas) ||
                    eyes.Any(e => (e - floor.position).sqrMagnitude < Clear * Clear)) continue;
                foreach (var side in approaches)
                    if (NavMesh.SamplePosition(side, out var near, 4, NavMesh.AllAreas) &&
                        NavMesh.CalculatePath(floor.position, near.position, NavMesh.AllAreas, path) &&
                        path.status == NavMeshPathStatus.PathComplete) return floor.position;
            }
            Debug.Log($"[Alarm] {places.Length} possible starts from {SosigExtruder.All.Count} machines and the entrances.");
            return null;
        }

        internal static void Tick()
        {
            if (Ringing.Count == 0) return;
            foreach (var over in Ringing.Where(r => !r.Key || Time.timeSinceLevelLoad > r.Value).Select(r => r.Key).ToArray()) Ringing.Remove(over);
        }
    }
}
