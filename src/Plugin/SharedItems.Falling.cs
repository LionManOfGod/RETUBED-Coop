using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private const long EaseMs = 500;

        // Guest: hides the host's copy while this player's own one is still in motion.
        internal bool Shade(uint id, out uint epoch)
        {
            epoch = 0;
            if (!views.TryGetValue(id, out var view)) return false;
            epoch = view.State.Epoch;
            view.Shaded = true;
            if (view.Root.gameObject.activeSelf) view.Root.gameObject.SetActive(false);
            return true;
        }

        internal void Unshade(uint id)
        {
            if (!views.TryGetValue(id, out var view) || !view.Shaded) return;
            view.Shaded = false;
            view.Root.gameObject.SetActive(true);
        }

        // Guest: false once the host's copy can take over, from the very same place.
        internal bool Trail(uint id, Interactable item, long since, ref long rest, long now)
        {
            if (!views.TryGetValue(id, out var view)) return now - since < 800 && !insertedIds.Contains(id);
            var state = view.State;
            var body = item.Rigidbody;
            bool still = body && body.linearVelocity.sqrMagnitude < .01f && body.angularVelocity.sqrMagnitude < .25f;
            if (!still) rest = 0;
            else if (rest == 0) rest = now;
            float apart = (item.transform.position - Position(state.Pose)).sqrMagnitude;
            bool over = state.Owner != 0 || now - view.Seen > 700 || now - since > 4000 ||
                rest != 0 && now - rest > (apart < .04f * .04f ? 100 : 600);
            Shade(id, out _);
            view.Root.SetPositionAndRotation(item.transform.position, item.transform.rotation);
            if (over) view.EaseUntil = now + EaseMs;
            return !over;
        }
    }
}
