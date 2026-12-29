using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Host: doors break once enough was shot into them, whoever it came from. What a card, coins or an alarm keeps
    // shut stays shut. Everybody hears of a broken door with the other doors.
    internal static class DoorDamage
    {
        // In joules that arrive: about 16 rounds of 9 mm, 5 of a rifle or 4 shells of buckshot.
        internal const float Strength = 8000;
        private const float BlastBreaks = 3, BlastHurts = 6;
        internal static bool On;
        private static readonly Dictionary<Door, (float Taken, Vector3 Way)> hurt = new Dictionary<Door, (float, Vector3)>();
        private static readonly HashSet<Door> watched = new HashSet<Door>();

        internal static void Start(bool on)
        {
            On = on;
            hurt.Clear();
            watched.Clear();
            surfaces.Clear();
        }

        // For trials.
        internal static int Hits;
        internal static float Taken(Door door) => hurt.TryGetValue(door, out var so) ? so.Taken : 0;

        private sealed class Part : MonoBehaviour, IGetHit
        {
            internal Door Door;
            public void OnHit(in HitSummary hit) { if (hit.Hits.Length != 0) Add(Door, hit.TotalEnergy, hit.AverageVelocity); }
            public void OnExit(in HitSummary hit) { }
        }

        // What a bullet does to a wall or door is told to one part only: the game's own, which makes the sound and the hole.
        private static readonly Dictionary<SurfaceMaterial, Door> surfaces = new Dictionary<SurfaceMaterial, Door>();
        private static bool patched;
        private static void Surface(SurfaceMaterial __instance, in HitSummary __0)
        {
            if (!On || __0.Hits.Length == 0 || !surfaces.TryGetValue(__instance, out var door)) return;
            Hits++;
            Add(door, __0.TotalEnergy, __0.AverageVelocity);
        }

        internal static void Watch(Door door)
        {
            if (!On || !watched.Add(door)) return;
            if (!patched)
            {
                patched = true;
                foreach (var method in AccessTools.GetDeclaredMethods(typeof(SurfaceMaterial)))
                    if (method.Name == "OnHit" || method.Name.EndsWith(".OnHit", System.StringComparison.Ordinal))
                        new Harmony("lionmanofgod.coop.doordamage").Patch(method, postfix: new HarmonyMethod(typeof(DoorDamage), nameof(Surface)));
            }
            foreach (var panel in DoorSmash.Panels(door))
                foreach (var shape in panel.GetComponentsInChildren<Collider>(true))
                {
                    // Far away doors are hidden when the level begins.
                    if (shape.isTrigger || shape.GetComponentInParent<Door>(true) is var owner && owner && owner != door) continue;
                    if (shape.TryGetComponent<SurfaceMaterial>(out var surface)) surfaces[surface] = door;
                    else if (shape.GetComponent<IGetHit>() == null) shape.gameObject.AddComponent<Part>().Door = door;
                }
        }

        private static void Add(Door door, float energy, Vector3 way)
        {
            if (!On || !door || !(energy > 0) || float.IsInfinity(energy) || !DoorSmash.Breakable(door)) return;
            hurt[door] = (Taken(door) + energy, way);
        }

        internal static void Blast(Vector3 at, Object source)
        {
            if (!On || source is not (FragExplosion or ForceExplosion)) return;
            foreach (var door in watched)
            {
                if (!door || door.IsFullyOpen) continue;
                var way = door.transform.position + Vector3.up - at;
                if (way.magnitude < BlastHurts) Add(door, way.magnitude < BlastBreaks ? Strength : Strength / 2, way);
            }
        }

        // Not at the moment of the hit: the bullets are still being worked out then.
        internal static void Tick()
        {
            if (!On || hurt.Count == 0) return;
            List<Door> gone = null;
            foreach (var pair in hurt) if (!pair.Key || pair.Value.Taken >= Strength || DoorSmash.Is(pair.Key)) (gone ??= new List<Door>()).Add(pair.Key);
            if (gone == null) return;
            foreach (var door in gone)
            {
                var way = hurt[door].Way;
                hurt.Remove(door);
                if (!door || !DoorSmash.Breakable(door)) continue;
                Debug.Log($"[Doors] {door.name} was shot to pieces.");
                DoorSmash.Break(door, way);
            }
        }
    }
}
