using UnityEngine;

namespace RetubedCoop
{
    // The host's enemies hop along in its own game, and the hop comes with their limbs.
    // Its sound does not, so a guest's game makes it here.
    internal sealed partial class EnemyView
    {
        private const float Standing = .5f;
        private Vector3 walkedFrom, drift;
        private float hopAt, effortSum;
        private int strides;
        private bool walking;
        internal static int Steps;

        private void Walk(bool dead)
        {
            float dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
            var at = bones[1].position;
            var moved = at - walkedFrom;
            walkedFrom = at;
            if (dt <= 0) return;
            // Far enemies arrive in jumps, and nobody hears those.
            if (moved.sqrMagnitude > 1) moved = Vector3.zero;
            drift = Vector3.Lerp(drift, moved / dt, 1 - Mathf.Exp(-6 * dt));
            float speed = new Vector2(drift.x, drift.z).magnitude, rise = Mathf.Abs(drift.y);
            // One that is down, thrown or carried does not walk.
            walking = !dead && bones[1].up.y > .7f && bones[0].gameObject.activeSelf && bones[0].position.y < at.y &&
                speed > (walking ? Standing * .7f : Standing) && !(rise > 1.5f && rise > speed * .9f);
            if (!walking || !Footfall.Learn()) return;
            float effort = Footfall.Effort(speed);
            effortSum += effort;
            strides++;
            hopAt += effort * dt * Footfall.Pace;
            if (hopAt < 1) return;
            hopAt %= 1;
            Steps++;
            if (BotNumber != 0 && RaidBots.Silent(BotKind, BotNumber)) Hush.Steps++;
            else if (BotNumber != 0 && RaidBots.Heavy(BotKind, BotNumber)) { if (speed < HeavySteps.Flies) Footfall.Heavy(bones[0].position); }
            else Footfall.Play(bones[0].position, effortSum / strides);
            effortSum = strides = 0;
        }
    }
}
