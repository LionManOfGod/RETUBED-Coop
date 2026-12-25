using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PlayerView
    {
        private readonly Posture posture = new Posture();
        internal Posture Posture => posture;

        private void Stand(Transform head, float height)
        {
            posture.Update(head.position, head.rotation, height, Time.unscaledDeltaTime);
            for (int i = 0; i < 4; i++) bones[i].SetPositionAndRotation(posture.Limbs[i].position, posture.Limbs[i].rotation);
        }

        // Bullets and blows meet the body where it lies.
        internal void AlignBody(RemoteTarget target)
        {
            target.Lies = posture.Lying > .5f && !Emerging;
            if (!target.Lies) return;
            target.Feet = posture.Feet;
            target.Neck = posture.Neck;
            target.Front = posture.Front;
        }
    }
}
