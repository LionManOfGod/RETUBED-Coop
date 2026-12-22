using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal InteractionHand TrialHostHand => !guest && player ? player.RightInteractionHand : null;

        internal void CheckPickupBody(Interactable item, uint id, uint epoch, bool held)
        {
            if (!item || !item.isActiveAndEnabled || !item.Root || !item.Root.isActiveAndEnabled ||
                !bodies.TryGetValue(item, out var body) || body.Lease.Id != id || !body.Gun ||
                body.Locked || body.Control != null || SharedTriggers.Holder(body.Gun) != null ||
                body.Shots != 0 || body.Snapshot.Shots != 0 || !HandoffTrial.Equipped(body.Snapshot))
                throw new InvalidOperationException("Traded pistol lost its assembly, fired or retained remote controls.");
            CheckTradeParkLease(item,held ? session.LocalId : 0UL,held ? Side.Right : Side.None,epoch);
        }
    }

    internal sealed partial class TradeParkTrial
    {
        private bool HostPickup => late && pickupRequested;
        private readonly bool pickupRequested =
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_PICKUP") == "1";
        private long? pickupReleasedAt, pickupGrabbedAt;
        private bool pickupConfirmed;
        private InteractionHand pickupHand;
        private Interactable pickupRoot;
        private SelfLoadingFirearm pickupGun;
        private BoolTimer savedDropTimer, savedAudioTimer;

        // Isolate the loaded trial pistol. Do not patch the input or simulate a trigger press.
        private static void BlockPickupTrigger(ref bool allowed) => allowed = false;

        // Run after SharedItems.Update. ForceGrab changes the native hand immediately,
        // but only the next normal Drive pass may assign the host lease.
        private bool MaintainPickup(PoseSession session, SharedItems shared, long now)
        {
            if (!HostPickup || !released || session.LocalId == 0 || session.LocalId == owner ||
                (!pickupConfirmed && !session.Parked(owner)))
                throw new InvalidOperationException("Expected a parked buyer before the host takeover.");
            var item = shared.FindBody(id);
            if (!pickupGrabbedAt.HasValue)
            {
                shared.CheckPickupBody(item,id,epoch,false);
                pickupReleasedAt ??= now;
                if (now - pickupReleasedAt.Value < 350) return false;
                var hand = shared.TrialHostHand;
                if (!hand || hand.IsHoldingSomething || hand.TriggerInputRaw ||
                    !item.grabAllowed || !item.Root.grabAllowed || item.Root.IsBeingHeld ||
                    !item.Rigidbody || item.Rigidbody.isKinematic || !item.Rigidbody.detectCollisions ||
                    !item.TryGetComponent<SelfLoadingFirearm>(out var gun))
                    throw new InvalidOperationException("Released pistol or host right hand unavailable.");
                pickupHand = hand;
                pickupRoot = item.Root;
                pickupGun = gun;
                savedDropTimer = hand.doNotDrop;
                savedAudioTimer = pickupRoot.disableHandlingAudio;
                pickupGun.CanPullTriggerCheck += BlockPickupTrigger;
                pickupRoot.disableHandlingAudio.Set(3);
                hand.ForceGrab(pickupRoot);
                hand.doNotDrop.Set(2);
                pickupGrabbedAt = now;
                return false;
            }

            shared.CheckPickupBody(item,id,epoch,true);
            if (!pickupHand || !pickupRoot || !pickupGun || pickupGun.CanPullTrigger() ||
                item.Root != pickupRoot || pickupHand.HoldingInteractable != pickupRoot ||
                !pickupRoot.IsBeingHeld || pickupRoot.MainHoldingHand != pickupHand ||
                shared.CurrentHolder(item,now) != session.LocalId)
                throw new InvalidOperationException("Host lost the original native right-hand pickup.");
            pickupHand.doNotDrop.Set(2);
            if (!pickupConfirmed && now - pickupGrabbedAt.Value >= 1200)
            {
                CheckPickupStage(session,shared,"taken");
                pickupConfirmed = true;
            }
            return pickupConfirmed;
        }

        private void CheckPickupStage(PoseSession session, SharedItems shared, string stage)
        {
            var item = shared.TradeParkAssembly(seed,out var state);
            if (item == null || state.Id != id || state.Content != content || state.Owner != session.LocalId ||
                state.Hand != Side.Right || state.Epoch != epoch || state.Shots != 0 ||
                Fingerprint(content,item) != fingerprint)
                throw new InvalidOperationException("Host-held traded pistol changed at " + stage);
            Debug.Log($"[TradePark] PASS {stage} owner={state.Owner} seed={seed} id={id} epoch={epoch} fingerprint={fingerprint}");
        }

        private void VerifyPickup(PoseSession session, SharedItems shared, long now)
        {
            if (!pickupConfirmed || session.Parked(owner) || !MaintainPickup(session,shared,now))
                throw new InvalidOperationException("Host takeover did not span buyer rejoin.");
            CheckPickupStage(session,shared,"returned");
            Debug.Log($"[TradePark] PASS native host right grip id={id} epoch={epoch} shots=0");
        }

        internal void CleanupPickup()
        {
            try
            {
                if (!pickupHand || !pickupRoot || pickupHand.HoldingInteractable != pickupRoot) return;
                var collider = pickupHand.collider;
                try
                {
                    // The desktop hand has no tracked physics glove to teleport on release.
                    pickupHand.collider = null;
                    pickupRoot.disableHandlingAudio.Set(3);
                    pickupRoot.ForceDrop();
                }
                finally { pickupHand.collider = collider; }
            }
            finally
            {
                if (pickupGun) pickupGun.CanPullTriggerCheck -= BlockPickupTrigger;
                if (pickupRoot) pickupRoot.disableHandlingAudio = savedAudioTimer;
                if (pickupHand) pickupHand.doNotDrop = savedDropTimer;
                pickupGun = null;
                pickupRoot = null;
                pickupHand = null;
            }
        }
    }
}
