using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal void TrialRifle(uint id, int index, out Vector3 pivot, out Vector3 front)
        {
            var view = views[id];
            if (view.Fore == null || view.Fore.Length <= index) throw new InvalidOperationException("Missing rifle foregrip.");
            var root = view.Asset.Object.transform;
            pivot = view.Root.TransformPoint(root.InverseTransformPoint(view.Handle.transform.position));
            front = view.Root.TransformPoint(root.InverseTransformPoint(view.Fore[index].transform.position));
        }
    }

    internal sealed partial class HandoffTrial
    {
        private readonly bool rifle = Environment.GetEnvironmentVariable("RETUBED_COOP_RIFLE") == "1";
        private GrabPoint[] grips;
        private bool alternateAim, alternateReleased;
        private Vector3 pivot, front;
        private Quaternion neutral;
        private bool steered, returnedAim, sampled;

        private void PrepareRifle()
        {
            var gun = item.GetComponent<SelfLoadingFirearm>();
            grips = SharedItems.Foregrips(item.gameObject,gun.mainGrip);
            if (grips == null || grips.Length < 2 || grips[0].name != "_HandguardGrab" || grips[1].name != "_MagwellGrab")
                throw new InvalidOperationException("Expected M4A1 handguard and magwell grips.");
            var chamber = gun.GetBarrel(0).chamber;
            var ammo = new CombatItems().TrialItem("extref://footlong.base/Round_556x45mm_FMJ_M855");
            if (!chamber.Loaded()) chamber.LoadRound(new RoundData(ammo),true);
            gun.SetHammerCocked(true);
            gun.SetSafetyEngaged(false);
        }

        private PoseFrame ReachRifle(SharedItems shared, PoseFrame frame, ItemState s, TrackedPose head,
            TrackedPose hand, long elapsed)
        {
            bool alternate = elapsed >= 3150;
            bool brace = (elapsed >= 1000 && elapsed < 2600) || (alternate && elapsed < 4750);
            if (!brace) sampled = false;
            var off = frame.LeftHand;
            if (brace)
            {
                if (!sampled)
                {
                    shared.TrialRifle(s.Id,alternate ? 1 : 0,out pivot,out front);
                    sampled = true;
                }
                var angle = (alternate ? -35f : 25f)*Mathf.Clamp01((elapsed-(alternate ? 3450 : 1300))/400f);
                var axis = (front-pivot).normalized;
                var normal = Vector3.Cross(axis, Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up);
                var point = pivot + Quaternion.AngleAxis(angle,normal)*(front-pivot);
                off = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
            }
            var pose = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,off,hand);
            var request = shared.Request(pose,brace,elapsed < 5500,0,
                elapsed >= 2100 && elapsed < 2400 ? (byte)255 : (byte)0);
            if (brace && (request.Foregrip != (alternate ? 2 : 1) || request.LeftGrip.Id != s.Id || request.LeftSqueeze))
                throw new InvalidOperationException("Offhand missed rifle.");
            return request;
        }

        private void CheckRifle(SharedItems shared, ItemState s, bool guest, long elapsed, PoseSession session,
            Dictionary<ulong,PlayerView> avatars)
        {
            var facing = new Quaternion(s.Pose.Qx,s.Pose.Qy,s.Pose.Qz,s.Pose.Qw);
            if (elapsed < 1200) { neutral = facing; return; }
            float turn = Quaternion.Angle(neutral,facing);
            bool alternate = elapsed >= 3150;
            float goal = alternate ? 35 : 25;
            var fore = guest ? null : grips[alternate ? 1 : 0];
            if (!(alternate ? alternateAim : steered) && s.Shots == 1 && Mathf.Abs(turn-goal) < 2)
            {
                bool matched = false;
                if (guest) matched = shared.GripMatchesHost(s.Id);
                else if (avatars.TryGetValue(s.Owner,out var avatar) &&
                    session.Looks.TryGetValue(s.Owner,out var look) && Matches(fore,look,0,false) &&
                    avatar.TrialWrist(0,fore) && avatar.TrialFingers(0,look) &&
                    avatar.TrialWrist(1,item.GetComponent<SelfLoadingFirearm>().mainGrip))
                {
                    matched = true;
                    avatar.CaptureGrip(item.transform,alternate ? "magwell.png" : "rifle.png");
                }
                if (matched)
                {
                    if (alternate) alternateAim = true; else steered = true;
                    Debug.Log($"[CoopTrial] Rifle steered {turn} degrees");
                }
            }
            if (turn < 2 && (!guest || shared.GripMatchesHost(s.Id)))
            {
                if (steered && elapsed > 2600 && !alternate) returnedAim = true;
                if (alternateAim && elapsed > 4750) alternateReleased = true;
            }
        }
    }
}
