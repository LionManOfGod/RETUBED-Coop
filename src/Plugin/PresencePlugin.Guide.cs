using System;
using System.IO;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private Guide guide;
        private HubManager guideHub;
        private float nextGuideLook;
        private bool guideBroken;

        // He is in every Hub, with and without a session, so that people can ask him first.
        private void UpdateGuide()
        {
            if (guideBroken) return;
            try
            {
                if (guide != null && !guideHub) CloseGuide();
                if (guide == null)
                {
                    if (Time.unscaledTime < nextGuideLook) return;
                    nextGuideLook = Time.unscaledTime + 1;
                    if (smoke || ownTrial != null && !GuideTrial) return;
                    var hub = FindFirstObjectByType<HubManager>();
                    var here = Singleton<Player>.I;
                    if (!hub || !hub.mainExtruder || !here || !Singleton<AIManager>.I || FLSceneManager.IsLoadingNewScene) return;
                    if (GuideTrial) RecordInTrial();
                    VoiceBank.Refresh();
                    guideHub = hub;
                    guide = new Guide(hub, here);
                }
                guide.Follows = session != null && guest;
                guide.Me = session != null ? session.LocalId : 0;
                guide.Publish = state => session?.PublishGuide(state);
                guide.Heads = GuideSees;
                guide.Ask = choice => session != null && session.AskGuide(choice);
                if (GuideTrial) WaveInTrial();
                GuideTouches();
                guide.Update(Singleton<Player>.I);
            }
            catch (Exception error)
            {
                // He must never end a session.
                guideBroken = true;
                Logger.LogError("[Guide] " + error);
                try { CloseGuide(); } catch (Exception again) { Logger.LogError("[Guide] " + again); }
            }
        }

        private System.Collections.Generic.IEnumerable<Vector3> GuideSees()
        {
            var here = Singleton<Player>.I;
            if (here && here.Head) yield return here.Head.position;
            if (session == null) yield break;
            foreach (var track in session.Tracks.Values)
                if (track.Initialized) yield return new Vector3(track.Latest.Head.X, track.Latest.Head.Y, track.Latest.Head.Z);
        }

        // Everybody's empty hands near him.
        private void GuideTouches()
        {
            guide.Grasps.Clear();
            var here = Singleton<Player>.I;
            var chest = guide.Middle;
            if (!here || !chest) return;
            if (appliedPhase == Life.Standing)
                for (int side = 0; side < 2; side++)
                {
                    var hand = side == 0 ? here.LeftInteractionHand : here.RightInteractionHand;
                    var gloves = hand && !hand.IsHoldingSomething && hand.animator ? hand.animator.WearingGloves : null;
                    var joints = gloves ? gloves.GetBones(side == 0 ? Footlong.Input.XRHand.Left : Footlong.Input.XRHand.Right) : null;
                    AddGrasp(session != null ? session.LocalId : 0, side, joints, hand && hand.GripInput, hand, chest);
                }
            if (session == null) return;
            foreach (var pair in viewsByPlayer)
            {
                if (session.Parked(pair.Key) || !session.Looks.TryGetValue(pair.Key, out var look) || !session.Tracks.TryGetValue(pair.Key, out var track) || !track.Initialized) continue;
                for (int side = 0; side < 2; side++)
                    if (pair.Value.EmptyHand(side, track.Latest, look, out var joints))
                        AddGrasp(pair.Key, side, joints, side == 0 ? track.Latest.LeftSqueeze : track.Latest.RightSqueeze, null, chest);
            }
        }

        private void AddGrasp(ulong who, int side, Transform[] joints, bool closed, InteractionHand own, Transform chest)
        {
            if (!Palm.Around(joints, out var palm) || (palm.Middle - chest.position).sqrMagnitude > 4) return;
            guide.Grasps.Add(new Guide.Grasp { Who = who, Side = side, Palm = palm, Wrist = new Pose(joints[1].position, joints[1].rotation), Closed = closed, Own = own });
        }

        private void CloseGuide()
        {
            var old = guide;
            guide = null;
            guideHub = null;
            old?.Dispose();
        }

        private void OnGuideShown(GuideState state) => guide?.Follow(state);
        private void OnGuideAsked(ulong who, byte choice) => guide?.Answer(who, (Guide.Choice)choice);
    }
}
