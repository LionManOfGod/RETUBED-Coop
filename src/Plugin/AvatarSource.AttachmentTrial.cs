using System;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private Attachment originalTrialPart, replacementTrialPart;
        private int partSwapSeed;
        private bool swappedTrialPart;

        private void AttachmentSwapTrial(bool reconnected)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ATTACHMENT_SWAP") != "1") return;
            var left = player.LeftInteractionHand;
            if (reconnected)
            {
                if (!swappedTrialPart || originalTrialPart || trialWeapon || left.IsHoldingSomething ||
                    !replacementTrialPart || !replacementTrialPart.gameObject.activeInHierarchy ||
                    replacementTrialPart.Attached || replacementTrialPart.GetComponent<Storable>().IsInStorage ||
                    replacementTrialPart.GetComponent<SerializableObjectRoot>().InstanceSeed != partSwapSeed)
                    throw new InvalidOperationException("Offline suppressor swap lost or duplicated an accessory.");
                Debug.Log("[Disconnect] PASS removed original suppressor and kept same-seed offline replacement.");
                return;
            }
            if (!trialWeapon || PersonalHand(player.RightInteractionHand) != trialWeapon)
                throw new InvalidOperationException("Suppressor swap requires the right-hand drawn tether trial.");
            var gun = trialWeapon.GetComponent<SelfLoadingFirearm>();
            var parts = ReadMountedParts(trialWeapon,gun.GetMagazineWell(0).CurrentMagazine,null);
            if (!swappedTrialPart)
            {
                if (left.IsHoldingSomething || !parts.CanSeparate || parts.Members.Length != 1)
                    throw new InvalidOperationException("Expected one detachable suppressor and a free left hand.");
                originalTrialPart = parts.Members[0];
                partSwapSeed = originalTrialPart.GetComponent<SerializableObjectRoot>().InstanceSeed;
                // Rebuilding the compound transfers the pistol grip through
                // a native drop and re-grab, even on the desktop hand.
                DownedFireGate.WithHandCollider(player.RightInteractionHand, () =>
                {
                    if (!originalTrialPart.Detach(false) || originalTrialPart.Attached)
                        throw new InvalidOperationException("Could not detach the original suppressor.");
                });
                var body = originalTrialPart.GetComponent<Interactable>();
                body.disableHandlingAudio.Set(60);
                left.ForceGrab(body);
                left.doNotDrop.Set(60);
                DownedFireGate.WithHandCollider(player.RightInteractionHand, () =>
                    replacementTrialPart = HandoffTrial.MountTrialSuppressor(gun));
                player.RightInteractionHand.doNotDrop.Set(60);
                replacementTrialPart.GetComponent<SerializableObjectRoot>().InstanceSeed = partSwapSeed;
                swappedTrialPart = true;
                Debug.Log($"[Disconnect] Offline suppressor swap seed={partSwapSeed}");
            }
            if (!originalTrialPart || PersonalHand(left) != originalTrialPart.GetComponent<Interactable>() ||
                !replacementTrialPart || !replacementTrialPart.Attached ||
                replacementTrialPart.AttachedMount.virtualRigidbody != trialWeapon.virtualRigidbody)
                throw new InvalidOperationException("Offline swap lost the held original or installed replacement.");
        }
    }
}
