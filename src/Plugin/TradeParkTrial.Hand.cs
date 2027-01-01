using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal bool CheckHandProxy(uint id, uint epoch, bool waiting, long now)
        {
            if (!views.TryGetValue(id,out var view) || view.State.Owner != session.LocalId ||
                view.State.Hand != Side.Right || view.State.Epoch != epoch || !view.Handle ||
                !view.Root || !view.Root.gameObject.activeInHierarchy || view.State.Shots != 0 ||
                player.RightInteractionHand.IsHoldingSomething || player.LeftInteractionHand.IsHoldingSomething)
                throw new InvalidOperationException("Lost the original right-hand proxy.");
            if (waiting)
            {
                if (returnRight.Closed || returnRight.Candidate != view || returnRight.Expected.Id != id ||
                    returnRight.Expected.Epoch != epoch || view.Following || right.Id != 0 ||
                    requested.RightGrip.Id != 0 || requested.LeftGrip.Id != 0)
                    throw new InvalidOperationException("Missing pending grip or unsolicited proxy takeover.");
                return true;
            }
            return view.Following && now - view.Seen <= 150 &&
                requested.RightGrip.Id == id && requested.RightGrip.Epoch == epoch &&
                requested.RightGrip.Trigger == 0 && requested.RightReference.IsValid &&
                requested.LeftGrip.Id == 0 && HasMagazineView(id) && HasAttachmentView(id) && HasCartridge(id,true);
        }

        internal void CheckHandBody(Interactable item, ulong owner, uint epoch)
        {
            CheckTradeParkLease(item,owner,Side.Right,epoch);
            var body = bodies[item];
            if (body.Locked != item.Root || item.grabAllowed || item.Root.grabAllowed ||
                item.Root.IsBeingHeld || body.Control == null || body.Control.Pressure != 0 || body.Shots != 0)
                throw new InvalidOperationException("Returned grip lost exclusivity or applied a trigger.");
        }
    }

    public sealed partial class PresencePlugin
    {
        private bool handTrade, handFollowing;
        private uint purchaseEpoch;
        private int handSamples;

        private void PrepareHandTrade()
        {
            if (!guest || !ColdReturnTrial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_HAND") != "1") return;
            if (!FieldVendos.TrialProfile("Guest") || TradeExtract || session.StageNumber != 0 ||
                !(TradePark || RejoinTrial == "read" && campaign.Rejoining?.Player == session.LocalId &&
                    session.RejoinLayoutVerified && !CampaignStorage.TradeParkEnabled))
                throw new InvalidOperationException("Invalid shared hand restart fixture.");
            handTrade = true;
        }

        // Only the disposable controller driver supplies a staged grip signal.
        // Use the real same-side selection, request and calibration path.
        private PoseFrame HandTradePose(PoseFrame frame,long now)
        {
            if (purchaseDeadline == 0) purchaseDeadline = now + (TradePark ? 14000 : 5000);
            if (now >= purchaseDeadline && !purchaseStored && !handFollowing)
                throw new TimeoutException("No matching shared hand grip.");
            if (frame.LeftGun.Item != 0 || frame.RightGun.Item != 0)
                throw new InvalidOperationException("A private gun occupies a trial hand.");
            var mounted = appearance.Mounts(frame);
            var h = frame.Head;
            // The desktop head can start near the floor and return above standing height.
            // Keep the scripted controller at chest level in this Upper Reach fixture.
            var height = Mathf.Clamp(1.25f,h.Y-1.32f,h.Y+.75f);
            var hand = new TrackedPose(h.X+.3f,height,h.Z+.3f,0,0,0,1);
            var reach = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,h,frame.LeftHand,hand,
                leftSlot:mounted.LeftSlot,rightSlot:mounted.RightSlot,pockets:mounted.Pockets);
            if (!TradePark && handFollowing && now - purchaseAt >= 700)
                return shared.RequestLive(reach,false,false,0,0,true,Side.None,now);
            ItemState gun = default;
            foreach (var state in shared.States())
            {
                if (state.Owner != session.LocalId || state.Hand != Side.Right) continue;
                if (gun.Id != 0) throw new InvalidOperationException("Two grants for one hand.");
                gun = state;
            }
            if (gun.Id == 0)
            {
                if (purchaseId != 0) throw new InvalidOperationException("Lost the shared right-hand lease.");
                return shared.RequestLive(reach,false,false,0,0,true,Side.None,now);
            }
            if (!HandoffTrial.Equipped(gun) || gun.Shots != 0 ||
                items[gun.Content].RefId.ToString() != "extref://footlong.base/M1911A1")
                throw new InvalidOperationException("Wrong shared hand pistol or loadout.");
            if (purchaseId == 0)
            {
                purchaseId = gun.Id;
                purchaseEpoch = gun.Epoch;
                purchaseAt = now;
            }
            if (purchaseId != gun.Id || purchaseEpoch != gun.Epoch)
                throw new InvalidOperationException("Changed shared hand identity.");
            // L6 holds the grip while tracking resumes. Sample the pending
            // proxy twice first to prove an open hand cannot take control.
            bool pressing = TradePark || (handSamples >= 2 && now - purchaseAt >= 75);
            var pose = shared.RequestLive(reach,false,pressing,0,0,true,Side.None,now);
            if (!pressing)
            {
                shared.CheckHandProxy(purchaseId,purchaseEpoch,true,now);
                if (++handSamples == 2)
                    Debug.Log($"[HandReturn] PASS waiting id={purchaseId} epoch={purchaseEpoch} hand=Right");
                return pose;
            }
            if (pose.RightGrip.Id != gun.Id || pose.RightGrip.Epoch != gun.Epoch ||
                pose.RightGrip.Trigger != 0 || pose.LeftGrip.Id != 0 || !pose.RightReference.IsValid)
                throw new InvalidOperationException("Failed to select the original hand grip.");
            if (TradePark && !purchaseStored)
            {
                purchaseStored = true;
                Debug.Log($"[HandReturn] PASS writer id={purchaseId} epoch={purchaseEpoch} hand=Right");
            }
            else if (!TradePark && !handFollowing && handSamples >= 2 &&
                shared.CheckHandProxy(purchaseId,purchaseEpoch,false,now))
            {
                handFollowing = true;
                Debug.Log($"[HandReturn] PASS following id={purchaseId} epoch={purchaseEpoch} hand=Right");
            }
            return pose;
        }
    }

    internal sealed partial class TradeParkTrial
    {
        private bool handTrial, heldBeforeLoss;
        private int emptyPoses, openPoses;

        private void CheckReturnedHand(PoseSession session, SharedItems shared, Interactable body, long now)
        {
            if (body != restoredBody || !ReferenceEquals(shared,restoredScene))
                throw new InvalidOperationException("Shared hand body was replaced.");
            if (freshPoses >= 8 && session.Tracks.TryGetValue(owner,out var current) &&
                current.Latest.RightGrip.Id == 0 && current.Latest.LeftGrip.Id == 0 &&
                (current.Latest.Movement & PoseFrame.MovementSample) != 0)
            {
                shared.CheckTradeParkLease(body,0,Side.None,epoch + 1);
                if (unchecked((int)(current.Latest.Sequence - lastSequence)) <= 0) return;
                lastSequence = current.Latest.Sequence;
                if (++openPoses < 4) return;
                epoch++;
                Debug.Log($"[GripDeadline] PASS released once id={id} epoch={epoch}");
                Verified = true;
                return;
            }
            shared.CheckHandBody(body,owner,epoch);
            if (!lastPose.HasValue)
            {
                if (!session.Parked(owner))
                {
                    if (!heldBeforeLoss && shared.CurrentHolder(body,now) == owner)
                    {
                        Check(shared,"held",id,Side.Right,epoch);
                        heldBeforeLoss = true;
                    }
                    return;
                }
                if (!heldBeforeLoss || !session.HoldEquipment(owner,now))
                    throw new InvalidOperationException("No controlled hand before disconnect.");
                Check(shared,"parked",id,Side.Right,epoch);
                lastPose = session.ParkedTrialTime(owner);
                return;
            }
            if (session.Parked(owner)) return;
            if (!session.Tracks.TryGetValue(owner,out var track))
                throw new InvalidOperationException("Missing returning owner.");
            if (!resumedAt.HasValue)
            {
                long gap = track.ReceivedAt - lastPose.Value;
                if (gap < RemoteTrack.TimeoutMs || gap >= PoseSession.EquipmentGraceMs || session.RouteChanges != 1)
                    throw new InvalidOperationException("Expected a fresh authenticated early return.");
                resumedAt = track.ReceivedAt;
                lastSequence = track.Latest.Sequence;
                return;
            }
            var frame = track.Latest;
            if (unchecked((int)(frame.Sequence - lastSequence)) <= 0) return;
            lastSequence = frame.Sequence;
            if ((frame.Movement & PoseFrame.MovementSample) == 0) return;
            if (frame.LeftGrip.Id != 0 || frame.LeftGun.Item != 0 || frame.RightGun.Item != 0 ||
                frame.RightGrip.Trigger != 0 || now-track.ReceivedAt > 150)
                throw new InvalidOperationException("Unexpected competing hand or stale return.");
            if (frame.RightGrip.Id == 0)
            {
                if (freshPoses != 0 || shared.CurrentHolder(body,now) != 0)
                    throw new InvalidOperationException("An empty returning hand controlled a gun.");
                if (++emptyPoses == 2)
                    Debug.Log($"[HandReturn] PASS waiting id={id} epoch={epoch} hand=Right");
                return;
            }
            if (emptyPoses < 2 || frame.RightGrip.Id != id || frame.RightGrip.Epoch != epoch ||
                !frame.RightReference.IsValid || shared.CurrentHolder(body,now) != owner)
                throw new InvalidOperationException("Unexpected right-hand rebind.");
            if (freshPoses == 0)
            {
                // Route authentication precedes the signed restart and its accepted pose.
                if (track.AcceptedRestartAt < session.LastRouteChangeAt || track.AcceptedRestartAt > resumedAt.Value)
                    throw new InvalidOperationException("Missing signed restart pose.");
                long elapsed = now - track.AcceptedRestartAt;
                Debug.Log($"[GripTiming] route={now-session.LastRouteChangeAt} signed={elapsed}");
                if (elapsed < 0 || elapsed > 750) throw new TimeoutException($"Right grip took {elapsed} ms.");
                Debug.Log($"[GripDeadline] PASS signed return id={id} ms={elapsed}");
            }
            if (++freshPoses != 8) return;
            Debug.Log($"[HandReturn] PASS rebound id={id} epoch={epoch} hand=Right");
            Check(shared,"returned",id,Side.Right,epoch);
        }
    }
}
