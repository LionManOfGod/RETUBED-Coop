using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal void TrialRifle(uint id, out Vector3 pivot, out Vector3 front)
        {
            var view = views[id];
            if (!view.Fore) throw new InvalidOperationException("Missing rifle foregrip.");
            var root = view.Asset.Object.transform;
            pivot = view.Root.TransformPoint(root.InverseTransformPoint(view.Handle.transform.position));
            front = view.Root.TransformPoint(root.InverseTransformPoint(view.Fore.transform.position));
        }
    }

    internal sealed partial class HandoffTrial
    {
        private readonly bool rifle = Environment.GetEnvironmentVariable("RETUBED_COOP_RIFLE") == "1";
        private GrabPoint fore;
        private Vector3 pivot, front;
        private Quaternion neutral;
        private bool steered, returnedAim, sampled;

        private void PrepareRifle()
        {
            var gun = item.GetComponent<SelfLoadingFirearm>();
            fore = SharedItems.Foregrip(item.gameObject,gun.mainGrip);
            if (!fore) throw new InvalidOperationException("No native aimable foregrip.");
            var chamber = gun.GetBarrel(0).chamber;
            var ammo = new CombatItems().TrialItem("extref://footlong.base/Round_556x45mm_FMJ_M855");
            if (!chamber.Loaded()) chamber.LoadRound(new RoundData(ammo),true);
            gun.SetHammerCocked(true);
            gun.SetSafetyEngaged(false);
        }

        private PoseFrame ReachRifle(SharedItems shared, PoseFrame frame, ItemState s, TrackedPose head,
            TrackedPose hand, long elapsed)
        {
            bool brace = elapsed >= 1000 && elapsed < 2600;
            var off = frame.LeftHand;
            if (brace)
            {
                if (!sampled)
                {
                    shared.TrialRifle(s.Id,out pivot,out front);
                    sampled = true;
                }
                var angle = 25f*Mathf.Clamp01((elapsed-1300)/400f);
                var axis = (front-pivot).normalized;
                var normal = Vector3.Cross(axis, Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up);
                var point = pivot + Quaternion.AngleAxis(angle,normal)*(front-pivot);
                off = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
            }
            var pose = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,off,hand);
            var request = shared.Request(pose,brace,elapsed < 3500,0,
                elapsed >= 2100 && elapsed < 2400 ? (byte)255 : (byte)0);
            if (brace && (request.LeftGrip.Id != s.Id || request.LeftSqueeze))
                throw new InvalidOperationException("Offhand missed rifle.");
            return request;
        }

        private void CheckRifle(SharedItems shared, ItemState s, bool guest, long elapsed, PoseSession session,
            Dictionary<ulong,PlayerView> avatars)
        {
            var facing = new Quaternion(s.Pose.Qx,s.Pose.Qy,s.Pose.Qz,s.Pose.Qw);
            if (elapsed < 1200) { neutral = facing; return; }
            float turn = Quaternion.Angle(neutral,facing);
            if (!steered && s.Shots == 1 && turn > 23 && turn < 27)
            {
                if (guest) steered = shared.GripMatchesHost(s.Id);
                else if (avatars.TryGetValue(s.Owner,out var avatar) &&
                    session.Looks.TryGetValue(s.Owner,out var look) && Matches(fore,look,0,false) &&
                    avatar.TrialWrist(0,fore) && avatar.TrialFingers(0,look) &&
                    avatar.TrialWrist(1,item.GetComponent<SelfLoadingFirearm>().mainGrip))
                {
                    steered = true;
                    avatar.CaptureGrip(item.transform,"rifle.png");
                }
                if (steered) Debug.Log($"[CoopTrial] Rifle steered {turn} degrees");
            }
            if (steered && turn < 2 && elapsed > 2600 && (!guest || shared.GripMatchesHost(s.Id)))
                returnedAim = true;
        }
    }
}
