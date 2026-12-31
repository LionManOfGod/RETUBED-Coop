using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // There is no limit on how hard a body is thrown, but walls and floors hold it. A joint can drag a limb through
    // a thin wall even when the physics watch every part, so each step looks at the way the body has come.
    internal sealed class BodyWalls : MonoBehaviour
    {
        // For trials.
        internal static int Caught;
        internal static System.Action<Vector3, Vector3> Gate;

        private Rigidbody[] parts;
        private int middle;
        private Vector3 last;
        private float until;
        private static readonly RaycastHit[] hits = new RaycastHit[24];
        private static int solid;

        internal static void Watch(GameObject on, IEnumerable<Rigidbody> bodies, Rigidbody middle, float seconds)
        {
            if (!on || !middle) return;
            var guard = on.TryGetComponent<BodyWalls>(out var old) ? old : on.AddComponent<BodyWalls>();
            guard.parts = bodies.Where(b => b).Distinct().ToArray();
            guard.middle = System.Array.IndexOf(guard.parts, middle);
            if (guard.middle < 0) { Destroy(guard); return; }
            if (guard.until < Time.time) guard.last = middle.position;
            guard.until = Time.time + seconds;
            guard.enabled = true;
            foreach (var part in guard.parts) if (!part.isKinematic) part.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        // Somebody has put the body somewhere else on purpose.
        internal void Moved() { if (parts != null && parts[middle]) last = parts[middle].position; }

        private void FixedUpdate()
        {
            if (Time.time > until || parts == null || !parts[middle]) { enabled = false; return; }
            var body = parts[middle];
            if (body.isKinematic) { last = body.position; return; }
            var at = body.position;
            // A body that flies fast enough goes through a door like a living one.
            Gate?.Invoke(at, body.linearVelocity);
            // Further than any throw goes in one step: it was put there.
            if ((at - last).sqrMagnitude > 9) { last = at; return; }
            if (Wall(last, at, out var hit))
            {
                Caught++;
                var back = hit.point + hit.normal * .22f - at;
                foreach (var part in parts)
                {
                    if (!part) continue;
                    part.position += back;
                    part.transform.position = part.position;
                    Turn(part, hit.normal);
                }
                at += back;
                if (Caught <= 20) Debug.Log($"[Walls] A body was held by {hit.collider.name} at {hit.point}.");
            }
            last = at;
            foreach (var part in parts)
            {
                if (!part || part == body || part.isKinematic || !Wall(at, part.position, out var limb)) continue;
                part.position = limb.point + limb.normal * .1f;
                part.transform.position = part.position;
                Turn(part, limb.normal);
            }
        }

        private static void Turn(Rigidbody part, Vector3 normal)
        {
            float into = Vector3.Dot(part.linearVelocity, normal);
            if (into < 0) part.linearVelocity -= normal * into;
        }

        // What never moves: no doors, no loose things, no people.
        private static bool Wall(Vector3 from, Vector3 to, out RaycastHit wall)
        {
            wall = default;
            var way = to - from;
            float far = way.magnitude;
            if (far < .01f) return false;
            if (solid == 0) solid = 1 | LayerMask.GetMask("Environment");
            int count = Physics.RaycastNonAlloc(from, way / far, hits, far, solid, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
                if (hits[i].distance > 0 && hits[i].distance < nearest && !hits[i].rigidbody) { nearest = hits[i].distance; wall = hits[i]; }
            return nearest < float.MaxValue;
        }
    }
}
