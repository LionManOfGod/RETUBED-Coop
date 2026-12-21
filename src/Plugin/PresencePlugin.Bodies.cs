using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private readonly Dictionary<ulong,FallenBody> fallen = new();
        private ulong helping;
        private Side helpingHand;

        private void SimulateBody(ulong id, Squad.Member member, long now)
        {
            if (member.Phase == Life.Standing || !member.Pose.Head.IsValid)
            {
                fallen.Remove(id);
                member.Body = null;
                return;
            }
            if (!fallen.TryGetValue(id, out var body))
            {
                // Let the victim publish a grounded pose after a lethal fall.
                if (member.Phase == Life.Down && (member.Deadline == 0 || member.Deadline - now > Squad.BleedMs - 200)) return;
                body = new FallenBody(member.Pose.Head, player.CharacterController.Motor.StableGroundLayers);
                fallen.Add(id, body);
            }
            body.Update();
            member.Body = body.Links;
            if (now < body.NextSend) return;
            session.PublishBody(id,body.Links);
            body.NextSend = now + 50;
        }

        private TrackedPose[] BodyFor(ulong id)
        {
            if (!guest)
                return fallen.TryGetValue(id, out var body) ? body.Links : null;
            return session.Bodies.TryGetValue(id, out var remote) ? remote.Links : null;
        }

        private bool CanRescue(ulong id) => guest
            ? session.HealthStates.TryGetValue(id,out var healthState) && healthState.Phase == Life.Down
            : targets.TryGetValue(id,out var target) && target.Member.Phase == Life.Down;

        private void SelectRescue(PoseFrame pose, bool left, bool right)
        {
            if (helping != 0 && CanRescue(helping) && BodyFor(helping) is TrackedPose[] held &&
                (helpingHand == Side.Left ? left : right))
            {
                var wrist = helpingHand == Side.Left ? pose.LeftHand : pose.RightHand;
                foreach (var point in held)
                    if (ItemLease.DistanceSquared(wrist, point) <= .25f*.25f) return;
            }
            float best = .25f*.25f;
            ulong selected = 0;
            Side hand = Side.None;
            foreach (var id in avatars.Keys)
            {
                if (!CanRescue(id) || BodyFor(id) is not TrackedPose[] links) continue;
                foreach (var point in links)
                {
                    void Check(bool gripping, TrackedPose wrist, Side side)
                    {
                        if (!gripping) return;
                        float distance = ItemLease.DistanceSquared(wrist,point);
                        if (distance > best) return;
                        best = distance;
                        selected = id;
                        hand = side;
                    }
                    Check(left,pose.LeftHand,Side.Left);
                    Check(right,pose.RightHand,Side.Right);
                }
            }
            helping = selected;
            helpingHand = hand;
        }
    }
}
