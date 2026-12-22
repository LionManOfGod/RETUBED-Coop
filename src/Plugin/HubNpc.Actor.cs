using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        // SetActive(false) would drop both hands and release Interactables.
        // Snapshot once per actor. A rejected snapshot has Hidden == false
        // and leaves the actor completely untouched for a later retry.
        private sealed class Suppressed
        {
            internal readonly Sosig Actor;
            private readonly bool enabled;
            private bool applied;
            private readonly HashSet<Transform> roots = new HashSet<Transform>();
            private readonly Dictionary<Renderer,bool> renderers = new Dictionary<Renderer,bool>();
            private readonly Dictionary<Rigidbody,(bool Kinematic,bool Collisions,CollisionDetectionMode Mode)> bodies =
                new Dictionary<Rigidbody,(bool,bool,CollisionDetectionMode)>();

            internal Suppressed(Sosig actor)
            {
                Actor = actor;
                if (!actor || !actor.body || actor.body.links == null) return;
                enabled = actor.enabled;
                if (!Capture()) return;

                applied = true;
                try
                {
                    actor.enabled = false;
                    // Native PROccludable owns forceRenderingOff.
                    foreach (var r in renderers.Keys) r.enabled = false;
                    foreach (var rb in bodies.Keys)
                    {
                        rb.detectCollisions = false;
                        if (rb.isKinematic) continue;
                        if (rb.collisionDetectionMode == CollisionDetectionMode.Continuous ||
                            rb.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic)
                            rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                        rb.isKinematic = true;
                    }
                    if (!Hidden) Restore();
                }
                catch
                {
                    Restore();
                    throw;
                }
            }

            private bool Capture()
            {
                var body = Actor.body;
                roots.Add(Actor.transform);
                roots.Add(body.transform);
                foreach (var link in body.links)
                {
                    if (!link || link.body != body || Held(link.Interactable)) return false;
                    roots.Add(link.transform);
                }
                if (Actor.hands)
                {
                    if (!Hand(Actor.hands.leftHand?.Holding) || !Hand(Actor.hands.rightHand?.Holding))
                        return false;
                }
                if (body.wearing != null)
                {
                    foreach (var item in body.wearing)
                    {
                        if (!item || item.WornBy != body) return false;
                        roots.Add(item.transform);
                        if (item.skinners != null)
                            foreach (var skin in item.skinners)
                                if (skin) Remember(skin.Renderer);
                        if (item.hardAttaches != null)
                            foreach (var part in item.hardAttaches)
                                if (part != null && part.attachObject) roots.Add(part.attachObject.transform);
                    }
                    foreach (var item in body.GetAllStored())
                    {
                        if (!item || !item.IsInStorage || Held(item.interactable)) return false;
                        roots.Add(item.transform);
                    }
                }

                // Do not assume the parent of a detached link or a jointed
                // prop belongs to this actor. Never freeze a mixed compound.
                foreach (var root in roots)
                {
                    foreach (var i in root.GetComponentsInChildren<Interactable>(true))
                        if (Held(i) || !roots.Contains(i.transform)) return false;
                    foreach (var vr in root.GetComponentsInChildren<VirtualRigidbody>(true))
                    {
                        if (!vr.IsCompound) continue;
                        var compound = vr.parent;
                        if (!compound || compound.childBodies == null || !compound.Rigidbody ||
                            Held(compound.interactable)) return false;
                        foreach (var child in compound.childBodies)
                            if (!child || !roots.Contains(child.transform) || Held(child.interactable)) return false;
                        Remember(compound.Rigidbody);
                    }
                    foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true))
                    {
                        if (!roots.Contains(rb.transform)) return false;
                        Remember(rb);
                    }
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true)) Remember(r);
                }
                if (Actor.occludable && Actor.occludable.renderers != null)
                    foreach (var r in Actor.occludable.renderers) Remember(r);
                if (body.occludable && body.occludable.renderers != null)
                    foreach (var r in body.occludable.renderers) Remember(r);
                return renderers.Count != 0 && bodies.Count != 0;
            }

            private bool Hand(SosigHoldable item)
            {
                if (!item) return true;
                if (item.GetOwner() != Actor || item.IsBeingHeldByPlayer || Held(item.PlayerInteractable))
                    return false;
                roots.Add(item.transform);
                return true;
            }

            private static bool Held(Interactable item) => item && item.IsBeingHeldOrJointedBodyIsHeld;

            private void Remember(Renderer r)
            {
                if (r && !renderers.ContainsKey(r)) renderers.Add(r,r.enabled);
            }

            private void Remember(Rigidbody rb)
            {
                if (!bodies.ContainsKey(rb))
                    bodies.Add(rb,(rb.isKinematic,rb.detectCollisions,rb.collisionDetectionMode));
            }

            internal bool Hidden
            {
                get
                {
                    if (!applied || !Actor || Actor.enabled) return false;
                    foreach (var r in renderers.Keys) if (!r || r.enabled) return false;
                    foreach (var rb in bodies.Keys)
                        if (!rb || !rb.isKinematic || rb.detectCollisions) return false;
                    return true;
                }
            }

            internal bool Restored
            {
                get
                {
                    if (applied || !Actor || Actor.enabled != enabled) return false;
                    foreach (var pair in renderers)
                        if (!pair.Key || pair.Key.enabled != pair.Value) return false;
                    foreach (var pair in bodies)
                    {
                        var b = pair.Key;
                        if (!b || b.isKinematic != pair.Value.Kinematic || b.detectCollisions != pair.Value.Collisions ||
                            b.collisionDetectionMode != pair.Value.Mode) return false;
                    }
                    return true;
                }
            }

            internal void Restore()
            {
                if (!applied) return;
                foreach (var pair in bodies)
                {
                    var rb = pair.Key;
                    if (!rb) continue;
                    var old = pair.Value;
                    // A native pickup, compound rebuild or another owner
                    // may already have resumed physics. Do not undo it.
                    if (rb.isKinematic && !rb.detectCollisions && !old.Kinematic &&
                        !Held(rb.GetComponent<Interactable>()) && StillOwned(rb))
                    {
                        rb.isKinematic = false;
                        rb.collisionDetectionMode = old.Mode;
                    }
                    if (old.Collisions && !rb.detectCollisions) rb.detectCollisions = true;
                }
                foreach (var pair in renderers)
                    if (pair.Key && pair.Value) pair.Key.enabled = true;
                if (Actor) Actor.enabled = enabled;
                applied = false;
            }

            private bool StillOwned(Rigidbody rb)
            {
                if (rb.TryGetComponent<CompoundRigidbody>(out var compound))
                {
                    foreach (var child in compound.childBodies)
                        if (!child || !roots.Contains(child.transform) || Held(child.interactable)) return false;
                }
                if (rb.TryGetComponent<SosigHoldable>(out var held) && held.GetOwner() != Actor) return false;
                if (rb.TryGetComponent<SosigWearable>(out var worn) && (!Actor || worn.WornBy != Actor.body)) return false;
                if (rb.TryGetComponent<Storable>(out var item) && item.IsInStorage &&
                    (!Actor || item.inStorage?.GetSosigWearable()?.WornBy != Actor.body)) return false;
                return true;
            }
        }
    }
}
