using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private const uint OfficePair = 4u | 8u;
        private bool OfficeRelease => releaseBit is 4u or 8u;
        private uint OtherOfficeBit => OfficePair ^ releaseBit;
        private static string OfficeName(uint bit) => bit switch
        {
            4u => "Pocket", 8u => "Fashion",
            _ => throw new InvalidOperationException("Unknown Offices merchant.")
        };

        private Captive officeTarget, officeControl;
        private FacilityFlagDef officeControlFlag;
        private SosigNPCSpawner officeControlSpawner;
        private Sosig officeControlActor;
        private Door officeControlDoor;
        private SecLockGroup officeControlLock;
        private int officeControlIndex;
        private bool officeControlOpened, officeBothKnown, officeTargetReceived;

        // Guest only. A missing bit is not evidence that the other NPC is trapped.
        // Require an explicit paired trapped observation, then paired target-only free.
        private void ObserveOfficeSnapshot(CaptiveSnapshot snapshot)
        {
            if (!OfficeRelease || !releasePending) return;
            uint known = snapshot.Known & OfficePair;
            uint freed = snapshot.Freed & OfficePair;
            if ((freed & OtherOfficeBit) != 0 || (officeBothKnown && known != OfficePair) ||
                (officeTargetReceived && freed != releaseBit))
                throw new InvalidOperationException("Offices captive state diverged during release.");
            if (freed == releaseBit)
            {
                if (!officeBothKnown || !releasePrepared || known != OfficePair)
                    throw new InvalidOperationException("Office release preceded the paired trapped snapshot.");
                officeTargetReceived = true;
            }
            else if (known == OfficePair) officeBothKnown = true;
        }

        private bool BeginOfficeControl()
        {
            if ((session.RoomEligibility & OfficePair) != OfficePair || captives.Count != 2 ||
                (confirmed & OfficePair) != 0 || FlagManager.GetFlagValue(releaseFlag) != 1)
                throw new InvalidOperationException("Expected both locked Offices encounters.");
            // Guests bind via CaptiveState only after the first positive Freed bit.
            // Read their native doors here without driving that state machine.
            if (guest && !officeBothKnown) return false;
            officeTarget = captives.Single(c => c.Bit == releaseBit);
            officeControl = captives.Single(c => c.Bit == OtherOfficeBit);
            if (!guest && (!officeTarget.Bound || !officeControl.Bound)) return false;
            if (officeTarget.Actor != releaseNpc || CaptiveDoor(releaseNpc) != releaseDoor ||
                !officeTarget.Entrances.Contains(releaseDoor) || !officeControl.Actor ||
                officeControl.Actor == releaseNpc || Freed(officeControl.Actor))
                throw new InvalidOperationException("Mismatched Offices actors or doors.");
            var other = officeControl.Actor;
            var door = CaptiveDoor(other);
            if (!door) return false;
            officeControlIndex = Array.FindIndex(entries,e => e.Door == door);
            if (officeControlIndex < 0 || officeControlIndex == selected || officeControlIndex == releaseIndex ||
                !officeControl.Entrances.Contains(door) || releaseEntrances.Contains(door))
                throw new InvalidOperationException("Missing independent Offices control entrance.");
            officeControlFlag = CaptiveFlag(other).GetAsset();
            officeControlSpawner = CaptiveSpawner(other);
            var targetSpawner = CaptiveSpawner(releaseNpc);
            if (!officeControlSpawner || !targetSpawner || targetSpawner == officeControlSpawner ||
                !targetSpawner.Sosig || !targetSpawner.Sosig.body || !targetSpawner.Alive ||
                !officeControlSpawner.Sosig || !officeControlSpawner.Sosig.body || !officeControlSpawner.Alive ||
                targetSpawner.Sosig == officeControlSpawner.Sosig)
                throw new InvalidOperationException("Missing independent living Offices merchants.");
            officeControlActor = officeControlSpawner.Sosig;
            officeControlDoor = door;
            officeControlLock = (SecLockGroup)AccessTools.Field(typeof(Door),"secLocks").GetValue(door);
            officeControlDoor.OnStateChanged += OfficeControlChanged;
            return true;
        }

        private void OfficeControlChanged(bool open)
        {
            if (open) officeControlOpened = true;
        }

        private void CheckOfficeControl()
        {
            var other = officeControl.Actor;
            if (!other || !other.isActiveAndEnabled || Freed(other) || ConfirmedRelease(OtherOfficeBit) ||
                (session.RoomEligibility & OfficePair) != OfficePair ||
                !officeControlFlag || CampaignTravel.RoomBit(officeControlFlag.RefId.RefId) != OtherOfficeBit ||
                CaptiveFlag(other).RefId != officeControlFlag.RefId.RefId || FlagManager.GetFlagValue(officeControlFlag) != 1 ||
                !officeControlSpawner || CaptiveSpawner(other) != officeControlSpawner ||
                !officeControlActor || !officeControlActor.body || officeControlSpawner.Sosig != officeControlActor ||
                !officeControlSpawner.Alive || officeControlActor.inGrinder ||
                officeControlOpened || !officeControlDoor || CaptiveDoor(other) != officeControlDoor ||
                !officeControlDoor.IsFullyClosed || !officeControlDoor.IsLocked ||
                (flags[officeControlIndex] & 3) != 2 || !officeControlLock || officeControlLock == TrialExitReaders ||
                officeControlLock.Unlocked || !officeControlLock.locks.Any(r => r && r.isActiveAndEnabled) ||
                officeControlLock.locks.Any(r => r && r.Unlocked))
                throw new InvalidOperationException("Untargeted Offices merchant, lock or progress changed.");
        }

        private void ReportOfficeControl(string phase)
        {
            CheckOfficeControl();
            if (phase == "PASS" && (!officeTarget.Bound || !officeControl.Bound ||
                (guest && !officeTargetReceived) || (confirmed & OfficePair) != releaseBit ||
                !Freed(officeTarget.Actor) || CaptiveDoor(officeTarget.Actor) != releaseDoor))
                throw new InvalidOperationException("Missing independent target-only Offices confirmation.");
            Debug.Log($"[OfficeRelease] {phase} role={(guest ? "Guest" : "Host")} target={OfficeName(releaseBit)} bit={releaseBit} door={releaseIndex} other={OfficeName(OtherOfficeBit)} bit={OtherOfficeBit} door={officeControlIndex} locked=True trapped=True confirmed=False local=1");
        }
    }
}
