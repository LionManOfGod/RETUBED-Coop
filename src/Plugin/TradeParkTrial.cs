using System;
using System.Security.Cryptography;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal void CheckTradeParkLease(Interactable item, ulong owner, Side slot, uint epoch)
        {
            if (!bodies.TryGetValue(item,out var body) || body.Suspended ||
                body.Lease.Owner != owner || body.Lease.Hand != slot || body.Lease.Epoch != epoch ||
                body.Driven != (owner != 0 && owner != session.LocalId) || body.OnBelt != (slot >= Side.LeftHip) ||
                (owner == 0 && (body.Locked || !item.grabAllowed || item.IsBeingHeld)))
                throw new InvalidOperationException($"Unexpected traded pistol lease, expected owner={owner} hand={slot} epoch={epoch} actual={body?.Lease.Owner}/{body?.Lease.Hand}/{body?.Lease.Epoch} driven={body?.Driven}");
        }

        // Read the host's physical assembly independently of the preview and item packet.
        internal ExtractedItem TradeParkAssembly(int seed, out ItemState state)
        {
            state = default;
            ExtractedItem result = null;
            foreach (var pair in bodies)
            {
                var item = pair.Key;
                var body = pair.Value;
                if (!item || !body.Gun || !item.TryGetComponent<SerializableObjectRoot>(out var root) ||
                    root.InstanceSeed != seed) continue;
                if (result != null) throw new InvalidOperationException("Duplicate traded pistol seed.");
                state = body.Snapshot;
                CheckTradeParkLease(item,state.Owner,state.Hand,state.Epoch);
                if (!HandoffTrial.Equipped(state) || body.Lease.Id != state.Id ||
                    !items.TryGetId(items.TrialItem("extref://footlong.base/M1911A1"),out var pistol) ||
                    pistol != state.Content)
                    throw new InvalidOperationException("Traded pistol lost its active lease or equipment.");
                result = PrivateExtraction.Capture(item.gameObject,items) ??
                    throw new InvalidOperationException("Traded pistol assembly unavailable.");
            }
            return result;
        }
    }

    // One instance survives the scene transition. IDs are local to a SharedItems
    // instance, so identify the restored gun by its native seed and full payload.
    internal sealed partial class TradeParkTrial
    {
        internal bool HubReady => fingerprint != null;
        internal bool Restored => id != 0;
        internal bool Holstered { get; private set; }
        internal bool Verified { get; private set; }
        private SharedItems hub;
        private SharedItems restoredScene;
        private Interactable restoredBody;
        private ulong owner;
        private int seed;
        private uint id, epoch, content;
        private string fingerprint;
        private long? lastPose;
        private long? resumedAt;
        private uint lastSequence;
        private int freshPoses;
        private bool late, released, delayConfirmation, observedDelay;

        // In the disposable pair, defer only the returning buyer's health
        // confirmation. The host continues to process real bare poses and leases.
        internal bool DelayHealth(PoseSession session, ulong peer, SharedItems shared, long now)
        {
            if (!delayConfirmation || observedDelay || !lastPose.HasValue || peer != owner ||
                !session.Tracks.TryGetValue(peer,out var track)) return false;
            if (!resumedAt.HasValue || now - resumedAt.Value < 1650) return true;
            if (now - track.ReceivedAt > 150 && now - resumedAt.Value < 2500) return true;
            if (!track.HoldRestartPocket(Side.FirstPocket,now) || now - track.ReceivedAt > 150 ||
                track.Latest.Slot(Side.FirstPocket).Capacity != 0)
                throw new InvalidOperationException("Expected bare restart poses and a reserved belt.");
            shared.CheckTradeParkLease(shared.FindBody(id),owner,Side.FirstPocket,epoch);
            Debug.Log($"[Rejoin] PASS native pocket waiting ms={now - resumedAt.Value}");
            observedDelay = true;
            return false;
        }

        private static string Fingerprint(uint product, ExtractedItem item)
        {
            var bytes = new byte[ExtractedItem.Maximum];
            PosePacket.Write(bytes,48,product);
            int end = item.Write(bytes);
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes,48,end-48)).Replace("-","");
        }

        private void Check(SharedItems shared, string stage, uint expectedId, Side slot, uint expectedEpoch)
        {
            var item = shared.TradeParkAssembly(seed,out var state);
            if (item == null || state.Owner != (slot == Side.None ? 0UL : owner) ||
                state.Hand != slot || state.Content != content ||
                state.Epoch == 0 || state.Id == 0 || expectedId != 0 && state.Id != expectedId ||
                expectedEpoch != 0 && state.Epoch != expectedEpoch ||
                Fingerprint(content,item) != fingerprint)
                throw new InvalidOperationException($"Traded pistol mismatch at {stage} owner={state.Owner} seed={seed} id={state.Id} hand={state.Hand} epoch={state.Epoch}");
            Debug.Log($"[TradePark] PASS {stage} owner={state.Owner} seed={seed} id={state.Id} epoch={state.Epoch} fingerprint={fingerprint}");
            if (stage == "hub") return;
            id = state.Id;
            epoch = state.Epoch;
        }

        internal void Update(PoseSession session, CampaignStorage storage, SharedItems shared, long now)
        {
            if (Verified)
            {
                if (handTrial) shared.CheckTradeParkLease(restoredBody,0,Side.None,epoch);
                return;
            }
            if (!HubReady)
            {
                var original = storage.TradeParkSnapshot;
                if (original == null) return;
                late = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_LATE") == "1";
                delayConfirmation = !late && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_DELAY") == "1";
                handTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_HAND") == "1";
                if (handTrial && (late || delayConfirmation || pickupRequested || !FieldVendos.TrialProfile("Host")))
                    throw new InvalidOperationException("Invalid shared hand host fixture.");
                owner = storage.TradeParkOwner;
                seed = storage.TradeParkSeed;
                uint hubId = storage.TradeParkHubId;
                if (owner == 0 || owner == session.LocalId || seed == 0 || original.Seed != seed ||
                    original.Gun == null || original.Gun.Chamber == 0 || original.Gun.Fired ||
                    original.Gun.Mounts.Length != 1 || original.Rounds?.Length != 3 ||
                    Array.Exists(original.Rounds,r => r.Fired) || hubId == 0)
                    throw new InvalidOperationException("Invalid traded pistol withdrawal evidence.");
                foreach (var state in shared.States())
                    if (state.Id == hubId) content = state.Content;
                fingerprint = Fingerprint(content,original);
                Check(shared,"hub",hubId,Side.Right,0);
                hub = shared;
                return;
            }
            if (!session.Playing || shared == hub) return;
            if (!Restored)
            {
                foreach (var state in shared.States())
                    if (state.Owner == owner && state.Hand == Side.Right && state.Content == content)
                    {
                        Check(shared,"restored",state.Id,Side.Right,0);
                        restoredScene = shared;
                        restoredBody = shared.FindBody(id);
                        hub = null;
                        return;
                    }
                return;
            }
            var body = shared.FindBody(id);
            if (!body)
            {
                // Unity can retain a managed reference after destroying the native object.
                bool alive = restoredBody;
                bool registered = alive && restoredScene.RegisteredItem(restoredBody);
                string stage = resumedAt.HasValue ? "returning" : released ? "released" :
                    lastPose.HasValue ? "parked" : Holstered ? "holstered" : "restored";
                throw new InvalidOperationException($"Traded pistol disappeared after travel. stage={stage} " +
                    $"id={id} epoch={epoch} alive={alive} registered={registered} sameScene={ReferenceEquals(shared,restoredScene)}");
            }
            if (handTrial) { CheckReturnedHand(session,shared,body,now); return; }
            if (!Holstered)
            {
                foreach (var state in shared.States())
                    if (state.Id == id && state.Hand == Side.FirstPocket)
                    {
                        Check(shared,"holstered",id,Side.FirstPocket,epoch + 1);
                        Holstered = true;
                        return;
                    }
                return;
            }
            if (!lastPose.HasValue)
            {
                if (!session.Parked(owner)) return;
                if (!session.HoldEquipment(owner,now))
                    throw new InvalidOperationException("Traded pistol parked outside equipment grace.");
                Check(shared,"parked",id,Side.FirstPocket,epoch);
                lastPose = session.ParkedTrialTime(owner);
                return;
            }
            if (late && !released)
            {
                if (!session.Parked(owner))
                    throw new InvalidOperationException("Guest returned before observing the traded pistol release.");
                if (now - lastPose.Value < PoseSession.EquipmentGraceMs)
                {
                    shared.CheckTradeParkLease(body,owner,Side.FirstPocket,epoch);
                    return;
                }
                Check(shared,"released",id,Side.None,epoch + 1);
                released = true;
            }
            // Sleeping loose bodies need not send a new snapshot every frame.
            // Check the live lease continuously and fingerprint again after the new poses.
            if (released && HostPickup)
            {
                if (!MaintainPickup(session,shared,now)) return;
            }
            else if (released) shared.CheckTradeParkLease(body,0,Side.None,epoch);
            if (session.Parked(owner) || !session.Tracks.TryGetValue(owner,out var track)) return;
            if (!resumedAt.HasValue)
            {
                long gap = track.ReceivedAt - lastPose.Value;
                if (gap < RemoteTrack.TimeoutMs || (gap >= PoseSession.EquipmentGraceMs) != late)
                    throw new InvalidOperationException("Unexpected traded pistol return gap " + gap);
                resumedAt = track.ReceivedAt;
                lastSequence = track.Latest.Sequence;
                return;
            }
            // TrackRejoin sends bare poses before the native belt has been rebuilt.
            // Count distinct accepted samples, never skipped sequence numbers or render ticks.
            var frame = track.Latest;
            byte capacity = frame.Slot(Side.FirstPocket).Capacity;
            if (!late && (capacity == 0 || capacity == Holster.Occupied))
            {
                freshPoses = 0;
                // A bare authenticated return pose can precede the rebuilt belt.
                // Fail as soon as its actual lease protection ends or a slot is occupied.
                if (capacity == Holster.Occupied || !track.HoldRestartPocket(Side.FirstPocket,now))
                    throw new InvalidOperationException($"No free return pocket after {now-resumedAt.Value} ms, capacity={capacity}.");
                shared.CheckTradeParkLease(body,owner,Side.FirstPocket,epoch);
                return;
            }
            if (unchecked((int)(frame.Sequence - lastSequence)) <= 0) return;
            lastSequence = frame.Sequence;
            if (++freshPoses < 8) return;
            if (HostPickup) VerifyPickup(session,shared,now);
            else Check(shared,"returned",id,late ? Side.None : Side.FirstPocket,epoch);
            Verified = true;
        }
    }
}
