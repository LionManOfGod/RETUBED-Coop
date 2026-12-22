using System;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private bool TradePark => TradeTrial && RejoinTrial == "write" && CampaignStorage.TradeParkEnabled;
        private readonly TradeParkTrial tradePark = new TradeParkTrial();
        private uint purchaseId;
        private long purchaseAt, purchaseDeadline;
        private bool purchaseStored;

        private PoseFrame HolsterPurchase(PoseFrame frame, long now)
        {
            // Wait for the restored right-hand lease before releasing the grip.
            // Target an actual belt pocket. The private pistol occupies the right holster.
            if (purchaseDeadline == 0) purchaseDeadline = now + 14000;
            var gun = shared.States().SingleOrDefault(s => s.Owner == session.LocalId && HandoffTrial.Equipped(s));
            if (now >= purchaseDeadline && !purchaseStored)
                throw new InvalidOperationException($"Trade holster timed out, id={gun.Id} hand={gun.Hand}.");
            if (purchaseId != 0 && gun.Id != purchaseId)
                throw new InvalidOperationException("Lost the traded pistol in the facility.");
            if (gun.Id != 0 && purchaseId == 0)
            {
                if (gun.Hand != Side.Right) throw new InvalidOperationException("Expected a right-hand withdrawal.");
                purchaseId = gun.Id;
                purchaseAt = now;
            }
            var mounted = appearance.Mounts(frame);
            if (gun.Hand == Side.FirstPocket)
            {
                if (!purchaseStored)
                    Logger.LogInfo($"[TradePark] PASS holstered shared pistol id={gun.Id} epoch={gun.Epoch}");
                purchaseStored = true;
                return shared.Request(mounted,false,false);
            }
            if (purchaseStored) throw new InvalidOperationException("Traded pistol left its holster.");
            // Start in front of the player, then move the restored right hand to the belt.
            // A desktop controller can otherwise spawn the compound inside the pocket.
            if (purchaseId == 0 || now - purchaseAt < 200 || mounted.Slot(Side.FirstPocket).Capacity == 0)
            {
                var h = frame.Head;
                var start = new TrackedPose(h.X+.3f,h.Y-.35f,h.Z+.3f,0,0,0,1);
                return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,h,frame.LeftHand,
                    start,frame.LeftGun,frame.RightGun,default,default,mounted.LeftSlot,mounted.RightSlot,
                    mounted.Pockets),false,purchaseId != 0);
            }
            var reach = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,frame.Head,frame.LeftHand,
                mounted.Hip(Side.FirstPocket),frame.LeftGun,frame.RightGun,default,default,
                mounted.LeftSlot,mounted.RightSlot,mounted.Pockets);
            return shared.Request(reach,false,purchaseId != 0 && now - purchaseAt < 450);
        }
    }
}
