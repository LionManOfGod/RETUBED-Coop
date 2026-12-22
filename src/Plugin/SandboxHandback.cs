using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Disposable small range only. Guest opens its hand through SharedItems.Request.
    // Never write leases. Wait for normal Drive and item packets at each change.
    internal sealed class SandboxHandback : IDisposable
    {
        private readonly bool guest;
        private readonly uint id, epoch, magazine, content, mount;
        private readonly ulong buyer;
        private readonly Interactable body;
        private long released, held;
        private ulong host;
        private InteractionHand hand;
        private Interactable root;
        private SelfLoadingFirearm gun;
        private BoolTimer oldDrop, oldAudio;

        internal SandboxHandback(PoseSession session, SharedItems shared, ItemState s, bool guest)
        {
            if (!session.Sandbox || !FieldVendos.TrialProfile(guest ? "Guest" : "Host") ||
                s.Hand != Side.Right || s.Owner == 0 || guest != (s.Owner == session.LocalId) ||
                !HandoffTrial.Equipped(s) || s.Shots != 0 || s.Epoch > uint.MaxValue - 2)
                throw new InvalidOperationException("Invalid sandbox handback fixture.");
            this.guest = guest;
            id = s.Id;
            buyer = s.Owner;
            epoch = s.Epoch;
            content = s.Content;
            magazine = s.Magazine;
            mount = s.Parts[0].Item;
            if (!guest)
            {
                body = shared.FindBody(id);
                shared.CheckTradeParkLease(body,buyer,Side.Right,epoch);
            }
        }

        internal bool Check(PoseSession session, SharedItems shared, long now)
        {
            foreach (var s in shared.States())
            {
                if (s.Id != id) continue;
                if (!HandoffTrial.Equipped(s) || s.Shots != 0 || s.Content != content ||
                    s.Magazine != magazine || s.Parts[0].Item != mount ||
                    (guest ? !shared.HasMagazineView(id) || !shared.HasAttachmentView(id) :
                        !body || shared.FindBody(id) != body))
                    throw new InvalidOperationException("Changed sandbox handback pistol.");
                if (released == 0 && s.Owner == buyer && s.Hand == Side.Right && s.Epoch == epoch) return false;
                if (s.Owner == 0 && s.Hand == Side.None && s.Epoch == epoch+1 && held == 0)
                {
                    if (!guest) shared.CheckPickupBody(body,id,s.Epoch,false);
                    if (released == 0)
                    {
                        released = now;
                        Debug.Log($"[Sandbox] PASS handback release id={id} guest={buyer} epoch={epoch}/{s.Epoch}");
                    }
                    // Several ordinary 50 ms snapshots before starting the host grip.
                    if (!guest && !hand && now-released >= 600) Grab(shared.TrialHostHand);
                    return false;
                }
                if (released != 0 && s.Owner != 0 && s.Owner != buyer && s.Hand == Side.Right && s.Epoch == epoch+1)
                {
                    if (guest ? !session.Tracks.ContainsKey(s.Owner) : s.Owner != session.LocalId)
                        throw new InvalidOperationException("Unexpected sandbox handback owner.");
                    if (!guest)
                    {
                        shared.CheckPickupBody(body,id,s.Epoch,true);
                        if (!hand || !root || !gun || gun.CanPullTrigger() || body.Root != root ||
                            hand.HoldingInteractable != root || !root.IsBeingHeld || root.MainHoldingHand != hand ||
                            shared.CurrentHolder(body,now) != session.LocalId)
                            throw new InvalidOperationException("Sandbox host native grip missing.");
                        hand.doNotDrop.Set(2);
                    }
                    if (held == 0)
                    {
                        host = s.Owner;
                        held = now;
                        Debug.Log($"[Sandbox] PASS handback right id={id} host={host} epoch={s.Epoch} shots=0");
                    }
                    if (host != s.Owner) throw new InvalidOperationException("Sandbox host changed.");
                    if (!guest && now-held >= 1200) Dispose();
                    return false;
                }
                if (held == 0 || s.Owner != 0 || s.Hand != Side.None || s.Epoch != epoch+2)
                    throw new InvalidOperationException("Unexpected sandbox pistol lease transition.");
                if (!guest)
                {
                    if (hand) throw new InvalidOperationException("Unexpected native drop.");
                    shared.CheckPickupBody(body,id,s.Epoch,false);
                }
                Debug.Log($"[Sandbox] PASS handback loose id={id} epoch={s.Epoch} rounds=3 shots=0");
                return true;
            }
            throw new InvalidOperationException("Sandbox handback lost its pistol.");
        }

        // As in the campaign pickup trial, isolate the loaded pistol without
        // overriding XR controls or assigning a synthetic host pose.
        private static void BlockTrigger(ref bool allowed) => allowed = false;

        private void Grab(InteractionHand right)
        {
            if (!right || right.IsHoldingSomething || right.TriggerInputRaw || !body.grabAllowed ||
                !body.Root.grabAllowed || body.Root.IsBeingHeld || !body.Rigidbody || body.Rigidbody.isKinematic ||
                !body.Rigidbody.detectCollisions || !body.TryGetComponent<SelfLoadingFirearm>(out var pistol))
                throw new InvalidOperationException("Sandbox pistol or right hand unavailable.");
            hand = right;
            root = body.Root;
            gun = pistol;
            oldDrop = hand.doNotDrop;
            oldAudio = root.disableHandlingAudio;
            gun.CanPullTriggerCheck += BlockTrigger;
            root.disableHandlingAudio.Set(3);
            hand.ForceGrab(root);
            hand.doNotDrop.Set(2);
        }

        public void Dispose()
        {
            try
            {
                if (!hand || !root || hand.HoldingInteractable != root) return;
                var collider = hand.collider;
                try
                {
                    hand.collider = null;
                    root.disableHandlingAudio.Set(3);
                    root.ForceDrop();
                }
                finally { hand.collider = collider; }
            }
            finally
            {
                if (gun) gun.CanPullTriggerCheck -= BlockTrigger;
                if (root) root.disableHandlingAudio = oldAudio;
                if (hand) hand.doNotDrop = oldDrop;
                hand = null;
                gun = null;
                root = null;
            }
        }
    }
}
