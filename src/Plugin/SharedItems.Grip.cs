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
            if (root.TryGetComponent<HandGrenade>(out var grenade) &&
                HarmonyLib.Traverse.Create(grenade).Field<GrabPoint[]>("mainGrab").Value is GrabPoint[] handles)
                foreach (var point in handles)
                    if (point && point.mainPose) return point;
            if (root.GetComponent<Attachment>()) return AccessoryGrip(root);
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

        private const int MountedStart = PoseFrame.MountedStart;

        internal static GrabPoint MountedGrip(GameObject root)
        {
            foreach (var grip in root.GetComponentsInChildren<Footlong.Grip>(true))
                if (grip.type == Footlong.Grip.GripType.Aimable && grip.grabPoint && grip.grabPoint.mainPose &&
                    grip.GetComponentInParent<Attachment>(true)?.gameObject == root)
                    return grip.grabPoint;
            return null;
        }

        private static GrabPoint AccessoryGrip(GameObject root)
        {
            var aim = MountedGrip(root);
            if (aim) return aim;
            var part = root.GetComponent<Attachment>();
            if (!part) return null;
            foreach (var point in root.GetComponentsInChildren<GrabPoint>(true))
                if (point && point.mainPose && point.GetComponentInParent<Attachment>(true) == part &&
                    (part.NonAttachableGrabPoints == null || System.Array.IndexOf(part.NonAttachableGrabPoints,point) < 0)) return point;
            return null;
        }

        private static Vector3 MountedAnchor(MountedVisual part) => part.Root.TransformPoint(
            part.Asset.Object.transform.InverseTransformPoint(part.Fore.transform.position));

        private bool CurrentMount(Contact contact)
        {
            if (contact.Fore < MountedStart) return true;
            int index = contact.Fore - MountedStart;
            return views.TryGetValue(contact.Main.Id,out var view) && index < view.Mounted.Count &&
                contact.Mount != null && view.Mounted[index] == contact.Mount && contact.Mount.Root;
        }

        private static GrabPoint HostPoint(Body body, byte slot)
        {
            if (slot < MountedStart) return Selected(body.Fore,slot);
            int index = slot-MountedStart;
            if (!body.Gun || index >= body.Snapshot.PartCount) return null;
            var part = body.Mounted[index];
            if (!part || !part.Attached) return null;
            if (body.SelectedMount != part)
            {
                body.SelectedMount = part;
                body.SelectedPoint = AccessoryGrip(part.gameObject);
                body.Aimable = MountedGrip(part.gameObject) != null;
            }
            return body.SelectedPoint;
        }

        internal static GrabPoint[] Foregrips(GameObject root, GrabPoint main)
        {
            if (!main) return null;
            var points = new System.Collections.Generic.List<GrabPoint>();
            foreach (var grip in root.GetComponentsInChildren<Footlong.Grip>(true))
            {
                var point = grip.grabPoint;
                if (grip.GetComponentInParent<Attachment>(true) || !grip.enabled || grip.type != Footlong.Grip.GripType.Aimable ||
                    !point || point == main || !point.mainPose) continue;
                var axis = root.transform.InverseTransformDirection(point.transform.position-main.transform.position);
                if (axis.z > .04f && axis.sqrMagnitude >= .06f*.06f && axis.sqrMagnitude < .8f*.8f &&
                    !points.Contains(point)) points.Add(point);
                if (points.Count == MountedStart-1) break;
            }
            return points.Count == 0 ? null : points.ToArray();
        }

        // Rotate about the main grip so steering never pulls it away from the controller.
        private static bool Steer(Transform root, GrabPoint main, Vector3 front, TrackedPose primary,
            TrackedPose off, ref Vector3 offset, ref Quaternion rotation)
        {
            if (!off.IsValid || !primary.IsValid) return false;
            var rear = root.InverseTransformPoint(main.transform.position);
            if ((front-rear).sqrMagnitude > .8f*.8f || (front-rear).sqrMagnitude < .06f*.06f) return false;
            var pivot = offset + rotation * rear;
            var axis = rotation * (front-rear);
            var goal = Quaternion.Inverse(Rotation(primary)) * (Position(off)-Position(primary)) - pivot;
            if (goal.sqrMagnitude < .05f*.05f || Mathf.Abs(goal.magnitude-axis.magnitude) > .14f ||
                Vector3.Angle(axis,goal) > 65) return false;
            rotation = Quaternion.FromToRotation(axis,goal) * rotation;
            offset = pivot - rotation * rear;
            return true;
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
            var contact = isLeft ? contactRight : contactLeft;
            var off = isLeft ? requested.RightHand : requested.LeftHand;
            var other = isLeft ? player.RightInteractionHand : player.LeftInteractionHand;
            var second = isLeft ? requested.RightGrip : requested.LeftGrip;
            var mount = requested.Foregrip >= MountedStart && CurrentMount(contact) ? contact.Mount : null;
            var fore = mount != null ? mount.Fore : Selected(view.Fore,requested.Foregrip);
            bool aiming = fore && contact.Fore == requested.Foregrip && contact.Matches(request) && contact.Matches(second) && !other.IsHoldingSomething &&
                (scripted || other.GripInput);
            if (aiming && !scripted) off = PresencePlugin.Capture(other.ControllerRefTransform());
            if (aiming && (mount == null || mount.Aimable))
            {
                var front = mount != null ? view.Root.InverseTransformPoint(MountedAnchor(mount)) :
                    view.Asset.Object.transform.InverseTransformPoint(fore.transform.position);
                aiming = Steer(view.Asset.Object.transform,view.Handle,front,pose,off,ref offset,ref rotation);
            }
            var q = Rotation(pose);
            var target = Position(pose) + q*offset;
            if (!pose.IsValid || (target-Position(state.Pose)).sqrMagnitude > .35f*.35f) return false;
            view.Root.SetPositionAndRotation(target, q*rotation);
            if (aiming)
            {
                var inverse = Quaternion.Inverse(Rotation(off));
                var anchor = mount?.Root ?? view.Root;
                hands.Hold(isLeft ? Side.Right : Side.Left,fore,mount?.Asset.Object.transform ?? view.Asset.Object.transform,
                    inverse*(anchor.position-Position(off)),inverse*anchor.rotation,0);
            }
            bool supported = contact.Support && contact.Matches(request) && view.Support &&
                FollowSupport(view, !isLeft, scripted);
            hands.Hold(state.Hand,view.Handle,view.Asset.Object.transform,offset,rotation,request.Trigger,supported || aiming);
            if (view.Slide && request.Trigger <= 10) FollowSlide(view, !isLeft, scripted);
            else view.SlideGrip = null;
            return true;
        }

        // The supporting hand has no lease of its own. Match the same reach
        // as FollowSupport before aligning its hitbox to the rendered palm.
        internal Side SupportHand(ulong owner, PoseFrame frame)
        {
            if ((frame.LeftGrip.Id == 0) == (frame.RightGrip.Id == 0)) return Side.None;
            bool left = frame.LeftGrip.Id == 0;
            var main = left ? frame.RightGrip : frame.LeftGrip;
            var item = FindBody(main.Id);
            if (!item || !bodies.TryGetValue(item,out var body) || body.Suspended || !body.Support ||
                body.Lease.Owner != owner || body.Lease.Epoch != main.Epoch ||
                body.Lease.Hand != (left ? Side.Right : Side.Left)) return Side.None;
            var off = left ? frame.LeftHand : frame.RightHand;
            return (Position(off)-body.Support.transform.position).sqrMagnitude <= .16f*.16f
                ? (left ? Side.Left : Side.Right) : Side.None;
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

        private static GrabPoint Selected(GrabPoint[] points, byte slot) =>
            points != null && slot > 0 && slot <= points.Length ? points[slot-1] : null;

        private static void AlignGrip(Interactable item, Body body, PoseFrame frame, long age)
        {
            Side side = body.Lease.Hand;
            var reference = side == Side.Left ? frame.LeftReference : frame.RightReference;
            if (!reference.IsValid || !GripOffset(item.transform, Handle(item.gameObject), side, reference,
                out var offset, out var rotation)) return;
            var other = side == Side.Left ? frame.RightGrip : frame.LeftGrip;
            var off = side == Side.Left ? frame.RightHand : frame.LeftHand;
            var fore = HostPoint(body,frame.Foregrip);
            if (fore && (frame.Foregrip < MountedStart || body.Aimable) && age >= 0 && age <= 150 && other.Id == body.Lease.Id &&
                other.Epoch == body.Lease.Epoch && (frame.Foregrip >= MountedStart || other.Trigger == 0) &&
                (side == Side.Left ? frame.RightGun : frame.LeftGun).Item == 0 &&
                ItemLease.DistanceSquared(frame.Head,off) <= 2.25f && Clear(frame.Head,off))
                Steer(item.transform,body.Gun.mainGrip,item.transform.InverseTransformPoint(fore.transform.position),
                    side == Side.Left ? frame.LeftHand : frame.RightHand,off,ref offset,ref rotation);
            body.Offset = offset;
            body.Rotation = rotation;
            body.HasGripPose = true;
        }
    }
}
