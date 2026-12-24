using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: the limb here cannot move, so whatever runs into it is told to the host,
    // whose real limb takes the push. Blades push too, before they go in.
    internal sealed class EnemyShove : MonoBehaviour
    {
        internal ulong Target;
        internal byte Link;
        private float quietUntil;

        private void OnCollisionEnter(Collision hit)
        {
            var body = hit.rigidbody;
            if (!body || body.isKinematic || hit.contactCount == 0 || Time.fixedTime < quietUntil) return;
            var contact = hit.GetContact(0);
            if (EnemyPart.ReportShove(Target, Link, contact.point, contact.normal, transform.position, hit.relativeVelocity, body))
                quietUntil = Time.fixedTime + .05f;
        }
    }
}
