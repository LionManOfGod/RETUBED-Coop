using UnityEngine;

namespace RetubedCoop
{
    // The game's characters hop along on their lowest part, with one sound per hop. This is
    // SosigBody.TickFootsteps with the same curves and sound, for a player's figure.
    internal sealed partial class PlayerView
    {
        private const float Standing = .5f;
        // How much of the hop each part follows. The head stays where the player's head is.
        private static readonly float[] Follow = { 1, .4f, .1f };
        private Vector3 walkedFrom, drift, bounce;
        private float hopAt, stride, strideSum;
        private int strides;
        private bool walking;
        internal static int Steps;
        internal Vector3 Bounce => bounce;
        // How far the shown head is from where the player's head puts it.
        internal float HeadSlip { get; private set; }
        internal float Drift => new Vector2(drift.x, drift.z).magnitude;

        private void Walk(bool upright)
        {
            float dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
            var at = markers[0].position;
            var moved = at - walkedFrom;
            walkedFrom = at;
            if (dt <= 0) return;
            // A teleport or a first sight is not a walk.
            if (moved.sqrMagnitude > 1) moved = Vector3.zero;
            drift = Vector3.Lerp(drift, moved / dt, 1 - Mathf.Exp(-6 * dt));
            float speed = Drift, rise = Mathf.Abs(drift.y);
            // Leaning and looking around move the head too. A jump or a fall has no steps.
            walking = upright && !Emerging && speed > (walking ? Standing * .7f : Standing) && !(rise > 1.5f && rise > speed * .9f);
            if (!walking && stride <= 0 && bounce == Vector3.zero || !Footfall.Learn()) return;
            float effort = walking ? Footfall.Effort(speed) : 0;
            stride = Mathf.MoveTowards(stride, effort, 6 * dt);
            if (walking) { strideSum += effort; strides++; }
            hopAt += effort * dt * Footfall.Pace;
            if (hopAt >= 1)
            {
                hopAt %= 1;
                Steps++;
                Footfall.Play(bones[0].position, strides > 0 ? strideSum / strides : effort);
                strideSum = strides = 0;
            }
            float height = Mathf.Clamp01(stride * .5f) * Footfall.Hop.Evaluate(hopAt), side = stride * .5f * Footfall.Sway.Evaluate(hopAt * .5f);
            bounce = Vector3.Lerp(bounce, stride <= 0 ? Vector3.zero : new Vector3(side, height, 0), 1 - Mathf.Exp(-25 * dt));
            if (stride <= 0 && bounce.sqrMagnitude < 1e-6f) bounce = Vector3.zero;
            if (!upright) return;
            for (int i = 0; i < Follow.Length; i++) bones[i].position += root.rotation * bounce * Follow[i];
            HeadSlip = Vector3.Distance(bones[3].position, markers[0].position - markers[0].rotation * new Vector3(0, .1f, .1f));
        }
    }
}
