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
            if (view.Fore == null || (index < 2 && view.Fore.Length <= index)) throw new InvalidOperationException("Missing rifle foregrip.");
            var root = view.Asset.Object.transform;
            pivot = view.Root.TransformPoint(root.InverseTransformPoint(view.Handle.transform.position));
            if (index == 2)
            {
                if (view.Mounted.Count != 1 || !view.Mounted[0].Fore) throw new InvalidOperationException("Guest missing mounted grip");
                front = MountedAnchor(view.Mounted[0]);
                return;
            }
            front = view.Root.TransformPoint(root.InverseTransformPoint(view.Fore[index].transform.position));
        }
    }

    internal sealed partial class HandoffTrial
    {
        private readonly bool rifle = Environment.GetEnvironmentVariable("RETUBED_COOP_RIFLE") == "1";
        private GrabPoint[] grips;
        private GrabPoint vertical;
        private Attachment verticalPart;
        private bool detached;
        private bool verticalAim, verticalReleased;
        private bool alternateAim, alternateReleased;
        private Vector3 pivot, front;
        private Quaternion neutral;
        private bool steered, returnedAim, sampled;

        private void PrepareRifle()
        {
            var gun = item.GetComponent<SelfLoadingFirearm>();
            var def = new CombatItems().TrialItem("extref://footlong.base/Foregrip_KVertForegrip");
            var part = verticalPart = Items.SpawnItem(def,item.transform.position,item.transform.rotation).GetComponent<Attachment>();
            var rail = Array.Find(gun.GetComponentsInChildren<AttachmentMount>(),m => m.name == "_HandguardRailBottom");
            if (!rail || !part.DirectAttach(rail,0,0,0,false,0)) throw new InvalidOperationException("Failed bottom rail attachment");
            vertical = SharedItems.MountedGrip(part.gameObject);
            if (!vertical) throw new InvalidOperationException("Missing vertical grip point");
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
            bool mounted = elapsed >= 5300;
            bool alternate = elapsed >= 3150 && !mounted;
            bool brace = (elapsed >= 1000 && elapsed < 2600) || (alternate && elapsed < 4750) || (mounted && elapsed < 7500);
            if (!brace) sampled = false;
            var off = frame.LeftHand;
            if (brace)
            {
                if (!sampled)
                {
                    shared.TrialRifle(s.Id,mounted ? 2 : alternate ? 1 : 0,out pivot,out front);
                    sampled = true;
                }
                var angle = (mounted ? 40f : alternate ? -35f : 25f)*Mathf.Clamp01((elapsed-(mounted ? 5600 : alternate ? 3450 : 1300))/400f);
                var axis = (front-pivot).normalized;
                var normal = Vector3.Cross(axis, Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up);
                var point = pivot + Quaternion.AngleAxis(angle,normal)*(front-pivot);
                off = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
            }
            var pose = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,off,hand);
            var request = shared.Request(pose,brace,elapsed < 8100,0,
                elapsed >= 2100 && elapsed < 2400 ? (byte)255 : (byte)0);
            if (mounted && s.PartCount == 0 && verticalAim)
            {
                if (request.Foregrip != 0 || request.LeftGrip.Id != 0 || request.LeftSqueeze || shared.HasAttachmentView(s.Id))
                    throw new InvalidOperationException("Detached grip still active.");
                detached = true;
            }
            else if (brace && (request.Foregrip != (mounted ? 128 : alternate ? 2 : 1) || request.LeftGrip.Id != s.Id || request.LeftSqueeze))
                throw new InvalidOperationException("Offhand missed rifle.");
            return request;
        }

        private void CheckRifle(SharedItems shared, ItemState s, bool guest, long elapsed, PoseSession session,
            Dictionary<ulong,PlayerView> avatars)
        {
            var facing = new Quaternion(s.Pose.Qx,s.Pose.Qy,s.Pose.Qz,s.Pose.Qw);
            if (elapsed < 1200) { neutral = facing; return; }
            float turn = Quaternion.Angle(neutral,facing);
            bool mounted = elapsed >= 5300;
            bool alternate = elapsed >= 3150 && !mounted;
            float goal = mounted ? 40 : alternate ? 35 : 25;
            var fore = guest ? null : mounted ? vertical : grips[alternate ? 1 : 0];
            if (!(mounted ? verticalAim : alternate ? alternateAim : steered) && s.Shots == 1 && Mathf.Abs(turn-goal) < 2)
            {
                bool matched = false;
                if (guest) matched = shared.GripMatchesHost(s.Id);
                else if (avatars.TryGetValue(s.Owner,out var avatar) &&
                    session.Looks.TryGetValue(s.Owner,out var look) && Matches(fore,look,0,false) &&
                    avatar.TrialWrist(0,fore) && avatar.TrialFingers(0,look) &&
                    avatar.TrialWrist(1,item.GetComponent<SelfLoadingFirearm>().mainGrip))
                {
                    matched = true;
                    avatar.CaptureGrip(item.transform,mounted ? "vertical.png" : alternate ? "magwell.png" : "rifle.png",verticalPart);
                }
                if (matched)
                {
                    if (mounted) verticalAim = true; else if (alternate) alternateAim = true; else steered = true;
                    Debug.Log($"[CoopTrial] Rifle steered {turn} degrees");
                }
            }
            if (!guest && verticalAim && !detached && elapsed >= 6500)
            {
                if (!verticalPart.Detach(false)) throw new InvalidOperationException("Grip failed to detach.");
                detached = true;
            }
            if (turn < 2 && (!guest || shared.GripMatchesHost(s.Id)))
            {
                if (steered && elapsed > 2600 && !alternate && !mounted) returnedAim = true;
                if (alternateAim && elapsed > 4750 && !mounted) alternateReleased = true;
                if (verticalAim && detached && s.PartCount == 0 && elapsed < 7400 && !verticalReleased)
                {
                    verticalReleased = true;
                    Debug.Log("[CoopTrial] PASS detached foregrip cleared during squeeze");
                }
            }
        }
    }
}
