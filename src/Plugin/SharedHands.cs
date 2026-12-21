using Footlong;
using UnityEngine;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    // Only replace the rendered pose. Native tracking, grabs and prefab assets stay untouched.
    [DefaultExecutionOrder(30000)]
    internal sealed class SharedHands : MonoBehaviour
    {
        private sealed class Target
        {
            public readonly HandPose Pose, Original;
            public readonly InteractionHand Controller;
            private Transform[] applied;

            public Target(InteractionHand controller)
            {
                Controller = controller;
                Pose = new HandPose(controller.xrHand);
                Original = new HandPose(controller.xrHand);
            }

            public void Apply(bool capture)
            {
                if (!Controller || Controller.IsHoldingSomething) return;
                var anim = Controller.animator;
                if (!anim || anim.GrabbingPoint || !anim.WearingGloves) return;
                var bones = anim.WearingGloves.GetBones(Controller.xrHand);
                if (bones == null || bones.Length != HandPose.boneCount || (!capture && bones != applied)) return;
                applied = bones;
                for (int i=0; i<bones.Length; i++)
                {
                    var bone = bones[i];
                    if (!bone) continue;
                    if (capture)
                    {
                        Original.bonePositions[i] = bone.localPosition;
                        Original.boneRotations[i] = bone.localRotation;
                    }
                    bone.SetLocalPositionAndRotation(Pose.bonePositions[i],Pose.boneRotations[i]);
                }
            }

            public void Restore()
            {
                var bones = applied;
                applied = null;
                if (bones == null) return;
                for (int i=0; i<bones.Length; i++)
                {
                    var bone = bones[i];
                    if (bone && bone.localRotation == Pose.boneRotations[i] && bone.localPosition == Pose.bonePositions[i])
                        bone.SetLocalPositionAndRotation(Original.bonePositions[i],Original.boneRotations[i]);
                }
            }
        }

        private Target left, right;

        public void Bind(Player player)
        {
            left = new Target(player.LeftInteractionHand);
            right = new Target(player.RightInteractionHand);
        }

        // Undo only our own writes before native tracking runs. Reapply after late animation.
        private void Update() { left?.Restore(); right?.Restore(); }
        private void LateUpdate() { left?.Apply(false); right?.Apply(false); }
        private void OnDisable() => Update();

        private static void BlendGrip(GrabPoint point, HandPose pose, Hand hand, byte pressure, bool supported)
        {
            if ((!supported && pressure <= 10) || point.alternatePoses == null) return;
            // Trigger poses under the safety, slide catch or mag release belong to
            // those interactions. Only follow children of active layers.
            void Blend(GrabPoint.AlternatePose alternate, int depth)
            {
                var blend = alternate.blendBehaviour;
                if (depth > 4 || blend == null || !blend.enabled || !alternate.poseAsset ||
                    blend.handedness == Player.Handedness.None ||
                    (blend.handedness == Player.Handedness.Left && hand != Hand.Left) ||
                    (blend.handedness == Player.Handedness.Right && hand != Hand.Right)) return;
                float value;
                switch (blend.id)
                {
                    case "TWOHANDED" when supported: value = 1; break;
                    case "TRIGGER_TOUCH" when pressure > 10: value = 1; break;
                    case "TRIGGER_PRESS" when pressure > 10: value = pressure / 255f; break;
                    default: return;
                }
                var to = alternate.poseAsset.GetHandPose(hand);
                if (!HandPose.Valid(to)) return;
                float weight = Mathf.Clamp01(value * blend.influence);
                if (blend.enableMask) pose.LerpMasked(pose, to, weight, blend.mask);
                else pose.Lerp(pose, to, weight);
                if (alternate.subposes == null) return;
                foreach (int child in alternate.subposes)
                    if ((uint)child < point.alternatePoses.Length) Blend(point.alternatePoses[child], depth+1);
            }
            foreach (var alternate in point.alternatePoses)
                if (!alternate.isSubpose) Blend(alternate, 0);
        }

        public void Hold(Side side, GrabPoint point, Transform template, Vector3 offset,
            Quaternion rotation, byte pressure, bool supported = false)
        {
            var target = side == Side.Left ? left : right;
            if (!point.mainPose) return;
            var controller = target.Controller;
            var animator = controller.animator;
            if (!animator || animator.GrabbingPoint || controller.IsHoldingSomething) return;
            var hand = controller.xrHand;
            var source = point.mainPose.GetHandPose(hand);
            if (!HandPose.Valid(source)) return;
            var pose = target.Pose;
            pose.Copy(source);
            BlendGrip(point, pose, hand, pressure, supported);

            // Wrist (bone 1) is authored in grab-point space. Other bones are parent-relative.
            var center = controller.ControllerRefTransform();
            var inverse = Quaternion.Inverse(template.rotation);
            var wrist = inverse * (point.transform.TransformPoint(pose.bonePositions[1]) - template.position);
            var world = center.position + center.rotation * (offset + rotation * wrist);
            pose.bonePositions[1] = animator.transform.InverseTransformPoint(world);
            pose.boneRotations[1] = Quaternion.Inverse(animator.transform.rotation) * center.rotation *
                rotation * inverse * point.transform.rotation * pose.boneRotations[1];
            for (int i=0; i<HandPose.boneCount; i++)
            {
                var q = pose.boneRotations[i];
                float norm = Quaternion.Dot(q,q);
                if (!(norm >= .99f && norm <= 1.01f && pose.bonePositions[i].sqrMagnitude <= .36f))
                    return;
            }
            target.Apply(true);
        }

        public void Dispose()
        {
            enabled = false;
            Destroy(this);
        }
    }
}
