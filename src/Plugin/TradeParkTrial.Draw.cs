using System;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class TradeParkTrial
    {
        internal uint PurchasedId => id;
        private bool buyerDrew, buyerReleased;

        // Called after the ordinary return proof, before anyone can extract the purchase.
        internal bool CheckDraw(PoseSession session, SharedItems shared, long now)
        {
            if (buyerReleased) return true;
            if (!Verified || late || !Holstered || !ReferenceEquals(shared,restoredScene) ||
                !restoredBody || shared.FindBody(id) != restoredBody)
                throw new InvalidOperationException("Expected the returned buyer's original belt pistol.");
            ItemState gun = default;
            foreach (var state in shared.States())
                if (state.Id == id) { gun = state; break; }
            if (gun.Content != content || gun.Shots != 0 || !HandoffTrial.Equipped(gun))
                throw new InvalidOperationException("Returned purchase lost its original loaded assembly.");
            if (!buyerDrew && gun.Owner == owner && gun.Hand == Side.FirstPocket && gun.Epoch == epoch)
                return false;
            if (gun.Owner == owner && gun.Hand == Side.Right && gun.Epoch == epoch)
            {
                if (buyerDrew) return false;
                if (!session.Tracks.TryGetValue(owner,out var track) ||
                    shared.CurrentHolder(restoredBody,now) != owner) return false;
                var frame = track.Latest;
                if (frame.RightGrip.Id != id || frame.RightGrip.Epoch != epoch ||
                    frame.RightGrip.Trigger != 0 || frame.RightGun.Item != 0 || frame.LeftGrip.Id != 0)
                    throw new InvalidOperationException("Unexpected grip on the returned buyer's pistol.");
            }
            else if (!buyerDrew || gun.Owner != 0 || gun.Hand != Side.None || gun.Epoch != epoch + 1 ||
                shared.CurrentHolder(restoredBody,now) != 0 || restoredBody.Root.IsBeingHeld ||
                !restoredBody.Root.grabAllowed || restoredBody.Rigidbody.isKinematic)
                throw new InvalidOperationException($"Buyer draw lost lease id={id} hand={gun.Hand} epoch={gun.Epoch}");

            var native = shared.TradeParkAssembly(seed,out var actual);
            if (native == null || actual.Id != id || Fingerprint(content,native) != fingerprint)
                throw new InvalidOperationException("Buyer draw changed the traded assembly.");
            string stage = buyerDrew ? "released" : "drawn";
            Debug.Log($"[BuyerDraw] PASS {stage} owner={gun.Owner} seed={seed} id={id} epoch={gun.Epoch} fingerprint={fingerprint}");
            if (buyerDrew) buyerReleased = true;
            else buyerDrew = true;
            return buyerReleased;
        }
    }

    public sealed partial class PresencePlugin
    {
        internal uint ReleasedPurchase { get; private set; }
        private uint drawId, drawEpoch;
        private long? drawnAt, freePocketAt;
        private bool releaseRequested;

        // Only the reader drives this pose. Never spawn or move the private pistol
        // restored to the other holster, even when its catalog and rounds match.
        private PoseFrame DrawPurchase(PoseFrame frame, long now)
        {
            var mounted = appearance.Mounts(frame);
            if (ReleasedPurchase != 0 || rejoinedAt == 0)
                return mounted;
            if (now - rejoinedAt > 6000)
                throw new TimeoutException($"Buyer did not draw and release the native pocket pistol id={drawId}");
            if (frame.RightGun.Item != 0 || frame.LeftGun.Item != 0)
                throw new InvalidOperationException("Private firearm in the buyer draw fixture.");
            ItemState gun = default;
            foreach (var state in shared.States())
            {
                if (drawId != 0 ? state.Id != drawId :
                    state.Owner != session.LocalId || state.Hand != Side.FirstPocket) continue;
                if (gun.Id != 0) throw new InvalidOperationException("Multiple shared items in the buyer pocket.");
                gun = state;
            }
            if (gun.Id == 0)
            {
                if (drawId != 0) throw new InvalidOperationException("Buyer lost the returned pistol view.");
                return mounted;
            }
            if (!HandoffTrial.Equipped(gun) || gun.Shots != 0 ||
                items[gun.Content].RefId.ToString() != "extref://footlong.base/M1911A1")
                throw new InvalidOperationException("Unexpected buyer pistol or ammunition.");
            if (drawId == 0)
            {
                byte capacity = mounted.Slot(Side.FirstPocket).Capacity;
                if (capacity == 0 || capacity == Holster.Occupied)
                {
                    freePocketAt = null;
                    return mounted;
                }
                // Give the host eight real mounted poses after this slot becomes available.
                freePocketAt ??= now;
                if (now - freePocketAt.Value < 900) return mounted;
                drawId = gun.Id;
                drawEpoch = gun.Epoch;
                Debug.Log($"[BuyerDraw] PASS pocket id={drawId} epoch={drawEpoch}");
            }
            if (releaseRequested && gun.Owner == 0 && gun.Hand == Side.None && gun.Epoch == drawEpoch + 1)
            {
                ReleasedPurchase = gun.Id;
                Debug.Log($"[BuyerDraw] PASS released id={gun.Id} epoch={gun.Epoch}");
                return shared.Request(mounted,false,false);
            }
            if (gun.Owner != session.LocalId || gun.Epoch != drawEpoch ||
                (gun.Hand != Side.Right && (drawnAt.HasValue || gun.Hand != Side.FirstPocket)))
                throw new InvalidOperationException($"Buyer lost stored pistol id={gun.Id} hand={gun.Hand} epoch={gun.Epoch}");
            if (gun.Hand == Side.Right && !drawnAt.HasValue)
            {
                drawnAt = now;
                Debug.Log($"[BuyerDraw] PASS drawn id={drawId} epoch={drawEpoch}");
            }

            // Approach the exact native anchor and wait for the host to grant the
            // hand before moving clear. Settle at the exit point to avoid a throw.
            var pocket = mounted.Hip(Side.FirstPocket);
            long elapsed = drawnAt.HasValue ? now - drawnAt.Value : 0;
            float t = Mathf.Clamp01(elapsed / 350f);
            var h = mounted.Head;
            var hand = new TrackedPose(Mathf.Lerp(pocket.X,h.X+.3f,t),
                Mathf.Lerp(pocket.Y,h.Y-.35f,t),Mathf.Lerp(pocket.Z,h.Z+.3f,t),0,0,0,1);
            if (elapsed >= 600)
            {
                for (Side slot = Side.LeftHip; slot <= Side.LastPocket; slot++)
                    if ((slot <= Side.RightHip || mounted.Slot(slot).Capacity != 0) &&
                        ItemLease.DistanceSquared(hand,mounted.Hip(slot)) <= .14f*.14f)
                        throw new InvalidOperationException("Buyer release point overlaps a pocket.");
                releaseRequested = true;
            }
            var reach = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,h,frame.LeftHand,hand,
                leftSlot:mounted.LeftSlot,rightSlot:mounted.RightSlot,pockets:mounted.Pockets);
            var request = shared.Request(reach,false,!releaseRequested);
            if (!releaseRequested && (request.RightGrip.Id != drawId || request.RightGrip.Epoch != drawEpoch))
                throw new InvalidOperationException("Buyer did not select the original shared pistol.");
            return request;
        }
    }
}
