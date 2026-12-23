using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal sealed class Carry
        {
            public ulong Owner;
            public Side Slot;
            public uint Content;
            public int Required;
            public CompoundObjectState Saved;
            public CampaignAccount.TravelRecord Checkpoint;
            public Vector3 Offset;
            public Quaternion Rotation, GripRotation;
            public Vector3 GripOffset;
            public bool HasGripPose;
            public long Deadline;
        }

        private readonly HashSet<Interactable> travelling = new HashSet<Interactable>();
        internal bool Travelling(Interactable item) => item && travelling.Contains(item);

        internal void Pack(List<Carry> carried, long now, CampaignStorage storage)
        {
            travelling.Clear();
            int first = carried.Count;
            foreach (var pair in bodies)
            {
                var item = pair.Key;
                var body = pair.Value;
                var lease = body.Lease;
                if (body.Stock || !item || !item.isActiveAndEnabled || body.Suspended || !body.Driven ||
                    item.IsBeingHeld || item.IsCompoundBody || lease.Owner == 0 || lease.Owner == session.LocalId ||
                    !session.Tracks.TryGetValue(lease.Owner, out var track) || now - track.ReceivedAt > 350 ||
                    !Allowed(lease.Owner)) continue;
                if (!item.throwable || !item.TryGetComponent<SerializableObjectRoot>(out var root) || !root.enabled ||
                    (item.throwable.Storable && item.throwable.Storable.IsInStorage)) continue;
                var saved = ObjectSerialization.SaveObjectState(item.gameObject);
                if (saved == null || saved.Objects.Count == 0)
                    throw new InvalidOperationException("Unable to save guest gear before travel.");
                carried.Add(new Carry
                {
                    Owner = lease.Owner, Slot = lease.Hand, Content = body.Content, Saved = saved,
                    Required = lease.Stored ? RequiredCapacity(item) : 0,
                    Rotation = lease.Stored ? item.transform.rotation : body.Rotation,
                    HasGripPose = body.HasGripPose, GripRotation = body.Rotation, GripOffset = body.Offset,
                    Offset = lease.Stored ? Vector3.zero : body.Offset
                });
                travelling.Add(item);
                // The guest takes it along. The game must not also store it for the host.
                DoNotAutoStore.AddTo(item.gameObject);
                Debug.Log($"[Carry] Saved {lease.Hand} content={body.Content} parts={saved.Objects.Count} instance={saved.Objects[0].InstanceSeed}");
            }
            storage.StageTravel(carried, first);
        }

        internal void Unpack(List<Carry> carried, long now, CampaignStorage storage)
        {
            for (int i = carried.Count - 1; i >= 0; i--)
            {
                var entry = carried[i];
                if (entry.Deadline == 0) entry.Deadline = now + 10000;
                if (Allowed(entry.Owner) && session.Tracks.TryGetValue(entry.Owner, out var track) &&
                    now - track.ReceivedAt <= 250)
                {
                    var frame = track.Latest;
                    var anchor = entry.Slot == Side.Left ? frame.LeftHand : entry.Slot == Side.Right ?
                        frame.RightHand : frame.Hip(entry.Slot);
                    if (!frame.CanResume(entry.Slot, entry.Required) || !FreeSlot(entry.Owner,entry.Slot) ||
                        ItemLease.DistanceSquared(anchor, frame.Head) > 2.25f)
                    {
                        if (now < entry.Deadline) continue;
                    }
                    else if (RestoreGear(entry,anchor,now,storage,frame))
                    {
                        carried.RemoveAt(i);
                        continue;
                    }
                }
                else if (now < entry.Deadline) continue;
                Debug.LogWarning("[Carry] Unavailable gear retained in its owner's stash.");
                carried.RemoveAt(i);
            }
        }

        private Interactable trialPistol;

        internal void TrialGear(ulong owner, PoseFrame frame, long now)
        {
            // The door and recycler probes use both hands. Retrieve the actual Hub
            // withdrawal after those probes, without spawning a replacement gun.
            if (!trialPistol || !bodies.TryGetValue(trialPistol, out var pistol) ||
                pistol.Lease.Owner != 0 || !HandoffTrial.Equipped(pistol.Snapshot))
                throw new InvalidOperationException("Original Hub pistol unavailable at the next handle.");
            var rb = trialPistol.Rigidbody;
            rb.position += Position(frame.RightHand) - trialPistol.transform.position;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            pistol.Lease.Resume(owner, Side.Right, now);
            var hip = ItemLease.Hip(frame.Head, Side.LeftHip);
            var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                Position(hip), Quaternion.identity).GetComponent<Interactable>();
            if (!Deploy(fixture)) throw new InvalidOperationException("Cannot create carry fixture.");
            bodies[fixture].Lease.Resume(owner, Side.LeftHip, now);
            var rig = HandoffTrial.TravelPistol(items, Position(frame.Hip(CampaignTravel.TrialChest))).GetComponent<Interactable>();
            if (!frame.CanResume(CampaignTravel.TrialChest, RequiredCapacity(rig)) || !Deploy(rig))
                throw new InvalidOperationException("Cannot store trial chest pistol.");
            bodies[rig].Lease.Resume(owner, CampaignTravel.TrialChest, now);
            Debug.Log($"[Carry] Reused original guest pistol id={pistol.Lease.Id}");
        }

        private bool RestoreGear(Carry entry, TrackedPose anchor, long now, CampaignStorage storage, PoseFrame frame)
        {
            var rotation = Rotation(anchor);
            var position = Position(anchor) + rotation * entry.Offset;
            var roots = ObjectSerialization.RestoreObjects(entry.Saved, position, rotation * entry.Rotation);
            if (roots == null) return false;
            var root = roots.Length > 0 && roots[0] ? roots[0].GetComponent<Interactable>() : null;
            if (root && roots.Length == entry.Saved.Objects.Count &&
                frame.CanResume(entry.Slot, RequiredCapacity(root)) && Deploy(root))
            {
                var body = bodies[root];
                if (body.Content == entry.Content)
                {
                    body.Lease.Resume(entry.Owner, entry.Slot, now);
                    if (body.Lease.Stored && entry.HasGripPose)
                    {
                        body.HasGripPose = true;
                        body.Rotation = entry.GripRotation;
                        body.Offset = entry.GripOffset;
                    }
                    try { storage.FinishTravel(entry); }
                    catch
                    {
                        // Never expose a second usable copy when the debit fails.
                        ConsumeAssembly(root);
                        throw;
                    }
                    if (HandoffTrial.TravelTrial && entry.Slot == Side.Right) trialPistol = root;
                    Debug.Log($"[Carry] Restored {entry.Slot} content={body.Content} parts={roots.Length} instance={root.GetComponent<SerializableObjectRoot>().InstanceSeed}");
                    return true;
                }
                bodies.Remove(root);
            }
            foreach (var obj in roots) if (obj) Object.Destroy(obj);
            return false;
        }
    }
}
