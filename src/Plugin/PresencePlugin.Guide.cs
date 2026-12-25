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
