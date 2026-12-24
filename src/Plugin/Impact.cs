using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // How two bodies share a collision, as the game's physics works it out.
    internal static class Impact
    {
        // One over the mass that a body puts behind a push at this point.
        internal static float Give(Rigidbody body, Vector3 at, Vector3 along)
        {
            float give = 1 / Mathf.Max(.05f, body.mass);
            if (body.freezeRotation) return give;
            var turn = body.rotation * body.inertiaTensorRotation;
            var twist = Quaternion.Inverse(turn) * Vector3.Cross(at - body.worldCenterOfMass, along);
            var inertia = body.inertiaTensor;
            for (int i = 0; i < 3; i++) if (inertia[i] > .00001f) give += twist[i] * twist[i] / inertia[i];
            return give;
        }

        // The Muscle Meat effect pushes harder, with a fist or a held weapon.
        internal static float Extra(float impulse, float strength, float mass, float other) => impulse * strength / (mass + other);

        internal static float OwnStrength()
        {
            var effects = Singleton<Player>.I ? (IStatusEffectCollection)Singleton<Player>.I.StatusEffects : null;
            return effects != null && effects.TryGetStatusEffect(CommonStatusEffects.MuscleMeat, out var effect) && effect != null ? effect.Magnitude : 0;
        }
    }
}
