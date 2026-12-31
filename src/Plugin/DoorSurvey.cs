using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Trials only: measures every kind of door that is loaded, and takes its picture.
    internal static class DoorSurvey
    {
        internal static bool On => !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DOORLOOK"));

        private static string V(Vector3 v) => $"({v.x:F2},{v.y:F2},{v.z:F2})";
        private static Bounds In(Transform frame, Transform of, Bounds box)
        {
            Bounds? all = null;
            for (int i = 0; i < 8; i++)
            {
                var corner = frame.InverseTransformPoint(of.TransformPoint(box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
                if (all is { } so) { so.Encapsulate(corner); all = so; } else all = new Bounds(corner, Vector3.zero);
            }
            return all.Value;
        }
        private static string Path(Transform t, Transform top) => t == top || !t ? "" : Path(t.parent, top) + "/" + t.name;

        internal static void Run()
        {
            var plate = AccessTools.Field(typeof(SurfaceMaterialDef), "_ballisticMaterial");
            foreach (var def in Resources.FindObjectsOfTypeAll<SurfaceMaterialDef>().OrderBy(d => d.name))
            {
                var m = (Footlong.Ballistics.BallisticMaterial)plate.GetValue(def);
                Debug.Log($"[DoorLook] surface {def.name}: J/cm3={m.PenetrationEnergyPerCm3} thick={m.Thickness} dens={m.Density} hard={m.Hardness} rico={m.MinRicochetAngle} shell={m.HasShell} {m.ShellPenetrationEnergyPerCm3} {m.ShellThickness} {m.ShellHardness} shatter={m.ShatterThresholdMPa} sound={m.SpeedOfSound}");
            }
            foreach (var kind in Resources.FindObjectsOfTypeAll<Door>().Where(d => d.gameObject.scene.IsValid()).GroupBy(d => d.GetType().Name + " " + d.name.Replace("(Clone)", "").Trim()).OrderBy(g => g.Key))
            {
                var door = kind.OrderByDescending(d => d.gameObject.activeInHierarchy && d.IsNotOpen).First();
                Debug.Log($"[DoorLook] DOOR {kind.Key} x{kind.Count()} open={kind.Count(d => !d.IsNotOpen)} locked={kind.Count(d => d.IsLocked)} breakable={kind.Count(DoorSmash.Breakable)} seesThrough={!door.blocksVisibility} button={(bool)(Object)AccessTools.Field(typeof(Door), "controlButton").GetValue(door)} parent={(door.transform.parent ? door.transform.parent.name : "-")}");
                foreach (var paint in door.GetComponentsInChildren<MeshRenderer>(true))
                    Debug.Log($"[DoorLook]  paint {Path(paint.transform, door.transform)}: {string.Join(", ", paint.sharedMaterials.Where(m => m).Select(m => $"{m.name} [{m.shader.name}] queue={m.renderQueue} {string.Join("/", m.GetTexturePropertyNames().Where(t => m.GetTexture(t)).Select(t => m.GetTexture(t).name))}"))}");
                foreach (var panel in DoorSmash.Panels(door))
                {
                    object part = ((System.Array)AccessTools.Field(door.GetType(), "panels").GetValue(door)).Cast<object>().First(p => ((Component)(AccessTools.Field(p.GetType(), "transform") ?? AccessTools.Field(p.GetType(), "rigidbody")).GetValue(p)).transform == panel);
                    var slide = (Vector3)AccessTools.Field(part.GetType(), "slideOffset").GetValue(part);
                    var body = panel.GetComponent<Rigidbody>();
                    Debug.Log($"[DoorLook]  PANEL {panel.name} at {V(door.transform.InverseTransformPoint(panel.position))} slides {V(slide)} scale {V(panel.lossyScale)} body={(body ? $"{body.mass} kg kinematic={body.isKinematic} layer={LayerMask.LayerToName(panel.gameObject.layer)}" : "none")}");
                    foreach (var look in panel.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh))
                    {
                        var box = In(panel, look.transform, look.sharedMesh.bounds);
                        var paint = look.GetComponent<MeshRenderer>();
                        Debug.Log($"[DoorLook]   mesh {Path(look.transform, panel)} {look.sharedMesh.name} v={look.sharedMesh.vertexCount} sub={look.sharedMesh.subMeshCount} readable={look.sharedMesh.isReadable} on={look.gameObject.activeInHierarchy && paint && paint.enabled} c={V(box.center)} s={V(box.size)} mats={(paint ? string.Join("+", paint.sharedMaterials.Select(m => m ? m.name + "|" + m.shader.name : "-")) : "-")}");
                    }
                    foreach (var shape in panel.GetComponentsInChildren<Collider>(true))
                    {
                        var box = shape is BoxCollider b ? In(panel, shape.transform, new Bounds(b.center, b.size)) : shape is MeshCollider m && m.sharedMesh ? In(panel, shape.transform, m.sharedMesh.bounds) : new Bounds();
                        var surface = shape.GetComponent<SurfaceMaterial>();
                        Debug.Log($"[DoorLook]   shape {Path(shape.transform, panel)} {shape.GetType().Name} trigger={shape.isTrigger} on={shape.enabled} layer={LayerMask.LayerToName(shape.gameObject.layer)} c={V(box.center)} s={V(box.size)} surface={(surface ? surface.Def ? surface.Def.name : "undefined" : "none")}");
                    }
                }
                var button = AccessTools.Field(typeof(Door), "controlButton").GetValue(door) as DoorControlButton;
                if (button)
                    foreach (var shape in button.GetComponentsInChildren<Collider>(true))
                        Debug.Log($"[DoorLook]  button {Path(shape.transform, button.transform)} {shape.GetType().Name} at {V(door.transform.InverseTransformPoint(shape.bounds.center))} s={V(shape.bounds.size)} trigger={shape.isTrigger} under={(button.transform.parent ? button.transform.parent.name : "-")}");
                if (!door.gameObject.activeInHierarchy) continue;
                var way = DoorSmash.Through(door);
                var mark = new GameObject("look").transform;
                mark.position = door.transform.position + Vector3.up * 1.25f;
                string name = "door-" + string.Concat(kind.Key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                StashPanel.Capture(mark.position + way * 2.6f, mark, name + "-a.png", ~0, 2, 62);
                StashPanel.Capture(mark.position - way * 2.6f, mark, name + "-b.png", ~0, 2, 62);
                Object.Destroy(mark.gameObject);
            }
            foreach (var brain in Resources.FindObjectsOfTypeAll<Footlong.AI.SosigBrain>().Take(1))
                Debug.Log($"[DoorLook] eyes look at: {string.Join(", ", Enumerable.Range(0, 32).Where(i => (brain.visionSensor.LayerMask & 1 << i) != 0).Select(LayerMask.LayerToName))}");
            var ladder = Resources.FindObjectsOfTypeAll<Ladder>().FirstOrDefault();
            if (!ladder) { Debug.Log("[DoorLook] no ladder here"); return; }
            Debug.Log($"[DoorLook] LADDER {ladder.name} parts: {string.Join(", ", ladder.GetComponents<Component>().Select(c => c.GetType().Name))}");
            foreach (var grab in ladder.GetComponentsInChildren<Component>(true).Where(c => c.GetType().Name.Contains("Grab") || c.GetType().Name.Contains("Pose")))
                Debug.Log($"[DoorLook]  {grab.GetType().Name} {Path(grab.transform, ladder.transform)}");
        }
    }
}
