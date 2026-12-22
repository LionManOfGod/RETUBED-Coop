using System;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        // Disposable cold checkout only. Observe the normal host Drive pass and
        // the guest's replicated state. The file barrier never supplies a lease.
        private enum ColdStep { Waiting, Ready, Grabbed, Held, Dropping, Released }
        private ColdStep coldStep;
        private uint coldEpoch;
        private ulong coldHost;
        private Interactable coldBody;
        private InteractionHand coldHand;
        private BoolTimer coldDropTimer;
        private float coldDeadline;

        private string ColdIdentity(uint epoch) =>
            $"id={coldParcelId} epoch={epoch} host={coldHost} receipt={coldReceipt:N}";

        private void ObserveColdKnife(ItemState knife, Guid receipt, Interactable body)
        {
            if (knife.Id == 0 || knife.Epoch == 0 || knife.Epoch == uint.MaxValue ||
                knife.Hand != Side.None || knife.Owner != 0 || knife.Content != ColdKnife)
                throw new InvalidOperationException("Expected a loose restored Starter knife.");
            if (coldStep == ColdStep.Ready)
            {
                if (guest || retryFrame == 0 || knife.Id != coldParcelId || knife.Epoch != coldEpoch ||
                    coldBody != body || coldReceipt != receipt)
                    throw new InvalidOperationException("Starter lease changed across locked pickup.");
                Debug.Log("[ShopGrip] retry " + ColdIdentity(knife.Epoch));
                return;
            }
            coldHost = guest ? session.Tracks.Keys.Single() : session.LocalId;
            if (coldStep != ColdStep.Waiting || coldHost == 0 || guest && coldHost == session.LocalId)
                throw new InvalidOperationException("Unexpected Starter holder.");
            coldParcelId = knife.Id;
            coldReceipt = receipt;
            coldBody = body;
            coldEpoch = knife.Epoch;
            coldDeadline = Time.unscaledTime + 20f;
            coldStep = ColdStep.Ready;
            Debug.Log("[ShopGrip] ready " + ColdIdentity(knife.Epoch));
        }

        private void BeginColdGrip(InteractionHand hand)
        {
            if (guest || coldStep != ColdStep.Ready || !coldBody || hand.HoldingInteractable != coldBody)
                throw new InvalidOperationException("Wrong Starter grip.");
            coldHand = hand;
            coldDropTimer = hand.doNotDrop;
            hand.doNotDrop.Set(2);
            coldStep = ColdStep.Grabbed;
        }

        private void ReleaseColdGrip()
        {
            if (!coldHand) return;
            var collider = coldHand.collider;
            try
            {
                if (coldBody && coldHand.HoldingInteractable == coldBody)
                {
                    coldHand.collider = null;
                    coldBody.disableHandlingAudio.Set(3);
                    coldBody.ForceDrop();
                }
            }
            finally
            {
                coldHand.collider = collider;
                coldHand.doNotDrop = coldDropTimer;
                coldHand = null;
            }
        }

        private bool AdvanceColdGrip(Player player)
        {
            if (Time.unscaledTime > coldDeadline)
                throw new TimeoutException("Starter grip timed out at " + coldStep);
            var knife = shared.States().Single(x => x.Content == ColdKnife);
            if (knife.Id != coldParcelId || session.Tracks.Count != 1 ||
                (guest ? session.Tracks.Keys.Single() != coldHost :
                    session.LocalId != coldHost || !coldBody || shared.FindBody(knife.Id) != coldBody))
                throw new InvalidOperationException("Changed Starter knife or host.");
            if (guest && coldStep == ColdStep.Ready && knife.Owner == 0 &&
                knife.Hand == Side.None && knife.Epoch == coldEpoch) return false;

            if (knife.Owner == coldHost && knife.Hand == Side.Right && knife.Epoch == coldEpoch)
            {
                if (!guest)
                {
                    if (!coldHand || coldHand != player.RightInteractionHand ||
                        coldHand.HoldingInteractable != coldBody || !coldBody.IsBeingHeld ||
                        coldBody.MainHoldingHand != coldHand)
                        throw new InvalidOperationException("Missing native Starter right grip.");
                    coldHand.doNotDrop.Set(2);
                }
                if (coldStep == (guest ? ColdStep.Ready : ColdStep.Grabbed))
                {
                    coldStep = ColdStep.Held;
                    Debug.Log("[ShopGrip] right " + ColdIdentity(knife.Epoch));
                    if (guest) Signal("gripped",ColdIdentity(knife.Epoch));
                }
                if (coldStep != ColdStep.Held)
                    throw new InvalidOperationException("Repeated Starter pickup.");
                if (!guest && File.Exists(Proof("gripped")))
                {
                    ReleaseColdGrip();
                    coldStep = ColdStep.Dropping;
                }
                return false;
            }

            if (knife.Owner != 0 || knife.Hand != Side.None || knife.Epoch != coldEpoch + 1 ||
                (!guest && (coldHand || coldBody.IsBeingHeldOrJointedBodyIsHeld)) ||
                (coldStep != ColdStep.Released && coldStep != (guest ? ColdStep.Held : ColdStep.Dropping)))
                throw new InvalidOperationException("Unexpected Starter release.");
            if (guest && !File.Exists(Proof("collected"))) return false;
            if (coldStep != ColdStep.Released)
            {
                coldStep = ColdStep.Released;
                Debug.Log("[ShopGrip] loose " + ColdIdentity(knife.Epoch));
                if (guest) Signal("finished","seen");
                else
                {
                    Debug.Log($"[Store] PASS restored public product={ColdKnife} collected once.");
                    Signal("collected",ColdKnife.ToString());
                }
            }
            return File.Exists(Proof("finished"));
        }
    }
}
