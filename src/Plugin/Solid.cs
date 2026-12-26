using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Gives something that another player's game simulates a body here, so hands,
    // weapons, bullets and items meet it. It follows the shown pose and never leads.
    internal sealed class Solid : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<SurfaceMaterial, ExternalReference<SurfaceMaterialDef>> material =
            AccessTools.FieldRefAccess<SurfaceMaterial, ExternalReference<SurfaceMaterialDef>>("_def");
        private Transform shown;
        internal Rigidbody Body { get; private set; }

        internal static Solid Follow(Transform shown, string name, int layer)
        {
            var part = new GameObject(name) { layer = layer };
            // Set up before anything in it wakes. The game's wrapper adopts this body.
            part.SetActive(false);
            part.transform.SetPositionAndRotation(shown.position, shown.rotation);
            var solid = part.AddComponent<Solid>();
            solid.shown = shown;
            solid.Body = part.AddComponent<Rigidbody>();
            solid.Body.isKinematic = true;
            solid.Body.useGravity = false;
            return solid;
        }

        private void FixedUpdate()
        {
            if (!shown) return;
            var place = shown.position;
            // A teleport is not a blow.
            if ((place - Body.position).sqrMagnitude > .5f * .5f)
            {
                Body.position = place;
                Body.rotation = shown.rotation;
                return;
            }
            Body.MovePosition(place);
            Body.MoveRotation(shown.rotation);
        }

        internal static SurfaceMaterialDef Surface(GameObject part)
        {
            var source = part.GetComponent<SurfaceMaterial>();
            if (!source) return null;
            if (source.Def) return source.Def;
            var reference = material(source);
            return reference != null && reference.TryGetAsset(out var def) ? def : null;
        }

        // Copies shapes only. No behaviour of the original comes along.
        internal static int CopyColliders(Transform template, Transform parent, bool surfaces)
        {
            int count = 0;
            foreach (var source in template.GetComponentsInChildren<Collider>(true))
            {
                if (source.isTrigger || !source.enabled || !Shown(source.transform, template)) continue;
                var part = new GameObject(source.name) { layer = source.gameObject.layer };
                if (!Copy(source, part)) { Destroy(part); continue; }
                part.transform.SetParent(parent, false);
                part.transform.localPosition = Quaternion.Inverse(template.rotation) * (source.transform.position - template.position);
                part.transform.localRotation = Quaternion.Inverse(template.rotation) * source.transform.rotation;
                part.transform.localScale = source.transform.lossyScale;
                if (surfaces) Coat(part, Surface(source.gameObject));
                count++;
            }
            return count;
        }

        private static bool Shown(Transform part, Transform template)
        {
            for (; part && part != template; part = part.parent) if (!part.gameObject.activeSelf) return false;
            return true;
        }

        internal static void Coat(GameObject part, SurfaceMaterialDef surface)
        {
            if (surface) part.AddComponent<SurfaceMaterial>().Def = surface;
        }

        internal static Collider Copy(Collider source, GameObject part)
        {
            Collider copy;
            switch (source)
            {
                case BoxCollider cube:
                    var b = part.AddComponent<BoxCollider>(); b.center = cube.center; b.size = cube.size; copy = b; break;
                case SphereCollider sphere:
                    var s = part.AddComponent<SphereCollider>(); s.center = sphere.center; s.radius = sphere.radius; copy = s; break;
                case CapsuleCollider capsule:
                    var c = part.AddComponent<CapsuleCollider>(); c.center = capsule.center; c.radius = capsule.radius;
                    c.height = capsule.height; c.direction = capsule.direction; copy = c; break;
                case MeshCollider mesh when mesh.sharedMesh && mesh.convex:
                    var m = part.AddComponent<MeshCollider>(); m.convex = true; m.cookingOptions = mesh.cookingOptions; m.sharedMesh = mesh.sharedMesh; copy = m; break;
                default: return null;
            }
            copy.sharedMaterial = source.sharedMaterial;
            return copy;
        }
    }
}
