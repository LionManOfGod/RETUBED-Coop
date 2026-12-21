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
            public CompoundObjectState Saved;
            public Vector3 Offset;
            public Quaternion Rotation;
            public long Deadline;
        }

        internal void Pack(List<Carry> carried, long now)
        {
            foreach (var pair in bodies)
            {
                var item = pair.Key;
                var body = pair.Value;
                var lease = body.Lease;
                if (!item || !item.isActiveAndEnabled || body.Suspended || !body.Driven ||
                    item.IsBeingHeld || item.IsCompoundBody || lease.Owner == 0 || lease.Owner == session.LocalId ||
                    !session.Tracks.TryGetValue(lease.Owner, out var track) || now - track.ReceivedAt > 350 ||
                    !Allowed(lease.Owner)) continue;
                if (item.throwable && item.throwable.Storable && item.throwable.Storable.IsInStorage) continue;
                var saved = ObjectSerialization.SaveObjectState(item.gameObject);
                if (saved == null || saved.Objects.Count == 0)
                    throw new InvalidOperationException("Unable to save guest gear before travel.");
                carried.Add(new Carry
                {
                    Owner = lease.Owner, Slot = lease.Hand, Content = body.Content, Saved = saved,
                    Rotation = lease.Stored ? item.transform.rotation : body.Rotation,
                    Offset = lease.Stored ? Vector3.zero : body.Offset
                });
                Debug.Log($"[Carry] Saved {lease.Hand} content={body.Content} parts={saved.Objects.Count}");
            }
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
                        frame.RightHand : ItemLease.Hip(frame.Head, entry.Slot);
                    if (ItemLease.DistanceSquared(anchor, frame.Head) > 2.25f)
                    {
                        if (now < entry.Deadline) continue;
                        storage.RecoverGear(entry.Owner, entry.Saved);
                    }
                    else if (!FreeSlot(entry.Owner, entry.Slot) || !RestoreGear(entry, anchor, now))
                        storage.RecoverGear(entry.Owner, entry.Saved);
                }
                else if (now >= entry.Deadline) storage.RecoverGear(entry.Owner, entry.Saved);
                else continue;
                carried.RemoveAt(i);
            }
        }

        internal void TrialGear(ulong owner, PoseFrame frame, long now)
        {
            foreach (var slot in new[] { Side.LeftHip, Side.Right })
            {
                var pose = slot == Side.Right ? frame.RightHand : ItemLease.Hip(frame.Head, slot);
                var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                    Position(pose), Quaternion.identity).GetComponent<Interactable>();
                if (!Deploy(fixture)) throw new InvalidOperationException("Cannot create carry fixture.");
                bodies[fixture].Lease.Resume(owner, slot, now);
            }
        }

        private bool RestoreGear(Carry entry, TrackedPose anchor, long now)
        {
            var rotation = Rotation(anchor);
            var position = Position(anchor) + rotation * entry.Offset;
            var roots = ObjectSerialization.RestoreObjects(entry.Saved, position, rotation * entry.Rotation);
            if (roots == null) return false;
            var root = roots.Length > 0 && roots[0] ? roots[0].GetComponent<Interactable>() : null;
            if (root && roots.Length == entry.Saved.Objects.Count && Deploy(root))
            {
                var body = bodies[root];
                if (body.Content == entry.Content)
                {
                    body.Lease.Resume(entry.Owner, entry.Slot, now);
                    Debug.Log($"[Carry] Restored {entry.Slot} content={body.Content} parts={roots.Length}");
                    return true;
                }
                bodies.Remove(root);
            }
            foreach (var obj in roots) if (obj) Object.Destroy(obj);
            return false;
        }
    }
}
