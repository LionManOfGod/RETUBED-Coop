using System;
using System.Linq;
using Footlong;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Lets the game's own distance grab find an item that only the host has.
    // The line, highlight and range stay native. The pull asks the host for the item.
    internal sealed class FarGrab : MonoBehaviour, IDistantGrabbable
    {
        private static readonly AccessTools.FieldRef<InteractionHand, IDistantGrabbable> hovering =
            AccessTools.FieldRefAccess<InteractionHand, IDistantGrabbable>("distanceGrabHovering");
        private static readonly System.Reflection.FieldInfo allowed = AccessTools.Field(typeof(Throwable), "distantGrabbable");
        private Func<bool> free;
        private Action<Side> pull;
        private Player player;

        internal static void Add(Transform view, GameObject prefab, GameObject box, Player player, Func<bool> free, Action<Side> pull)
        {
            var item = prefab.GetComponent<Interactable>();
            // A shop box has the shape of what is in it, so its display is measured instead.
            if (!box && !SharedItems.Movable(item) || !item || !item.throwable || !(bool)allowed.GetValue(item.throwable)) return;
            int count = 0;
            var root = box ? view : prefab.transform;
            foreach (var source in (box ? box : prefab).GetComponentsInChildren<Collider>(true))
            {
                if (source.isTrigger || !source.enabled && !box) continue;
                var part = new GameObject("Reach") { layer = source.gameObject.layer };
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
                    default: Destroy(part); continue;
                }
                // Found by the hand's ray, felt by nothing.
                copy.isTrigger = true;
                part.transform.SetParent(view, false);
                part.transform.localPosition = root.InverseTransformPoint(source.transform.position);
                part.transform.localRotation = Quaternion.Inverse(root.rotation) * source.transform.rotation;
                part.transform.localScale = source.transform.lossyScale;
                count++;
            }
            if (count == 0) return;
            var body = view.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var grab = view.gameObject.AddComponent<FarGrab>();
            grab.free = free;
            grab.pull = pull;
            grab.player = player;
        }

        // Points a desktop hand at the item the way the controller ray would.
        internal static bool TrialPull(Player player, string name, Vector3? near = null)
        {
            var hand = player.RightInteractionHand;
            foreach (var target in FindObjectsByType<FarGrab>(FindObjectsSortMode.None).OrderBy(t => (t.transform.position - (near ?? player.Head.position)).sqrMagnitude))
            {
                if (target.name != "Shared " + name || !target.free() || (target.transform.position - player.Head.position).sqrMagnitude > 20 * 20) continue;
                var center = target.GetComponentInChildren<Collider>().bounds.center;
                var from = center + Vector3.up * 1.2f;
                bool seen = false;
                foreach (var hit in Physics.RaycastAll(from, Vector3.down, 5, hand.HoverMask, QueryTriggerInteraction.Collide))
                    seen |= hit.rigidbody && hit.rigidbody.TryGetComponent<IDistantGrabbable>(out var found) && ReferenceEquals(found, target);
                if (!seen) throw new InvalidOperationException("The hand's ray missed the shared item.");
                hovering(hand) = target;
                Handovers.Scripted = true;
                try { target.TryDistantGrab(center); }
                finally { Handovers.Scripted = false; }
                return true;
            }
            return false;
        }

        public bool CanDistantGrab(Vector3 hoverPosition) => free();
        public void DistantGrabHovering(Vector3 hoverPosition) { }

        public Throwable TryDistantGrab(Vector3 hoverPosition)
        {
            foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand })
            {
                if (!ReferenceEquals(hovering(hand), this) || hand.IsHoldingSomething) continue;
                var input = Singleton<Footlong.Input>.I;
                if (!Handovers.Scripted && !input.GetButtonDown(Footlong.Input.XRKeyCode.Grip, hand.xrHand) &&
                    !input.GetButtonDown(Footlong.Input.XRKeyCode.Trigger, hand.xrHand)) continue;
                pull(hand == player.LeftInteractionHand ? Side.Left : Side.Right);
                break;
            }
            // Nothing to hold yet. The real item follows and the hand pulls it in.
            return null;
        }
    }
}
