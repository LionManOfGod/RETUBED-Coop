using System;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private Magazine originalTrialMagazine, replacementTrialMagazine;
        private bool swappedTrialMagazine;
        private int swapSeed;

        private void MagazineSwapTrial(bool reconnected)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MAG_SWAP") != "1") return;
            var left = player.LeftInteractionHand;
            var right = player.RightInteractionHand;
            if (reconnected)
            {
                if (!swappedTrialMagazine || trialWeapon || originalTrialMagazine || left.IsHoldingSomething ||
                    !replacementTrialMagazine || !replacementTrialMagazine.gameObject.activeInHierarchy ||
                    replacementTrialMagazine.currentMagazineWell || replacementTrialMagazine.RoundCount() != 1 ||
                    replacementTrialMagazine.GetComponent<SerializableObjectRoot>().InstanceSeed != swapSeed)
                    throw new InvalidOperationException("Reconciliation left the wrong magazine after the offline swap.");
                Debug.Log("[Disconnect] PASS removed original three-round magazine and kept same-seed one-round replacement.");
                return;
            }

            if (!trialWeapon || PersonalHand(right) != trialWeapon)
                throw new InvalidOperationException("Magazine swap requires the right-hand drawn tether trial.");
            var well = trialWeapon.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0);
            if (!swappedTrialMagazine)
            {
                originalTrialMagazine = well.CurrentMagazine;
                if (!originalTrialMagazine || originalTrialMagazine.RoundCount() != 3 ||
                    left.IsHoldingSomething || !well.RemoveMagazine(false,false,false))
                    throw new InvalidOperationException("Failed to remove the trial pistol's original magazine.");
                var grip = originalTrialMagazine.GetComponent<Interactable>();
                grip.disableHandlingAudio.Set(60);
                left.ForceGrab(grip);
                left.doNotDrop.Set(60);

                // Deliberately collide the two seeds. The receipt must follow
                // the exact component attached to the last confirmed pistol.
                swapSeed = originalTrialMagazine.GetComponent<SerializableObjectRoot>().InstanceSeed;
                replacementTrialMagazine = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                    player.Head.position+Vector3.up,Quaternion.identity).GetComponent<Magazine>();
                replacementTrialMagazine.GetComponent<SerializableObjectRoot>().InstanceSeed = swapSeed;
                var ammo = catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
                if (!replacementTrialMagazine.LoadWithRound(ammo,1) ||
                    !well.TryInsertMagazine(replacementTrialMagazine,1f,true) ||
                    (!well.HasLockedMagazine &&
                     !(bool)HarmonyLib.AccessTools.Method(typeof(MagazineWell),"LockMagazine").Invoke(well,new object[] { true })))
                    throw new InvalidOperationException("Failed to lock the offline replacement magazine.");
                swappedTrialMagazine = true;
                Debug.Log($"[Disconnect] Offline magazine swap seed={swapSeed} original=3 replacement=1");
            }
            if (!originalTrialMagazine || PersonalHand(left) != originalTrialMagazine.GetComponent<Interactable>() ||
                !well.HasLockedMagazine || well.CurrentMagazine != replacementTrialMagazine)
                throw new InvalidOperationException("Offline magazine swap lost its original grip or replacement.");
        }
    }
}
