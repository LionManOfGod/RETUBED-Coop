using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Somebody forced a door that a card, coins or a lock keeps shut. Every boss in the level comes to it.
    // If hardly any of them are left, another squad comes out of a spawner.
    internal static class BreakIn
    {
        internal const int Few = 2;
        internal const float Rings = 30;
        private const float Clear = 25;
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
            foreach (var squad in squads) squad.Summon(at);
            if (left > Few) return true;
            if (!(Spawner(at, eyes) is { } start)) { Debug.LogWarning("[Alarm] No spawner is free for another squad."); return true; }
            var fresh = send((RaidBots.Kind)UnityEngine.Random.Range(0, RaidBots.Kinds), start);
            if (fresh == null) return true;
            Reinforced++;
            fresh.Summon(at);
            Debug.Log($"[Alarm] The {fresh.Squad} squad comes out of a spawner, {(start - at).magnitude:F0} m away.");
            return true;
        }

        // Any spawner where no player stands, and from which the door can be walked to.
        private static Vector3? Spawner(Vector3 at, IReadOnlyCollection<Vector3> eyes)
        {
            var path = new NavMeshPath();
            var places = UnityEngine.Object.FindObjectsByType<FacilitySpawnRoom>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(r => r.transform.position).OrderBy(_ => UnityEngine.Random.value).ToArray();
            foreach (bool strict in new[] { true, false })
                foreach (var place in places)
                {
                    if (eyes.Any(e => (e - place).sqrMagnitude < (strict ? Clear * Clear : 100)) || !NavMesh.SamplePosition(place, out var floor, 5, NavMesh.AllAreas)) continue;
                    if (strict && (!NavMesh.SamplePosition(at, out var near, 4, NavMesh.AllAreas) || !NavMesh.CalculatePath(floor.position, near.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)) continue;
                    return floor.position;
                }
            return null;
        }

        internal static void Tick()
        {
            if (Ringing.Count == 0) return;
            foreach (var over in Ringing.Where(r => !r.Key || Time.timeSinceLevelLoad > r.Value).Select(r => r.Key).ToArray()) Ringing.Remove(over);
        }
    }
}
