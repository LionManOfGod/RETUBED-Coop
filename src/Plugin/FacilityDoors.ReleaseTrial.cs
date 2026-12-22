using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using ActionType = Footlong.DoorControlButton.DoorAction;

namespace RetubedCoop
{
    // The ordinary open/close/rejected-press trial still runs on a separate
    // door first. This phase never forces a lock, button, NPC or flag.
    internal sealed partial class FacilityDoors
    {
        private TrappedNPC releaseNpc;
        private FacilityFlagDef releaseFlag;
        private Door[] releaseEntrances;
        private Door releaseDoor;
        private bool releasePending, releasePrepared, releaseCardVerified, releaseFullyOpened;
        private long releaseStarted, releaseAiming;
        private int releaseIndex = -1, releaseOrdinal = -1, releasePoses;
        private int releaseCalls, releaseOpened;
        private uint releaseCard;
        private ulong releaseHolder;

        private uint releaseBit, releaseValidCardId;
        private bool releaseL0 => releaseBit is 2u or 4u or 8u;
        private bool HoardingRelease => releaseBit == 16u;
        private bool VerifyReleaseGrip => releaseL0 || HoardingRelease;
        private string ReleaseLevel => releaseL0 ? "L0" : HoardingRelease ? "L3" : "L1";
        private bool ReleaseEligible => (session.RoomEligibility & releaseBit) != 0;
        private bool ReleaseObserved => ConfirmedRelease(releaseBit);

        internal void ArmRelease(TrappedNPC npc, Door[] entrances, FacilityFlagDef flag)
        {
            // ArmRelease runs before Start stores the peer role.
            mixedRescue = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM") == "mixed";
            if (releasePending || !npc || !flag || entrances == null || entrances.Length == 0 ||
                FlagManager.GetFlagValue(flag) != (mixedRescue && FieldVendos.TrialProfile("Guest") ? 2 : 1))
                throw new InvalidOperationException("Invalid release fixture.");
            releaseBit = CampaignTravel.RoomBit(flag.RefId.RefId);
            bool valid = releaseBit switch
            {
                1u => mixedRescue || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM") == "release",
                2u => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STARTER_ROOM") == "release",
                4u or 8u => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OFFICE_ROOM") == "both" &&
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OFFICE_RELEASE") == OfficeName(releaseBit).ToLowerInvariant(),
                16u => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOARDING_ROOM") == "release",
                _ => false
            };
            if (!valid || (mixedRescue && releaseBit != 1u) || CaptiveFlag(npc).RefId != flag.RefId.RefId)
                throw new InvalidOperationException("Incorrect release fixture flag.");
            releaseNpc = npc;
            releaseFlag = flag;
            releaseEntrances = entrances;
            releasePending = true;
        }

        private bool WasReleased() =>
            (bool)AccessTools.Field(typeof(TrappedNPC),"hasSetFree").GetValue(releaseNpc);

        private void BeginRelease()
        {
            if (!trial || !FieldVendos.TrialProfile(guest ? "Guest" : "Host") ||
                !session.Playing || session.Sandbox || !ReleaseEligible || session.StageNumber != 0 ||
                !releaseNpc || !releaseNpc.isActiveAndEnabled || WasReleased() ||
                FlagManager.GetFlagValue(releaseFlag) != ReleaseInitial || testPayment || testCards || secondButton || TrialExitReaders)
                throw new InvalidOperationException("Rescue fixture requires its own live, trapped pair.");
            var door = (Door)AccessTools.Field(typeof(TrappedNPC),"door").GetValue(releaseNpc);
            if (!door) return; // WaitForLevelGen sets this and subscribes to OnStateChanged.
            releaseIndex = Array.FindIndex(entries,e => e.Door == door);
            if (releaseIndex < 0 || releaseIndex == selected || !releaseEntrances.Contains(door) ||
                !door.IsLocked || !door.IsFullyClosed)
                throw new InvalidOperationException("Rescue fixture lost its locked entrance.");
            releaseDoor = door;
            if (OfficeRelease && !BeginOfficeControl()) return;
            TrialExitReaders = (SecLockGroup)AccessTools.Field(typeof(Door),"secLocks").GetValue(door);
            if (!TrialExitReaders || TrialExitReaders.Unlocked || !TrialExitReaders.locks.Any(r => r && r.isActiveAndEnabled))
                throw new InvalidOperationException("No active rescue reader.");
            if (OfficeRelease) ReportOfficeControl("Ready");
            PrepareCards();
            if (!(lockAsset.GetValue(readers[readerIndex]) is SecLockDef security) ||
                security.RefId.RefId != "extref://footlong.base/SecLock_" + ReleaseLevel ||
                !readers[readerIndex].isActiveAndEnabled || high.name != "SecCard_" + ReleaseLevel)
                throw new InvalidOperationException("Incorrect rescue reader or card.");
            releaseDoor.OnStateChanged += ObserveReleaseDoor;
            releasePrepared = testCards = true;
            Debug.Log($"[Release] Ready door={releaseIndex} reader={readerIndex} local={ReleaseInitial}");
        }

        // Called on the host after the normal live-lease, interaction and
        // native CanUnlockWith checks in InsertCard, before native insertion.
        private void ObserveReleaseCard(int index, Interactable item, ulong holder)
        {
            if (!releasePending || !releasePrepared || index != readerIndex) return;
            if (guest || !testCards || !right || item != right || holder == 0 || holder == session.LocalId ||
                !targets.TryGetValue(holder,out var peer) || !peer.Active || (releaseL0 ? rejectedAt != 0 : rejectedAt == 0) ||
                !checkedCard || (VerifyReleaseGrip && releaseHolder != 0) ||
                !releaseDoor.IsLocked || WasReleased() || FlagManager.GetFlagValue(releaseFlag) != ReleaseInitial)
                throw new InvalidOperationException("Invalid rescue card ownership or timing.");
            releaseHolder = holder;
            releaseCard = shared.LooseId(item);
            if (releaseCard == 0) throw new InvalidOperationException("Rescue card has no shared identity.");
            if (VerifyReleaseGrip)
            {
                if (releaseCard != releaseValidCardId || peer.Member.Phase != Life.Standing ||
                    !releaseDoor.IsFullyClosed || releaseOpened != 0 || ReleaseObserved ||
                    shared.CurrentHolder(item,now) != holder)
                    throw new InvalidOperationException("Lost valid card grip or changed rescue state during refusal.");
                Debug.Log($"[Release] Downed door={releaseIndex} reader={readerIndex} card={releaseCard} locked=True local=1");
            }
        }

        private void ObserveReleaseDoor(bool open)
        {
            if (!open) return;
            if (++releaseOpened != 1 || (!guest && (accepts != 1 || releaseHolder == 0)))
                throw new InvalidOperationException("Release door opened without a single guest card acceptance.");
        }

        // Run after the ordinary Handle proximity and lock checks. Let Handle
        // call the actual button. Do not alter the original trial's selected.
        private void ObserveReleasePress(ulong player,int index,int ordinal)
        {
            if (!releasePending || !releasePrepared || index != releaseIndex) return;
            if (guest || player != releaseHolder || accepts != 1 || releaseOpened != 0 ||
                releaseCalls != 0 || WasReleased() || !releaseDoor.IsFullyClosed ||
                entries[index].Buttons[ordinal].action == ActionType.Close)
                throw new InvalidOperationException("Unexpected rescue control request.");
            releaseOrdinal = ordinal;
            releaseCalls++;
        }

        private PoseFrame ReleasePose(PoseFrame frame)
        {
            if (testCards) return CardPose(frame);
            if (releaseOrdinal < 0 || releaseOpened != 0)
                return shared.Request(frame,false,false);
            var p = Position(entries[releaseIndex].Buttons[releaseOrdinal]);
            var head = new TrackedPose(p.x,p.y+.45f,p.z+.4f,0,0,0,1);
            var hand = new TrackedPose(p.x,p.y,p.z,0,0,0,1);
            if (releasePoses++ == 0) releaseAiming = now;
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,hand,hand),false,false);
        }

        private void CheckRelease()
        {
            if (mixedStarted != 0) { ObserveMixedDeparture(); return; }
            if (releaseStarted == 0) releaseStarted = now;
            if (now-releaseStarted > 30000)
                throw new TimeoutException($"Rescue timeout door={releaseIndex} card={releaseCard} presses={releaseCalls} opens={releaseOpened} fullyOpen={releaseFullyOpened} confirmed={ReleaseObserved}.");
            if (!releasePrepared) { BeginRelease(); return; }
            if (OfficeRelease) CheckOfficeControl();
            if (!releaseDoor || !releaseNpc || !ReleaseEligible)
                throw new InvalidOperationException("Lost live rescue encounter.");
            // Reader, door motion and host release arrive independently.
            // Keep the full opening even if the next snapshot auto-closes
            // the door before the card visual or release confirmation arrives.
            if (releaseOpened == 1 && releaseDoor.IsFullyOpen && !releaseDoor.IsLocked &&
                (flags[releaseIndex] & 3) == 1) releaseFullyOpened = true;
            if (guest && (FlagManager.GetFlagValue(releaseFlag) != ReleaseInitial || (!ReleaseObserved && WasReleased())))
                throw new InvalidOperationException("Guest changed rescue progress or released before host confirmation.");
            if (mixedRescue && guest && !ReleaseObserved) CheckMixedBlocked();
            if (testCards) CheckCards();
            if (testCards) return;

            if (!releaseCardVerified)
            {
                if (guest) releaseCard = heldId;
                uint inserted = guest ? cards[readerIndex].LooseId : cardIds[readerIndex];
                uint content = guest ? cards[readerIndex].Content : contents[readerIndex];
                if (releaseCard == 0 || inserted != releaseCard || content != highId ||
                    !readers[readerIndex].Unlocked || !TrialExitReaders.Unlocked)
                    throw new InvalidOperationException("Inserted card changed or wrong reader unlocked.");
                releaseCardVerified = true;
                Debug.Log($"[Release] Accepted door={releaseIndex} reader={readerIndex} card={releaseCard}");
            }
            if (guest && releaseOpened == 0 && releaseCalls == 0 &&
                !releaseDoor.IsLocked && releaseDoor.IsFullyClosed && flags[releaseIndex] == 0)
            {
                var buttons = entries[releaseIndex].Buttons;
                if (releaseOrdinal < 0)
                    releaseOrdinal = Array.FindIndex(buttons,b => b && b.isActiveAndEnabled &&
                        !b.Locked && (b.action == ActionType.Open || b.action == ActionType.Toggle));
                if (releaseOrdinal >= 0 && releasePoses >= 8 && now-releaseAiming >= 650)
                {
                    var button = buttons[releaseOrdinal];
                    if (!button || button.Locked || !button.isActiveAndEnabled)
                        throw new InvalidOperationException("Lost rescue control before press.");
                    button.Press();
                    releaseCalls++;
                }
            }
            if (!releaseFullyOpened || (guest && (!ReleaseObserved || !WasReleased())) ||
                ((VerifyReleaseGrip || mixedRescue) && !ReleaseObserved)) return;
            if (releaseDoor.IsLocked || !WasReleased() || accepts != (guest ? 0 : 1) ||
                FlagManager.GetFlagValue(releaseFlag) != (guest ? ReleaseInitial : 2))
                throw new InvalidOperationException("Incorrect release event or guest progress write.");
            // A reader may open its own door. Do not claim a guest button
            // press unless both peers confirm it in the external verifier.
            int control = releaseCalls == 0 ? -1 : releaseOrdinal;
            Debug.Log($"[Release] PASS door={releaseIndex} reader={readerIndex} card={releaseCard} control={control} opens={releaseOpened} local={(guest ? ReleaseInitial : 2)}");
            if (OfficeRelease) ReportOfficeControl("PASS");
            if (mixedRescue) { BeginMixedDeparture(); return; }
            releasePending = false;
            StopRelease();
        }

        private void StopRelease()
        {
            if (officeControlDoor) officeControlDoor.OnStateChanged -= OfficeControlChanged;
            if (releaseDoor) releaseDoor.OnStateChanged -= ObserveReleaseDoor;
            if (releasePrepared && testCards && readers[readerIndex]) readers[readerIndex].onAcceptCard.RemoveListener(OnAccept);
        }
    }
}
