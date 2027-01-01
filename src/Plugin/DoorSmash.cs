using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using FMODUnity;
using HarmonyLib;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Doors that somebody ran down. The panels fly off, and the doorway is open for the rest of the level.
    internal static class DoorSmash
    {
        // Which way the panels flew: along the door's own direction or against it.
        private static readonly Dictionary<Door, bool> broken = new Dictionary<Door, bool>();
        private static readonly AccessTools.FieldRef<Door, NavMeshLink> link = AccessTools.FieldRefAccess<Door, NavMeshLink>("closedNavLink");
        private static readonly AccessTools.FieldRef<Door, NavMeshObstacle> obstacle = AccessTools.FieldRefAccess<Door, NavMeshObstacle>("closedNavObstacle");
        private static readonly HashSet<Door> oneWay = new HashSet<Door>();
        private static int oneWayOf = -1;
        private static Harmony patch;
        // Doors that nobody may break, whatever their lock says.
        internal static Func<Door, bool> Spared;
        internal static int Count => broken.Count;
        // Where doors break piece by piece: lets a wing fly in lumps, and knows what is glass.
        internal static Func<Door, Transform, Vector3, bool> Burst;
        internal static Func<Collider, bool> Glass;
        internal static Func<Door, bool> Lacking;
        internal static bool Clear(Collider part) => Glass != null && Glass(part);

        internal static bool Is(Door door) => door && (broken.ContainsKey(door) || Lacking != null && Lacking(door));
        internal static bool Along(Door door) => broken.TryGetValue(door, out bool along) && along;

        // Not what a card, coins or an alarm still keep shut. A lock that only works from one side does not count.
        internal static bool Breakable(Door door)
        {
            if (!door || Is(door) || Spared != null && Spared(door)) return false;
            if (!door.IsLocked) return true;
            int level = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (oneWayOf != level)
            {
                oneWayOf = level;
                oneWay.Clear();
                foreach (var one in Object.FindObjectsByType<DoorOneWayLocked>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (one.door) oneWay.Add(one.door);
            }
            return oneWay.Contains(door);
        }

        // Through the door, the same in every game.
        internal static Vector3 Through(Door door)
        {
            var way = link(door) ? link(door).transform.TransformVector(link(door).endPoint - link(door).startPoint) : door.transform.forward;
            way = Vector3.ProjectOnPlane(way, Vector3.up);
            return way.sqrMagnitude > .001f ? way.normalized : Vector3.forward;
        }

        // Legs do not stop at this door, while somebody is about to run it down.
        internal static void Clear(Door door, bool clear)
        {
            if (!door || broken.ContainsKey(door)) return;
            if (clear)
            {
                if (link(door)) link(door).activated = false;
                if (obstacle(door)) obstacle(door).enabled = false;
            }
            else AccessTools.Method(typeof(Door), "UpdateNavElements").Invoke(door, new object[] { door.IsOpen });
        }

        private static bool Stay(Door __instance) => !broken.ContainsKey(__instance);
        private static void StayOpen(Door __instance, ref bool __0) { if (broken.ContainsKey(__instance)) __0 = true; }

        private static void Patch()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.doorsmash");
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.Close)), prefix: new HarmonyMethod(typeof(DoorSmash), nameof(Stay)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.ToggleOpen)), prefix: new HarmonyMethod(typeof(DoorSmash), nameof(Stay)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.SetOpen)), prefix: new HarmonyMethod(typeof(DoorSmash), nameof(StayOpen)));
            foreach (var type in new[] { typeof(DoorSliding), typeof(DoorSlidingPhysical) })
                patch.Patch(AccessTools.DeclaredMethod(type, nameof(Door.SetOpenInstantly)), prefix: new HarmonyMethod(typeof(DoorSmash), nameof(StayOpen)));
        }

        internal static void Break(Door door, Vector3 way, bool sound = true)
        {
            if (!door || broken.ContainsKey(door)) return;
            Patch();
            foreach (var gone in broken.Keys.Where(d => !d).ToArray()) broken.Remove(gone);
            bool along = Vector3.Dot(way, Through(door)) >= 0;
            way = Through(door) * (along ? 1 : -1);
            // The panels as they stand now, before the game slides them away.
            var panels = Panels(door).ToList();
            foreach (var panel in panels)
                try { if (Burst == null || !Burst(door, panel, way)) Fly(panel, way); }
                catch (Exception error) { Debug.LogWarning("[Doors] " + error.Message); }
            door.autoClose = false;
            door.SetOpenInstantly(true);
            broken[door] = along;
            foreach (var panel in panels)
            {
                if (!door.transform.IsChildOf(panel)) { panel.gameObject.SetActive(false); continue; }
                foreach (var part in panel.GetComponentsInChildren<Collider>(true)) part.enabled = false;
                foreach (var part in panel.GetComponentsInChildren<MeshRenderer>(true)) part.forceRenderingOff = true;
            }
            if (sound) Crash(door.transform.position + Vector3.up);
            Debug.Log($"[Doors] {door.name} is broken, {panels.Count} panels.");
        }

        internal static IEnumerable<Transform> Panels(Door door)
        {
            if (!(AccessTools.Field(door.GetType(), "panels")?.GetValue(door) is Array panels)) yield break;
            foreach (object panel in panels)
            {
                const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object part = panel.GetType().GetField("transform", Any)?.GetValue(panel) ?? panel.GetType().GetField("rigidbody", Any)?.GetValue(panel);
                if (part is Component thing && thing) yield return thing.transform;
            }
        }

        private static void Fly(Transform panel, Vector3 way)
        {
            var root = new GameObject("Co-op broken door").transform;
            root.SetPositionAndRotation(panel.position, panel.rotation);
            Bounds? all = null;
            foreach (var look in panel.GetComponentsInChildren<MeshRenderer>())
            {
                if (!look.TryGetComponent<MeshFilter>(out var shape) || !shape.sharedMesh) continue;
                var copy = new GameObject(look.name, typeof(MeshFilter), typeof(MeshRenderer));
                copy.transform.SetPositionAndRotation(look.transform.position, look.transform.rotation);
                copy.transform.localScale = look.transform.lossyScale;
                copy.transform.SetParent(root, true);
                copy.GetComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
                var paint = copy.GetComponent<MeshRenderer>();
                paint.sharedMaterials = look.sharedMaterials;
                var block = new MaterialPropertyBlock();
                look.GetPropertyBlock(block);
                paint.SetPropertyBlock(block);
                var box = shape.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = root.InverseTransformPoint(look.transform.TransformPoint(box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
                    if (all is { } so) { so.Encapsulate(corner); all = so; } else all = new Bounds(corner, Vector3.zero);
                }
            }
            if (!(all is { } size)) { Object.Destroy(root.gameObject); return; }
            var solid = root.gameObject.AddComponent<BoxCollider>();
            solid.center = size.center;
            solid.size = Vector3.Max(size.size * .92f, Vector3.one * .06f);
            var body = root.gameObject.AddComponent<Rigidbody>();
            // Only floors and walls stop it. It never pushes a player or an enemy.
            int ground = Physics.Raycast(panel.position + Vector3.up + way * .8f, Vector3.down, out var floor, 5, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? 1 << floor.collider.gameObject.layer : 1;
            body.excludeLayers = ~ground;
            body.mass = 60;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            root.position += way * .35f;
            body.linearVelocity = way * UnityEngine.Random.Range(6f, 9f) + Vector3.up * 1.5f;
            body.angularVelocity = Vector3.Cross(Vector3.up, way) * UnityEngine.Random.Range(2f, 5f) + UnityEngine.Random.insideUnitSphere;
            root.gameObject.AddComponent<Debris>();
        }

        // Lies still after a moment and is only something to look at.
        private sealed class Debris : MonoBehaviour
        {
            private float since;
            private void Start() => since = Time.time;
            private void Update()
            {
                if (Time.time < since + 5) return;
                GetComponent<Rigidbody>().isKinematic = true;
                GetComponent<BoxCollider>().enabled = false;
                enabled = false;
            }
        }

        internal static void Crash(Vector3 at)
        {
            var audio = Singleton<global::Audio>.I;
            if (!audio) return;
            void Play(Object one, string field)
            {
                if (one && AccessTools.Field(one.GetType(), field)?.GetValue(one) is EventReference sound && !sound.IsNull)
                    audio.PlaySound(sound, new SoundParams { WorldPos = at, ExtraParameters = new[] { ("Intensity", 10f) } });
            }
            Play(Resources.FindObjectsOfTypeAll<Footlong.AI.SosigBody>().FirstOrDefault(), "bluntHitSoundLarge");
            Play(Resources.FindObjectsOfTypeAll<BreakableProp>().FirstOrDefault(p => p.GetType() == typeof(BreakableProp)), "breakSound");
        }
    }
}
