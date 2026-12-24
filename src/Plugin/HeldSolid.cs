using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // What another player holds, as something that this player's own held items knock
    // against. Everything else passes through: the other game decides about the rest.
    internal sealed class HeldSolid : MonoBehaviour
    {
        // The game's camera tablet has this layer. It meets items, but neither walking,
        // enemy sight nor the hands take notice of it.
        internal const int Layer = 10;
        internal static readonly List<HeldSolid> All = new List<HeldSolid>();
        internal static int Touches;
        internal ulong Owner;
        internal Side Side;
        // Set when the host's game has it as a shared item.
        internal uint Item, Epoch;
        internal Transform Shown { get; private set; }
        internal Transform Template { get; private set; }
        internal FirearmBase Gun { get; private set; }
        private Collider[] shapes;
        private readonly List<(Collider Mine, Collider Other, Interactable Item)> passing = new List<(Collider, Collider, Interactable)>();

        internal static HeldSolid Add(Transform shown, Transform template, ulong owner, Side side)
        {
            var solid = Solid.Follow(shown, "Co-op held item", Layer);
            Solid.CopyColliders(template, solid.transform, true);
            foreach (var part in solid.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
            var held = solid.gameObject.AddComponent<HeldSolid>();
            held.Shown = shown;
            held.Template = template;
            held.Gun = template.GetComponent<FirearmBase>();
            held.Owner = owner;
            held.Side = side;
            held.shapes = solid.GetComponentsInChildren<Collider>(true);
            solid.gameObject.SetActive(true);
            return held;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        internal static void Drop(ref HeldSolid held)
        {
            if (held) Destroy(held.gameObject);
            held = null;
        }

        private void OnCollisionEnter(Collision hit)
        {
            var item = hit.rigidbody ? hit.rigidbody.GetComponent<Interactable>() : null;
            if (item && item.Root.IsBeingHeld) { Touches++; return; }
            foreach (var shape in shapes)
            {
                if (!shape || passing.Exists(p => p.Mine == shape && p.Other == hit.collider)) continue;
                Physics.IgnoreCollision(shape, hit.collider);
                passing.Add((shape, hit.collider, item));
            }
        }

        // Bullets meet every layer, and the shown gun can trail the real muzzle a little.
        internal static void Fired(ulong owner)
        {
            foreach (var held in All)
                if (held.Owner == owner) held.Solidify(false);
        }

        private float openUntil;
        private void Solidify(bool on)
        {
            openUntil = on ? 0 : Time.time + .15f;
            // Unity forgets ignored pairs when a collider goes off.
            passing.Clear();
            foreach (var shape in shapes) if (shape) shape.enabled = on;
        }

        private void FixedUpdate()
        {
            if (openUntil != 0 && Time.time >= openUntil) Solidify(true);
            // Somebody picked up what lay in the way before.
            for (int i = passing.Count - 1; i >= 0; i--)
            {
                var (mine, other, item) = passing[i];
                if (other && mine && !(item && item.Root.IsBeingHeld)) continue;
                if (other && mine) Physics.IgnoreCollision(mine, other, false);
                passing.RemoveAt(i);
            }
        }

        internal static Vector3 Middle(Transform root) => root.GetComponentInChildren<MeshRenderer>() is { } part && part ? part.bounds.center : root.position;

        // From a point to the nearest visible part.
        internal static float Distance(Transform root, Vector3 point)
        {
            float best = float.MaxValue;
            foreach (var mesh in root.GetComponentsInChildren<MeshFilter>())
            {
                if (!mesh.sharedMesh) continue;
                var part = mesh.transform;
                var near = part.TransformPoint(mesh.sharedMesh.bounds.ClosestPoint(part.InverseTransformPoint(point)));
                best = Mathf.Min(best, (near - point).sqrMagnitude);
            }
            return best == float.MaxValue ? best : Mathf.Sqrt(best);
        }
    }
}
