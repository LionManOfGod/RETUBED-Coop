using UnityEngine;

namespace RetubedCoop
{
    // Host: a guest keeps pressing on this limb. It gives way as it would to a hand here,
    // and never gets faster than the hand.
    internal sealed class EnemyLean : MonoBehaviour
    {
        // Reports come every 50 ms. One may be late.
        private const float Lasts = .12f;
        internal static float Pushed;
        private Rigidbody body;
        private Vector3 local, along;
        private float speed, mass, until;

        internal static void Press(Rigidbody limb, Vector3 at, Vector3 along, float speed, float mass)
        {
            if (!limb.TryGetComponent<EnemyLean>(out var lean)) lean = limb.gameObject.AddComponent<EnemyLean>();
            lean.body = limb;
            lean.local = limb.transform.InverseTransformPoint(at);
            lean.along = along;
            lean.speed = Mathf.Min(speed, 5);
            lean.mass = mass;
            lean.until = Time.fixedTime + Lasts;
            lean.enabled = true;
        }

        private void FixedUpdate()
        {
            if (!body || body.isKinematic || Time.fixedTime > until) { enabled = false; return; }
            var at = body.transform.TransformPoint(local);
            float gap = speed - Vector3.Dot(body.GetPointVelocity(at), along);
            if (gap <= 0 || mass <= 0) return;
            float push = gap / (1 / mass + Impact.Give(body, at, along));
            body.AddForceAtPosition(along * push, at, ForceMode.Impulse);
            Pushed += push;
        }
    }
}
