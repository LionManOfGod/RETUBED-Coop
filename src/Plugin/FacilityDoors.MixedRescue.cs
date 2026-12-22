using System;
using System.Linq;
using Footlong;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private bool mixedRescue, mixedDelivered, mixedImmediate, mixedEverLeft;
        private int mixedSnapshots, mixedSuppressions;
        private long mixedStarted;
        private bool mixedRequested, mixedDepartureSeen;
        private Action<SosigNPCConversation> mixedCallback;
        private Stopwatch mixedHold;
        private SosigNPCSpawner mixedSpawner;
        private Type mixedGrinder;
        private int ReleaseInitial => guest && mixedRescue ? 2 : 1;
        private string MixedRole => guest ? "Guest" : "Host";

        private Captive MixedActor() => captives.Single(c => c.Bit == 1u && c.Actor == releaseNpc);

        private void CheckMixedBlocked()
        {
            var c = MixedActor();
            if (ReleaseObserved || WasReleased() || !c.Talk || c.Talk.canInteract || !c.Restore ||
                mixedSuppressions != 0 || FlagManager.GetFlagValue(releaseFlag) != 2)
                throw new InvalidOperationException("Mixed rescue escaped the guest confirmation gate.");
        }

        // Drop just the Canned Meat bit until a fresh positive report arrives
        // after the hold. The actual reader, buttons and door keep updating.
        private uint DelayMixedRelease(uint freed)
        {
            if (!guest || mixedDelivered || (freed & 1u) == 0) return freed;
            if (!releasePrepared || !releasePending)
                throw new InvalidOperationException("Unexpected early mixed release.");
            mixedHold ??= Stopwatch.StartNew();
            CheckMixedBlocked();
            long elapsed = mixedHold.ElapsedMilliseconds;
            if (elapsed >= 10000) throw new TimeoutException("Mixed rescue confirmation late.");
            if (elapsed < 1600 || !releaseCardVerified || releaseOpened == 0 || mixedSnapshots < 2)
            {
                mixedSnapshots++;
                return freed & ~1u;
            }
            mixedDelivered = true;
            Debug.Log($"[MixedRescue] Held ms={elapsed} snapshots={mixedSnapshots} local=2 talk=False freed=False");
            return freed;
        }

        // A guest already at flag 2 could otherwise hide a write of the same value.
        internal static void ObserveMixedSuppression(int value)
        {
            var d = active;
            if (d == null || !d.guest || !d.mixedRescue || !d.mixedDelivered || !d.ReleaseObserved ||
                value != 2 || ++d.mixedSuppressions != 1)
                throw new InvalidOperationException("Unexpected mixed rescue guest flag write attempt.");
        }

        private bool MixedLeaving()
        {
            var npc = mixedSpawner ? mixedSpawner.Sosig : null;
            return npc && npc.brain && npc.brain.HasBehavior(mixedGrinder);
        }

        private void BeginMixedDeparture()
        {
            var c = MixedActor();
            mixedSpawner = CaptiveSpawner(releaseNpc);
            mixedGrinder = typeof(TrappedNPC).Assembly.GetType("Footlong.AI.SosigBehaviorEnterGrinder",true);
            if (!c.Bound || !c.Talk || !c.Talk.canInteract || c.Restore || !mixedSpawner || !mixedSpawner.Alive ||
                !mixedSpawner.Sosig || !mixedSpawner.Sosig.brain || MixedLeaving() ||
                (guest && (!mixedDelivered || mixedSuppressions != 1)))
                throw new InvalidOperationException("Missing restored mixed rescue interaction.");
            var callback = c.Talk.onEndConversation?.GetInvocationList().OfType<Action<SosigNPCConversation>>()
                .SingleOrDefault(a => ReferenceEquals(a.Target,releaseNpc) && a.Method.Name == "ConversationEnded");
            if (callback == null) throw new InvalidOperationException("Missing native captive conversation callback.");
            mixedStarted = now;
            // Exercise only the subscribed native completion handler, which
            // ignores its argument. No dialogue choices or other subscribers.
            mixedCallback = callback;
            if (guest) callback(null);
            mixedEverLeft = mixedImmediate = MixedLeaving();
            Debug.Log($"[MixedRescue] Start role={MixedRole} local=2 freed=True alive=True leaving=False talk=True callback={guest}");
            StopRelease();
        }

        private void ObserveMixedDeparture()
        {
            long elapsed = now - mixedStarted;
            if (!ReleaseObserved || FlagManager.GetFlagValue(releaseFlag) != 2 ||
                (guest && mixedSuppressions != 1) || elapsed >= 20000)
                throw new InvalidOperationException("Mixed rescue observation lost progress or timed out.");
            if (!guest && !mixedRequested && elapsed >= 5000)
            {
                if (MixedLeaving()) throw new InvalidOperationException("Merchant left before host interaction.");
                mixedRequested = true;
                mixedCallback(null);
                if ((this.leaving & 1u) == 0) throw new InvalidOperationException("Host missed native departure callback.");
            }
            bool leaving = MixedLeaving();
            if (guest && leaving && (this.leaving & 1u) == 0)
                throw new InvalidOperationException("Guest started departure independently.");
            if (!mixedDepartureSeen && leaving && (this.leaving & 1u) != 0)
            {
                mixedDepartureSeen = true;
                Debug.Log($"[MixedRescue] Departure role={MixedRole} requested={mixedRequested} confirmed=True");
            }
            mixedEverLeft |= leaving;
            // Align the next shared loot trial with the delayed guest.
            if (elapsed < (guest ? 11000 : 12600)) return;
            if (!mixedDepartureSeen || mixedImmediate) throw new InvalidOperationException("Missing host-controlled departure.");
            bool alive = LiveSeller(mixedSpawner);
            Debug.Log($"[MixedRescue] Final role={MixedRole} ms={elapsed} local=2 alive={alive} leaving={leaving} everLeft={mixedEverLeft} callback={guest} immediate={mixedImmediate}");
            releasePending = false;
        }
    }
}
