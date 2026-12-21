using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal TrackedPose MuzzleContact(uint id)
        {
            var part = views[id].Mounted.Single();
            if (!part.Fore) throw new InvalidOperationException("Suppressor missing grip");
            var p = MountedAnchor(part);
            return new TrackedPose(p.x,p.y,p.z,0,0,0,1);
        }

        internal TrackedPose TrialInstall(uint id, TrackedPose gun, TrackedPose mount)
        {
            var view = views[id];
            if (!GripOffset(view.Asset.Object.transform,view.Handle,Side.Left,
                Reference(new Grip(id,view.State.Epoch),player.LeftInteractionHand),out var offset,out var rotation))
                throw new InvalidOperationException("Missing loose grip calibration");
            var q = Rotation(gun)*Rotation(mount)*Quaternion.Inverse(rotation);
            var p = Position(gun)+Rotation(gun)*Position(mount)-q*offset;
            return new TrackedPose(p.x,p.y,p.z,q.x,q.y,q.z,q.w);
        }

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
        private bool detached, heldPart, droppedPart, recoveredPart;
        private uint partId;
        private TrackedPose savedMount;
        private bool installed, usedAgain;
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
            bool reuse = elapsed >= 11500 && elapsed < 13000;
            bool brace = reuse || (elapsed >= 1000 && elapsed < 2600) || (alternate && elapsed < 4750) || (mounted && elapsed < 8250);
            if (!brace) sampled = false;
            var off = frame.LeftHand;
            if (brace)
            {
                if (!sampled)
                {
                    shared.TrialRifle(s.Id,mounted ? 2 : alternate ? 1 : 0,out pivot,out front);
                    sampled = true;
                }
                float target = reuse ? -30f : mounted ? 40f : alternate ? -35f : 25f;
                int start = reuse ? 11800 : mounted ? 5600 : alternate ? 3450 : 1300;
                var angle = target*Mathf.Clamp01((elapsed-start)/400f);
                var axis = (front-pivot).normalized;
                var normal = Vector3.Cross(axis, Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up);
                var point = pivot + Quaternion.AngleAxis(angle,normal)*(front-pivot);
                if (mounted && elapsed > 7100 && !reuse)
                    point += Vector3.left * Mathf.Min(.32f,(elapsed-7100)*.00055f);
                off = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
            }
            if (s.PartCount == 1 && !detached) savedMount = s.Parts[0].Pose;
            bool pickup = elapsed >= 8800 && elapsed < 11100 && droppedPart;
            if (pickup)
            {
                var loose = shared.States().FirstOrDefault(p => p.Id == partId);
                if (loose.Id == 0) off = hand;
                else if (loose.Owner == 0) off = loose.Pose;
                else if (elapsed >= 9650) off = shared.TrialInstall(partId,s.Pose,savedMount);
                else off = new TrackedPose(hand.X-.4f,hand.Y,hand.Z,0,0,0,1);
            }
            var pose = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,off,hand);
            var request = shared.Request(pose,brace || pickup,elapsed < 13600,
                (elapsed >= 6200 && elapsed < 7350) || (elapsed >= 10300 && elapsed < 10900) ? (byte)255 : (byte)0,
                elapsed >= 2100 && elapsed < 2400 ? (byte)255 : (byte)0);
            if (mounted && verticalAim && (s.PartCount == 0 || request.LeftGrip.Id != s.Id))
            {
                if (request.Foregrip != 0 || request.LeftGrip.Id == s.Id || request.LeftSqueeze)
                    throw new InvalidOperationException("Detached grip still active.");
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
            bool reuse = elapsed >= 11500;
            float goal = reuse ? 30 : mounted ? 40 : alternate ? 35 : 25;
            var fore = guest ? null : mounted ? vertical : grips[alternate ? 1 : 0];
            if (!(reuse ? usedAgain : mounted ? verticalAim : alternate ? alternateAim : steered) && s.Shots == 1 && Mathf.Abs(turn-goal) < 2)
            {
                bool matched = false;
                if (guest) matched = shared.GripMatchesHost(s.Id);
                else if (avatars.TryGetValue(s.Owner,out var avatar) &&
                    session.Looks.TryGetValue(s.Owner,out var look) && Matches(fore,look,0,false) &&
                    avatar.TrialWrist(0,fore) && avatar.TrialFingers(0,look) &&
                    avatar.TrialWrist(1,item.GetComponent<SelfLoadingFirearm>().mainGrip))
                {
                    matched = true;
                    avatar.CaptureGrip(item.transform,reuse ? "reinstalled.png" : mounted ? "vertical.png" : alternate ? "magwell.png" : "rifle.png",verticalPart);
                }
                if (matched)
                {
                    if (reuse) usedAgain = true;
                    else if (mounted) verticalAim = true;
                    else if (alternate) alternateAim = true;
                    else steered = true;
                    Debug.Log($"[CoopTrial] Rifle steered {turn} degrees");
                }
            }
            if (verticalAim && s.PartCount == 0 && (guest ? !shared.HasAttachmentView(s.Id) : !verticalPart.Attached))
            {
                detached = true;
                var part = shared.States().FirstOrDefault(p => p.Id != 0 && p.Id != s.Id);
                if (part.Id != 0 && part.Owner == s.Owner && part.Hand == Side.Left && elapsed > 7700 &&
                    (guest ? shared.GripMatchesHost(part.Id) : shared.FindBody(part.Id) == verticalPart.GetComponent<Interactable>()))
                {
                    heldPart = true;
                    if (partId == 0) partId = part.Id;
                }
                if (heldPart && part.Id == partId && part.Owner == 0) droppedPart = true;
                if (droppedPart && part.Id == partId && part.Owner == s.Owner && part.Hand == Side.Left &&
                    (guest ? shared.GripMatchesHost(part.Id) : shared.FindBody(part.Id) == verticalPart.GetComponent<Interactable>()))
                    recoveredPart = true;
            }
            if (recoveredPart && s.PartCount == 1 && s.Parts[0].LooseId == partId && shared.Count == 1 &&
                (guest ? shared.HasAttachmentView(s.Id) : verticalPart.Attached && verticalPart.AttachedMount.name == "_HandguardRailBottom"))
                installed = true;
            if (turn < 2 && (!guest || shared.GripMatchesHost(s.Id)))
            {
                if (steered && elapsed > 2600 && !alternate && !mounted) returnedAim = true;
                if (alternateAim && elapsed > 4750 && !mounted) alternateReleased = true;
                if (verticalAim && detached && s.PartCount == 0 && elapsed < 8100 && !verticalReleased)
                {
                    verticalReleased = true;
                    Debug.Log("[CoopTrial] PASS detached foregrip cleared during squeeze");
                }
            }
        }
    }
}
