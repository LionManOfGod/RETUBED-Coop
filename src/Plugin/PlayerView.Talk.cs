using UnityEngine;

namespace RetubedCoop
{
    // A talking player's head jerks around in random directions. Only the picture moves:
    // hits, revives and the place the voice comes from use the real head.
    internal sealed partial class PlayerView
    {
        private const float Quiet = .008f, Loud = .08f, SmallLean = 9, BigLean = 24, JerkSeconds = .055f, Neck = .2f;
        internal float Speech { get; set; }
        private float excitement, jerkAt;
        private Vector2 lean, leanTo;
        internal Vector2 Lean => lean;

        private void Chatter()
        {
            float target = Speech <= Quiet ? 0 : Mathf.Lerp(SmallLean, BigLean, Mathf.InverseLerp(Quiet, Loud, Speech));
            // Gaps between syllables are short. The head settles once the talking stops.
            excitement = target > excitement ? target : Mathf.MoveTowards(excitement, target, 150 * Time.unscaledDeltaTime);
            if (excitement <= 0) leanTo = Vector2.zero;
            else if (Time.unscaledTime >= jerkAt)
            {
                jerkAt = Time.unscaledTime + JerkSeconds * Random.Range(.7f, 1.3f);
                float angle = Random.Range(0, 2 * Mathf.PI);
                leanTo = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (excitement * Random.Range(.55f, 1));
            }
            lean = Vector2.Lerp(lean, leanTo, 1 - Mathf.Exp(-45 * Time.unscaledDeltaTime));
            if (lean.sqrMagnitude < .0004f) { lean = Vector2.zero; return; }
            var head = bones[3];
            var axis = head.rotation * new Vector3(lean.x, 0, lean.y);
            head.RotateAround(head.position - head.up * Neck, axis, lean.magnitude);
        }
    }
}
