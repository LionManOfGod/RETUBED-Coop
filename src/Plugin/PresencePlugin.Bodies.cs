using System.Collections.Generic;
using Footlong;
using HarmonyLib;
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

        // This player's own body, as the others see it, for as long as they are down.
        private PlayerView ownBody;
        private Transform[] ownMarkers;
        internal bool SeesOwnBody => ownBody != null;

        private void ShowOwnBody()
        {
            var links = appliedPhase == Life.Standing || appearance == null || items == null ? null : BodyFor(session.LocalId);
            if (links == null) { HideOwnBody(); return; }
            bool repaint = false;
            if (ownBody == null)
            {
                ownMarkers = new[] { Marker("own head", .2f), Marker("own left", .09f), Marker("own right", .09f) };
                foreach (var marker in ownMarkers)
                    foreach (var part in marker.GetComponentsInChildren<Renderer>()) part.enabled = false;
                ownBody = new PlayerView(items, ownMarkers);
                repaint = true;
                Logger.LogInfo("Showing this player's own body.");
            }
            var head = links[3];
            Move(ownMarkers[0], head, 1);
            ownBody.Update(appearance.Look, 1, null, links);
            if (repaint) Repaint(session.LocalId, ownBody);
        }

        private void HideOwnBody()
        {
            ownBody?.Dispose();
            ownBody = null;
            if (ownMarkers != null) foreach (var marker in ownMarkers) if (marker) Destroy(marker.gameObject);
            ownMarkers = null;
        }

        // Players stop at each other. Each game holds back only its own player, so
        // two people who walk together share the push and neither is thrown around.
        private void Bump(ref Vector3 velocity)
        {
            if (session == null || !player || !player.Head || appliedPhase != Life.Standing) { thrown = Vector3.zero; return; }
            velocity += TakeKnock();
            var before = velocity;
            var own = player.Head.position;
            foreach (var entry in session.Tracks)
            {
                if (session.Parked(entry.Key) || clock.ElapsedMilliseconds - entry.Value.ReceivedAt > 500 || BodyFor(entry.Key) != null) continue;
                var head = entry.Value.Latest.Head;
                velocity = Separate(velocity, own - new Vector3(head.X, head.Y, head.Z));
            }
            Moved((velocity - before).magnitude);
        }

        internal const float Shoulder = .5f;
        internal static Vector3 Separate(Vector3 velocity, Vector3 apart)
        {
            // One stands on a floor above or on the other's head.
            if (Mathf.Abs(apart.y) > 1.5f) return velocity;
            apart.y = 0;
            float distance = apart.magnitude;
            if (distance >= Shoulder || distance < .001f) return velocity;
            var away = apart / distance;
            float wanted = Mathf.Min(2, (Shoulder - distance) * 6), current = Vector3.Dot(velocity, away);
            return current >= wanted ? velocity : velocity + away * (wanted - current);
        }

        private Harmony bumping;
        private static PresencePlugin walker;
        private static void AfterVelocity(RaycastCharacterController __instance, ref Vector3 currentVelocity)
        {
            if (walker && walker.player && __instance == walker.player.CharacterController) walker.Bump(ref currentVelocity);
        }

        private void PatchBump()
        {
            walker = this;
            bumping = new Harmony("lionmanofgod.coop.bump");
            bumping.Patch(AccessTools.Method(typeof(RaycastCharacterController), nameof(RaycastCharacterController.UpdateVelocity)),
                postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(AfterVelocity)));
            PatchBlows();
            PatchTouch();
            HostUpgrades.Patch(bumping);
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
                if (Squad.Reach(wrist, held) <= Squad.Hold - .05f) return;
            }
            float best = Squad.Grab;
            ulong selected = 0;
            Side hand = Side.None;
            foreach (var id in avatars.Keys)
            {
                if (!CanRescue(id) || BodyFor(id) is not TrackedPose[] links) continue;
                void Check(bool gripping, TrackedPose wrist, Side side)
                {
                    if (!gripping) return;
                    float distance = Squad.Reach(wrist,links);
                    if (distance > best) return;
                    best = distance;
                    selected = id;
                    hand = side;
                }
                Check(left,pose.LeftHand,Side.Left);
                Check(right,pose.RightHand,Side.Right);
            }
            helping = selected;
            helpingHand = hand;
        }
    }
}
