using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private bool ColdRescueTrial => RejoinTrial != null &&
            (ColdReturnTrial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_VERIFY_DROPS") == "1") &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM") == "release";
    }

    internal sealed partial class CampaignTravel
    {
        // A returning guest joins from the station and bypasses PrepareRescueTrial.
        internal void PrepareColdRescueReader()
        {
            if (!smoke || !client || !FieldVendos.TrialProfile("Guest") || !UnityEngine.Object.FindFirstObjectByType<HubManager>() ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN") != "read" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                ShuffleAssembly == null || network.StageNumber != 0 || network.CampaignSeed != 313005738 ||
                Rejoining == null || rescuedRole != null || !CaptureRescueEligibility())
                throw new InvalidOperationException("Invalid cold rescue reader.");
            rescuedRole = "release";
            trialRescueFlag = FlagManager.GetFlagValue(RescueFlag());
            Debug.Log($"[Rescue] Rejoin role=Guest local={trialRescueFlag}");
        }
    }

    internal sealed partial class FacilityDoors
    {
        private bool coldReplay, coldClosed;
        private DoorControlButton parkedControl;
        private bool originalHandOnly;
        private long coldCloseStarted, coldHostReturn, coldReplayStarted;
        private int coldSnapshots, coldTransitions, coldOpens, coldDepartures;
        private bool coldRepeatedDeparture;
        private static bool ColdDeparture =>
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_DEPARTURE") == "1";

        // Exercise the same native callback as the live trial. If the native
        // distance timer went first, retain its decision without repeating it.
        private void RequireColdDeparture()
        {
            if ((leaving & 1u) != 0) return;
            var c = captives.Single(x => x.Bit == 1u);
            if (!c.Bound || !c.Actor || c.Actor != releaseNpc || !Freed(c.Actor) || !c.Talk ||
                !LiveSeller(CaptiveSpawner(c.Actor)) || !CaptiveSpawner(c.Actor).Sosig.brain)
                throw new InvalidOperationException("Missing parked rescue actor before departure.");
            var callback = c.Talk.onEndConversation?.GetInvocationList().OfType<Action<SosigNPCConversation>>()
                .SingleOrDefault(a => ReferenceEquals(a.Target,c.Actor) && a.Method.Name == "ConversationEnded");
            if (callback == null) throw new InvalidOperationException("Missing parked rescue completion callback.");
            callback(null);
            if ((CaptiveState().Leaving & 1u) == 0)
                throw new InvalidOperationException("Host did not observe a native rescue departure.");
        }

        // Called after Render has marked the original card holder disconnected.
        internal bool ColdHostReady(long time)
        {
            if (guest || !trial || !Verified || !releaseFullyOpened || releaseOpened != 1 || !releaseConfirmed ||
                !releaseDoor || !releaseCardVerified || releaseHolder == 0 || releaseCard == 0 ||
                releaseDoor.IsLocked || FlagManager.GetFlagValue(releaseFlag) != 2)
                throw new InvalidOperationException("Lost the released host entrance.");
            if (!coldClosed)
            {
                if (!session.Parked(releaseHolder) || session.RouteChanges != 0)
                    throw new InvalidOperationException("Guest returned before the host shut the rescue entrance.");
                if (coldCloseStarted == 0)
                {
                    if (!releaseDoor.IsFullyOpen) throw new InvalidOperationException("Rescue entrance closed before host action.");
                    // This trial needs a stable closed entrance while the guest is
                    // offline. Exclude AI button presses after the real release.
                    // Keep the door unlocked and use its normal closing animation.
                    parkedControl = AccessTools.FieldRefAccess<Door,DoorControlButton>("controlButton")(releaseDoor);
                    if (!parkedControl || parkedControl.door != releaseDoor)
                        throw new InvalidOperationException("Missing rescue entrance control.");
                    originalHandOnly = parkedControl.handOnly;
                    parkedControl.handOnly = true;
                    Debug.Log($"[RescueFixture] Parked entrance door={releaseIndex} handOnly=True prior={originalHandOnly}");
                    if (ColdDeparture) RequireColdDeparture();
                    coldCloseStarted = time;
                    releaseDoor.Close();
                }
                if (time - coldCloseStarted > 5000) throw new TimeoutException("Host rescue entrance failed to close.");
                return false;
            }
            if (!releaseDoor.IsFullyClosed) throw new InvalidOperationException("Host rescue entrance no longer fully closed.");
            if (!session.Tracks.ContainsKey(releaseHolder)) return false;
            // Continue publishing to the admitted route while the reader restores its avatar.
            if (coldHostReturn == 0) coldHostReturn = time;
            return time - coldHostReturn >= 1800;
        }

        // After both the type 10 and type 37 publication passes. There may
        // be no active destination until a new route has been admitted.
        private void ObserveColdClosure()
        {
            if (!releaseDoor.IsFullyClosed || flags[releaseIndex] != 0) return;
            if (!session.Parked(releaseHolder) || session.RouteChanges != 0 ||
                !releaseConfirmed || releaseDoor.IsLocked || FlagManager.GetFlagValue(releaseFlag) != 2 ||
                !cards[readerIndex].Accepted || cards[readerIndex].LooseId != releaseCard ||
                cards[readerIndex].Content != highId)
                throw new InvalidOperationException("Host closure lost the parked rescue state.");
            if (ColdDeparture && (leaving & 1u) == 0)
                throw new InvalidOperationException("Host lost rescue departure before closure.");
            coldClosed = true;
            Debug.Log($"[ColdRescue] PASS parked door={releaseIndex} reader={readerIndex} card={releaseCard} closed=True locked=False freed=True closeCalls=1 local=2" +
                (ColdDeparture ? " leaving=True" : ""));
        }

        internal void StartColdReplay(long time)
        {
            if (!guest || trial || !releasePending || !releaseNpc || releaseNpc != captive || Freed(captive) ||
                !session.Playing || !session.RescueRoomEligible || releaseConfirmed || received ||
                FlagManager.GetFlagValue(releaseFlag) != 1)
                throw new InvalidOperationException("Expected a newly generated captive before the first snapshot.");
            // The seeded trial layout has one L1 entrance. Bind before the
            // first Apply, even if the native door subscription is still pending.
            releaseDoor = releaseEntrances.Where(d => d).Distinct().Single();
            releaseIndex = Array.FindIndex(entries,e => e.Door == releaseDoor);
            var group = AccessTools.FieldRefAccess<Door,SecLockGroup>("secLocks")(releaseDoor);
            if (!group || releaseIndex < 0 || !releaseDoor.IsLocked || !releaseDoor.IsFullyClosed)
                throw new InvalidOperationException("Expected a closed, locked rescue entrance on the reader.");
            readerIndex = Array.FindIndex(readers,r => group.locks.Contains(r) && r.isActiveAndEnabled);
            if (readerIndex < 0 || readers[readerIndex].Unlocked ||
                !(lockAsset.GetValue(readers[readerIndex]) is SecLockDef security) ||
                security.RefId.RefId != "extref://footlong.base/SecLock_L1")
                throw new InvalidOperationException("Missing locked L1 rescue reader.");
            releasePending = false; // observation only, no card or button trial
            coldReplay = true;
            coldReplayStarted = time;
            releaseDoor.OnStateChanged += ObserveColdOpening;
        }

        private void ObserveColdOpening(bool open)
        {
            if (open) coldOpens++;
        }

        private void ObserveColdSnapshot(byte[] packet,int offset,CaptiveSnapshot snapshot)
        {
            if (snapshot.Canned != true || packet[offset+releaseIndex] != 0 || coldOpens != 0 ||
                !captive || (coldSnapshots == 0 && Freed(captive)))
                throw new InvalidOperationException("Unexpected cold rescue door or release snapshot.");
            if (ColdDeparture)
            {
                if ((snapshot.Leaving & 1u) == 0 || (coldSnapshots == 0 && (leaving & 1u) != 0))
                    throw new InvalidOperationException("Missing departure in closed rescue replay.");
                // A second packet queued in the same Pump is not proof of idempotence.
                if (coldDepartures == 1 && captives.Single(c => c.Bit == 1u).Departed)
                    coldRepeatedDeparture = true;
            }
            if (coldSnapshots < 2) coldSnapshots++;
        }

        internal void CheckReplayDeadline(long time)
        {
            if (time - coldReplayStarted > 5000)
                throw new TimeoutException($"Cold rescue replay stalled snapshots={coldSnapshots} releases={coldTransitions}.");
        }

        internal bool ColdReplayReady()
        {
            if (!coldReplay || !releaseDoor || !captive || coldOpens != 0 || coldTransitions > 1 ||
                FlagManager.GetFlagValue(releaseFlag) != 1)
                throw new InvalidOperationException("Reader changed local rescue progress or opened the door.");
            if (ColdDeparture)
            {
                if (coldDepartures > 1) throw new InvalidOperationException("Repeated native rescue departure.");
                if (coldDepartures != 1 || !coldRepeatedDeparture || (leaving & 1u) == 0) return false;
            }
            var card = cards[readerIndex];
            if (coldSnapshots < 2 || coldTransitions != 1 || !card.Accepted || !visuals[readerIndex]) return false;
            if (!releaseConfirmed || !Freed(captive) || CaptiveDoor(captive) != releaseDoor ||
                releaseDoor.IsLocked || !releaseDoor.IsFullyClosed || !readers[readerIndex].Unlocked ||
                card.LooseId == 0 || !shared.Catalog.TryGetValue(card.Content,out var def) || def.name != "SecCard_L1" ||
                !visuals[readerIndex].GetComponentInChildren<MeshRenderer>())
                throw new InvalidOperationException("Reader failed to restore the released entrance.");
            Debug.Log($"[ColdRescue] PASS replay door={releaseIndex} reader={readerIndex} card={card.LooseId} closed=True locked=False freed=True snapshots={coldSnapshots} releases={coldTransitions} opens={coldOpens} local=1" +
                (ColdDeparture ? $" leaving=True departures={coldDepartures} repeated=True" : ""));
            return true;
        }
    }
}
