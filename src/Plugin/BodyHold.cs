using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The glove closes on a fallen player as it does on an enemy. Each of the four parts
    // takes copies of the grips on the same part of an enemy, and the game wraps the hand
    // around them. The glove then stays on the body while the real hand pulls ahead.
    internal sealed class BodyHold
    {
        private sealed class Spot { internal GrabPoint Point; internal Vector3 At, Out; internal Quaternion Turn; }
        private static List<Spot>[] spots;
        private static GameObject holder;
        private readonly List<Spot>[] mine = new List<Spot>[4];
        private Spot spot;
        private HandAnimator glove;
        private InteractionHand by;
        private int part;
        internal static int Shown;
        internal static string Grip;

        // The grips outlive the level they were taken from, but the game may drop the hand shapes they point to.
        private static bool Fit(GrabPoint point) => point && point.mainPose;
        private static float off;
        internal static int Failed;

        // Only a picture. Whatever goes wrong here must not end the session, as it once did.
        internal void Update(InteractionHand hand, TrackedPose[] body)
        {
            if (Time.unscaledTime < off) return;
            try { Follow(hand, body); }
            catch (System.Exception error)
            {
                off = Time.unscaledTime + 3;
                if (Failed++ < 3) Debug.LogWarning("[Carry] The glove does not close: " + error);
                try { Release(); } catch { glove = null; spot = null; }
                Forget();
            }
        }

        private static void Forget()
        {
            if (holder) Object.Destroy(holder);
            holder = null;
            spots = null;
        }

        private void Follow(InteractionHand hand, TrackedPose[] body)
        {
            var animator = hand ? hand.animator : null;
            if (body == null || !animator || hand.IsHoldingSomething) { Release(); return; }
            if (glove && glove != animator || spot != null && !Fit(spot.Point)) Release();
            if (!glove && !Take(hand, animator, body)) return;
            Place(spot, body[part]);
        }

        private static void Place(Spot spot, TrackedPose link)
        {
            var spin = new Quaternion(link.Qx, link.Qy, link.Qz, link.Qw);
            spot.Point.transform.SetPositionAndRotation(new Vector3(link.X, link.Y, link.Z) + spin * (spot.At + spot.Out), spin * spot.Turn);
        }

        private bool Take(InteractionHand hand, HandAnimator animator, TrackedPose[] body)
        {
            if (holder && spots.Any(list => list.Any(s => !Fit(s.Point)))) { Debug.Log("[Carry] Takes the grips anew."); Forget(); }
            if (!holder && !Create()) return false;
            var palm = animator.GetUnanimatedPalmPosition();
            float Far(int i) => (new Vector3(body[i].X, body[i].Y, body[i].Z) - palm).sqrMagnitude;
            part = 0;
            for (int i = 1; i < body.Length; i++) if (Far(i) < Far(part)) part = i;
            // Each hand has its own copies, so both can hold the same part.
            var here = mine[part];
            if (here == null || here.Any(s => !Fit(s.Point)))
                here = mine[part] = spots[part].Select(s => new Spot { Point = Copy(s.Point), At = s.At, Turn = s.Turn }).ToList();
            if (here.Count == 0) return false;
            foreach (var s in here) { s.Out = Vector3.zero; Place(s, body[part]); }
            spot = here.OrderBy(s => (s.Point.transform.position - palm).sqrMagnitude).First();
            spot.Point.AlignShapeOffset(animator);
            Clear(animator, body[part]);
            glove = animator;
            by = hand;
            glove.SetGrab(spot.Point);
            Feel(true);
            Shown++;
            return true;
        }

        // A player's figure wears a jacket over the shape that the grips are made for. The hand
        // would vanish in it, so the grip moves out on the side where the palm lies.
        private const float Jacket = .09f;
        private void Clear(HandAnimator animator, TrackedPose link)
        {
            var point = spot.Point;
            point.UpdateBlendedPose(animator.hand, 1);
            var pose = point.ReadBlendedPose(animator.hand);
            Vector3 palm = pose.bonePositions[1];
            if (point.UsesHandPoseModifiers(animator.hand))
            {
                var more = Pose.identity;
                point.ApplyPoseModifiers(animator.hand, ref more);
                palm = more.rotation * palm + more.position;
            }
            var away = Quaternion.Inverse(new Quaternion(link.Qx, link.Qy, link.Qz, link.Qw)) * (point.transform.TransformPoint(palm) - new Vector3(link.X, link.Y, link.Z));
            away.y = 0;
            spot.Out = away.normalized * Jacket;
            Place(spot, link);
        }

        private static GrabPoint Copy(GrabPoint model)
        {
            var copy = Object.Instantiate(model, holder.transform);
            copy.transform.localScale = model.transform.lossyScale;
            return copy;
        }

        // The copies hang under an object that stays off, so the game never offers them to a hand.
        private static bool Create()
        {
            var actor = Enemy.Body;
            if (!actor) return false;
            holder = new GameObject("Co-op body grips");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            spots = actor.links.Select(link => link.GetComponentsInChildren<GrabPoint>(true).Where(Fit).Select(model =>
            {
                var back = Quaternion.Inverse(link.transform.rotation);
                return new Spot { Point = Copy(model), At = back * (model.transform.position - link.transform.position), Turn = back * model.transform.rotation };
            }).ToList()).ToArray();
            Grip = string.Join(" | ", spots.Select((list, i) => $"{actor.links[i].name} turned {Quaternion.Inverse(actor.transform.rotation) * actor.links[i].transform.rotation}: " +
                string.Join(", ", list.Select(s => $"{s.Point.name} at {s.At:F2} buzz={!s.Point.haptic.IsEmpty}"))));
            return true;
        }

        internal void Release()
        {
            if (glove && spot != null && glove.GrabbingPoint == spot.Point) glove.SetGrab(null);
            if (glove && by && spot != null && spot.Point) Feel(false);
            glove = null;
            spot = null;
        }

        // The game's sound and buzz for taking hold and for letting go.
        private void Feel(bool take)
        {
            // The gloves' own sound comes first, then the one of the grip.
            var gloves = glove.WearingGloves;
            AudioProfileGrip profile = null;
            if (!(gloves && gloves.gripAudioOverride.TryGetAsset(out profile)) && !spot.Point.audio.TryGetAsset(out profile)) profile = by.GetGripAudio();
            if (profile)
                Singleton<Audio>.I.PlaySound(take ? profile.Grab : profile.Release, new SoundParams
                {
                    Transform = by.transform,
                    ExtraParameters = new[] { ("Intensity", Mathf.Clamp01(by.velocityEstimator.GetVelocityEstimate().magnitude * .125f)) }
                });
            if (profile) Heard++;
            if (spot.Point.haptic.TryGetAsset(out var buzz))
                Singleton<Haptic>.I.PlayHaptic(take ? buzz.Grab : buzz.Release, by.xrHand == Footlong.Input.XRHand.Left ? Player.Handedness.Left : Player.Handedness.Right);
        }
        internal static int Heard;
    }
}
