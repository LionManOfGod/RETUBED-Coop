using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.PortCompat;
using UnityEngine;

namespace RetubedCoop
{
    // Trials only: writes down what stands where in the Hub, with pictures.
    internal static class HubProbe
    {
        internal static readonly bool On = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MAP") == "1";

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string V(Vector3 v) => $"{v.x:0.00},{v.y:0.00},{v.z:0.00}";

        private static string Fields(Component part)
        {
            var found = new List<string>();
            for (var type = part.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(LayerMask))
                        found.Add(field.Name.Replace("m_", "") + "=" + (field.GetValue(part) is LayerMask mask ? mask.value.ToString() : field.GetValue(part)));
            return part.GetType().Name + (part is Behaviour b && !b.enabled ? "(off)" : "") + "{" + string.Join(" ", found.Take(60)) + "}";
        }

        internal static void Write()
        {
            var text = new StringBuilder();
            foreach (var c in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (c is FacilityPanel || c is Vendo || c is InVentO || c is SandboxPanel || c is PlayerMirror || c is SosigGrinder || c is LeverAphysical || c is HubManager || c is SosigExtruder)
                    text.AppendLine($"KEY\t{c.GetType().Name}\t{c.gameObject.activeInHierarchy}\t{V(c.transform.position)}\t{V(c.transform.eulerAngles)}\t{PathOf(c.transform)}");
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                text.AppendLine($"R\t{V(r.bounds.center)}\t{V(r.bounds.size)}\t{(mesh ? mesh.name + (mesh.isReadable ? "" : "!") : r.GetType().Name)}\t{r.isPartOfStaticBatch}\t{r.lightmapIndex}\t{PathOf(r.transform)}");
            }
            foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                text.AppendLine($"C\t{V(c.bounds.center)}\t{V(c.bounds.size)}\t{c.GetType().Name}\t{c.isTrigger}\t{c.gameObject.layer}\t{PathOf(c.transform)}");
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                text.AppendLine($"L\t{V(l.transform.position)}\t{l.type} {l.range:0.0} {l.intensity:0.0} {l.enabled}\t{PathOf(l.transform)}");
            foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                text.AppendLine($"UI\t{canvas.gameObject.activeInHierarchy}\tlayer={canvas.gameObject.layer}\tcamera={(canvas.worldCamera ? canvas.worldCamera.name : "none")}\t{V(canvas.transform.position)}\t{string.Join(",", canvas.GetComponents<UnityEngine.EventSystems.BaseRaycaster>().Select(Fields))}\t{PathOf(canvas.transform)}");
            foreach (var part in Object.FindObjectsByType<Component>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (part && (part.GetType().FullName.Contains("Interaction.Toolkit") && !(part is UnityEngine.EventSystems.BaseRaycaster) || part is UnityEngine.EventSystems.BaseInputModule || part is UnityEngine.EventSystems.EventSystem || part.GetType().Name.Contains("Pointer")))
                    text.AppendLine($"XR\t{part.gameObject.activeInHierarchy}\t{Fields(part)}\t{PathOf(part.transform)}");
            File.WriteAllText(Path.Combine(RecompPaths.PersistentDataPath, "hub-map.txt"), text.ToString());
            var at = new GameObject("Look").transform;
            int shot = 0;
            void Look(float x, float y, float z, float tx, float ty, float tz, float fov = 75)
            {
                at.position = new Vector3(tx, ty, tz);
                StashPanel.Capture(new Vector3(x, y, z), at, "map-" + shot++ + ".png", 0, 2, fov);
            }
            Look(0, 4.7f, 11, 0, 4.2f, 30);
            Look(0, 4.7f, 24, 0, 4.4f, 40);
            Look(0, 4.7f, 36, 0, 4.3f, 10);
            Look(9, 5, 24, 0, 3, 34);
            Look(-14, 6, 33, 4, 2, 37);
            Look(8, 9.5f, 9, 0, 3, 26);
            Look(0, 4.6f, 35, 0, 4.5f, 40);
            Look(6.5f, 0, 39.5f, 3, 0, 36.9f);
            Look(.8f, 4.7f, 35.5f, 3.1f, 3.6f, 36.9f);
            Look(10, -2, 38, 0, 1, 38);
            Look(.75f, 1.3f, -6.9f, .75f, 1.15f, -7.96f, 60);
            Look(1.2f, 1.6f, -4.6f, .9f, 1.1f, -8, 85);
            Object.Destroy(at.gameObject);
        }
    }
}
