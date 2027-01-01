using System;
using System.Linq;
using System.IO;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private bool TradePark => TradeTrial && RejoinTrial == "write" && CampaignStorage.TradeParkEnabled;
        private readonly TradeParkTrial tradePark = new TradeParkTrial();
        private bool TradeExtract => ColdReturnTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_EXTRACT") == "1" &&
            (guest ? RejoinTrial == "read" : TradePark);

        private bool ReopenedTrade()
        {
            if (session.LocalBalance != (guest ? 20 : 10) || session.StashCount != (guest ? 2 : 0) ||
                session.Earned.Meat != 0 || session.Earned.Metal != 0 || session.Earned.Mustard != 0 ||
                (session.EarnedXP != 50 && session.EarnedXP != 25)) return false;
            // The host can travel before the timed tutorial pays either player.
            // The offline audit also compares each ledger with its original bytes.
            if (int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TUTORIAL_RECIPIENTS"),out var recipients) &&
                session.EarnedXP != (recipients >= (guest ? 2 : 1) ? 50 : 25)) return false;
            return !guest || (session.Visible[0] != 0 && session.Visible[1] != 0 &&
                items[session.Visible[0]] == items.TrialItem("extref://footlong.base/MetalContainer_Small") &&
                items[session.Visible[1]] == items.TrialItem("extref://footlong.base/M1911A1"));
        }

        // The lab watcher publishes stopped only after the original host has exited.
        private bool InterruptedPurchase()
        {
            string key = Environment.GetEnvironmentVariable("RETUBED_COOP_TRADE_INTERRUPT");
            if (string.IsNullOrEmpty(key)) return false;
            if (!FieldVendos.TrialProfile("Guest") || !Guid.TryParseExact(key,"D",out var original) ||
                original == Guid.Empty || original == launchId)
                throw new InvalidOperationException("Expected a fresh guest and an isolated original host.");
            var lab = new DirectoryInfo(profileFolder).Parent.Parent.Parent.FullName;
            var marker = Path.Combine(lab,"interrupt-" + key,"stopped");
            if (!File.Exists(marker)) return false;
            if (File.ReadAllText(marker) != key || !recycler.ExtractorTrial.AwaitingPurchase(ReleasedPurchase))
                throw new InvalidOperationException("No matching extraction pending at host exit.");
            if (!player || player.CurrentHealth != player.MaxHealth - 27 ||
                session.LocalHealth?.Health != player.CurrentHealth || trialDrops.Count != 0)
                throw new InvalidOperationException("Guest state changed before host exit.");
            appearance.CheckRetainedTrial();
            Logger.LogInfo("[Rejoin] PASS preserved guest damage and retained equipment.");
            UnityEngine.Debug.Log($"[Tube] PASS interrupted before acknowledgement id={ReleasedPurchase}");
            StopSession();
            StartCoroutine(QuitAfterCleanup());
            return true;
        }

        private bool ExtractPurchase(long now)
        {
            if (!guest && (!tradePark.Verified || !tradePark.CheckDraw(session,shared,now))) return false;
            uint id = guest ? ReleasedPurchase : tradePark.PurchasedId;
            return id != 0 && recycler.ExtractorTrial.CheckTraded(id,now);
        }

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
