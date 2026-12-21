using Footlong;
using UnityEngine;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        // Send only the controller calibration. The host resolves the authored grip.
        private TrackedPose Reference(Grip grip, InteractionHand hand)
        {
            if (grip.Id == 0 || !views.TryGetValue(grip.Id,out var view) || !view.Handle) return default;
            var point = view.Handle;
            var center = hand.ControllerRefTransform();
            var target = hand.ControllerRefTransform(point.ControllerReferenceTransform);
            bool wrist = point.poseMatching == GrabPoint.PoseMatchingMode.Wrist;
            if (!center || (wrist ? !hand.animator : !target)) return default;
            var position = wrist ? hand.animator.GetUnanimatedPalmPosition() : target.position;
            var rotation = wrist ? hand.animator.GetUnanimatedPalmRotation() : target.rotation;
            var inverse = Quaternion.Inverse(center.rotation);
            var offset = inverse * (position-center.position);
            var q = inverse * rotation;
            var pose = new TrackedPose(offset.x,offset.y,offset.z,q.x,q.y,q.z,q.w);
            if (PoseFrame.NearController(pose)) return pose;
            // A desktop rig or an animator still starting can lack a usable palm.
            // Center the authored palm on the controller until tracking stabilizes.
            return wrist ? new TrackedPose(0,0,0,0,0,0,1) : default;
        }

        private static GrabPoint Handle(GameObject root)
        {
            if (root.TryGetComponent<SelfLoadingFirearm>(out var gun)) return gun.mainGrip;
            if (root.TryGetComponent<Magazine>(out var magazine) && magazine.GrabPoints != null)
                foreach (var entry in magazine.GrabPoints)
                    if (entry != null && entry.grabPoint) return entry.grabPoint;
            return null;
        }

        private static bool GripOffset(Transform root, GrabPoint point, Side side, TrackedPose reference,
            out Vector3 offset, out Quaternion rotation)
        {
            offset = default;
            rotation = Quaternion.identity;
            if (!point || !PoseFrame.NearController(reference)) return false;
            var hand = side == Side.Left ? Hand.Left : Hand.Right;
            bool wrist = point.poseMatching == GrabPoint.PoseMatchingMode.Wrist;
            if (wrist && !point.mainPose) return false;
            var pose = wrist ? point.GetPalmHoldPose(hand) : point.GetControllerHoldPose(hand);
            var inverse = Quaternion.Inverse(root.rotation);
            var local = inverse * (point.transform.TransformPoint(pose.position)-root.position);
            var pivot = inverse * point.transform.rotation * pose.rotation;
            if (!(Quaternion.Dot(pivot,pivot) > .99f && Quaternion.Dot(pivot,pivot) < 1.01f)) return false;
            rotation = Rotation(reference) * Quaternion.Inverse(pivot.normalized);
            offset = Position(reference) - rotation * local;
            return offset.sqrMagnitude <= .65f*.65f;
        }

        private PoseFrame requested;
        private bool FollowHand(View view, long now, bool scripted)
        {
            var state = view.State;
            if (state.Owner != session.LocalId || !view.Handle || now-view.Seen > 150 ||
                (state.Hand != Side.Left && state.Hand != Side.Right)) return false;
            bool isLeft = state.Hand == Side.Left;
            var request = isLeft ? requested.LeftGrip : requested.RightGrip;
            if (request.Id != state.Id || request.Epoch != state.Epoch) return false;
            var reference = isLeft ? requested.LeftReference : requested.RightReference;
            if (!GripOffset(view.Asset.Object.transform, view.Handle, state.Hand, reference,
                out var offset, out var rotation)) return false;
            var controller = isLeft ? player.LeftInteractionHand : player.RightInteractionHand;
            var center = controller.ControllerRefTransform();
            if (!scripted && (!center || !controller.GripInput || controller.IsHoldingSomething)) return false;
            var pose = scripted ? (isLeft ? requested.LeftHand : requested.RightHand) : PresencePlugin.Capture(center);
            var q = Rotation(pose);
            var target = Position(pose) + q*offset;
            if (!pose.IsValid || (target-Position(state.Pose)).sqrMagnitude > .35f*.35f) return false;
            view.Root.SetPositionAndRotation(target, q*rotation);
            var contact = isLeft ? contactRight : contactLeft;
            bool supported = contact.Support && contact.Matches(request) && view.Support &&
                FollowSupport(view, !isLeft, scripted);
            hands.Hold(state.Hand,view.Handle,view.Asset.Object.transform,offset,rotation,request.Trigger,supported);
            if (view.Slide && request.Trigger <= 10) FollowSlide(view, !isLeft, scripted);
            else view.SlideGrip = null;
            return true;
        }

        private bool FollowSupport(View view, bool offLeft, bool scripted)
        {
            var controller = offLeft ? player.LeftInteractionHand : player.RightInteractionHand;
            if (controller.IsHoldingSomething || (!scripted && !controller.GripInput)) return false;
            var pose = scripted ? (offLeft ? requested.LeftHand : requested.RightHand)
                : PresencePlugin.Capture(controller.ControllerRefTransform());
            var template = view.Asset.Object.transform;
            var grip = template.InverseTransformPoint(view.Support.transform.position);
            if (!pose.IsValid || (view.Root.InverseTransformPoint(Position(pose))-grip).sqrMagnitude > .16f*.16f)
                return false;
            var inverse = Quaternion.Inverse(Rotation(pose));
            hands.Hold(offLeft ? Side.Left : Side.Right, view.Support, template,
                inverse*(view.Root.position-Position(pose)), inverse*view.Root.rotation, 0);
            return true;
        }

        private void FollowSlide(View view, bool offLeft, bool scripted)
        {
            var controller = offLeft ? player.LeftInteractionHand : player.RightInteractionHand;
            bool squeeze = offLeft ? requested.LeftSqueeze : requested.RightSqueeze;
            if (!squeeze || (!scripted && (!controller.GripInput || controller.IsHoldingSomething)))
            {
                view.SlideGrip = null;
                return;
            }
            var pose = scripted ? (offLeft ? requested.LeftHand : requested.RightHand)
                : PresencePlugin.Capture(controller.ControllerRefTransform());
            if (!pose.IsValid) return;
            // The visual slide is a translated copy in firearm space. Keep the
            // chosen handle throughout the stroke, even as the controller moves.
            var template = view.Asset.Object.transform;
            var local = view.Slide.InverseTransformPoint(Position(pose));
            if ((local-view.SlideOrigin).sqrMagnitude > .22f*.22f) return;
            if (!view.SlideGrip)
            {
                float best = float.PositiveInfinity;
                var orientation = Quaternion.Inverse(view.Slide.rotation)*Rotation(pose);
                var hand = offLeft ? Hand.Left : Hand.Right;
                foreach (var point in view.SlideHandles)
                {
                    float distance = (template.InverseTransformPoint(point.transform.position)-local).sqrMagnitude;
                    if (distance > .22f*.22f) continue;
                    // Palm and pinch points can occupy the same position.
                    var expected = Quaternion.Inverse(template.rotation) * point.transform.rotation *
                        point.GetControllerHoldPose(hand).rotation;
                    float score = distance + .0004f * (1-Mathf.Abs(Quaternion.Dot(expected.normalized,orientation)));
                    if (score >= best) continue;
                    best = score;
                    view.SlideGrip = point;
                }
            }
            if (!view.SlideGrip) return;
            var inverse = Quaternion.Inverse(Rotation(pose));
            hands.Hold(offLeft ? Side.Left : Side.Right, view.SlideGrip, template,
                inverse*(view.Slide.position-Position(pose)), inverse*view.Slide.rotation, 0);
        }

        public bool GripMatchesHost(uint id) => views.TryGetValue(id,out var view) && view.Following &&
            Vector3.Distance(view.Root.position,Position(view.State.Pose)) < .015f &&
            Quaternion.Angle(view.Root.rotation,Rotation(view.State.Pose)) < 2;

        private static void AlignGrip(Interactable item, Body body, PoseFrame frame)
        {
            Side side = body.Lease.Hand;
            var reference = side == Side.Left ? frame.LeftReference : frame.RightReference;
            if (!reference.IsValid || !GripOffset(item.transform, Handle(item.gameObject), side, reference,
                out var offset, out var rotation)) return;
            body.Offset = offset;
            body.Rotation = rotation;
            body.HasGripPose = true;
        }
    }
}
