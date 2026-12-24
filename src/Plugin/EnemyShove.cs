using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: the limb here cannot move, so whatever runs into it is told to the host,
    // whose real limb takes the push. Blades push too, before they go in.
    internal sealed class EnemyShove : MonoBehaviour
    {
        internal const float Pause = .05f;
        internal ulong Target;
        internal byte Link;
        private float quietUntil, leanFrom;
        private Rigidbody leaner;
        private Vector3 leanAt, leanAlong;
        private float leanSpeed;

        private void OnCollisionEnter(Collision hit)
        {
            var body = hit.rigidbody;
            if (!body || body.isKinematic || hit.contactCount == 0 || Time.fixedTime < quietUntil) return;
            var contact = hit.GetContact(0);
            if (EnemyPart.ReportShove(Target, Link, contact.point, contact.normal, transform.position, hit.relativeVelocity, body))
                quietUntil = Time.fixedTime + Pause;
        }

        // The physics stops the hand anew in every step. That shows how hard it presses.
        private void OnCollisionStay(Collision hit)
        {
            var body = hit.rigidbody;
            if (!body || body.isKinematic || hit.contactCount == 0 || Time.fixedTime < quietUntil) return;
            if (leaner && leaner != body || !EnemyPart.Presses(body)) return;
            if (!leaner)
            {
                leaner = body;
                leanFrom = Time.fixedTime;
                leanSpeed = 0;
                leanAlong = Vector3.zero;
            }
            var contact = hit.GetContact(0);
            var along = Vector3.Dot(contact.normal, transform.position - contact.point) < 0 ? -contact.normal : contact.normal;
            leanAt = contact.point;
            leanAlong += along;
            leanSpeed += Mathf.Abs(Vector3.Dot(hit.impulse, along)) * Impact.Give(body, contact.point, along);
        }

        private void FixedUpdate()
        {
            if (ReferenceEquals(leaner, null) || Time.fixedTime - leanFrom < Pause) return;
            float speed = leanSpeed * Time.fixedDeltaTime / Pause;
            var along = leanAlong.normalized;
            if (leaner && speed > .05f && along != Vector3.zero) EnemyPart.ReportLean(Target, Link, leanAt, along, Mathf.Min(speed, 5), leaner);
            leaner = null;
        }
    }
}
