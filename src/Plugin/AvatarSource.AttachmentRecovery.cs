using System;
using System.Collections.Generic;
using Footlong;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private readonly struct MountedParts
        {
            internal readonly Attachment[] Members;
            internal readonly bool CanSeparate;

            internal MountedParts(Attachment[] members,bool canSeparate)
            {
                Members = members;
                CanSeparate = canSeparate;
            }

            internal bool SameAs(MountedParts other)
            {
                if (Members.Length != other.Members.Length) return false;
                // Native affixment rebuilds can reorder child bodies.
                foreach (var part in Members)
                {
                    bool found = false;
                    foreach (var prior in other.Members)
                        if (ReferenceEquals(part,prior)) { found = true; break; }
                    if (!found) return false;
                }
                return true;
            }
        }

        // During a grip or affixment change skip the sample. A receipt must
        // instead stop before ConsumeAssembly can destroy unrecognized parts.
        private static MountedParts ReadMountedParts(Interactable item,Magazine magazine,SharedItems shared)
        {
            if (!TryReadMountedParts(item,magazine,shared,out var parts))
                throw new NativeGearPendingException("Cannot identify every private member of the transferred weapon.");
            return parts;
        }

        private static bool TryReadMountedParts(Interactable item,Magazine magazine,SharedItems shared,out MountedParts result)
        {
            result = new MountedParts(Array.Empty<Attachment>(),true);
            if (!item) return !magazine;
            if (shared?.RegisteredItem(item) == true || item.IsCompoundBody) return false;
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (!group) return !magazine;
            if (group.root != item.virtualRigidbody || !group.childBodies.Contains(group.root)) return false;
            List<Attachment> parts = null;
            bool foundMagazine = false;
            foreach (var member in group.childBodies)
            {
                if (member == group.root) continue;
                if (!member || !member.TryGetComponent<Interactable>(out var body) ||
                    shared?.RegisteredItem(body) == true) return false;
                if (magazine && member.gameObject == magazine.gameObject)
                {
                    foundMagazine = true;
                    continue;
                }
                if (!member.TryGetComponent<Attachment>(out var part) || !part.Attached) return false;
                var slots = part.AttachedMount.Mounts;
                int slot = part.AttachedMountIndex;
                if (slots == null || (uint)slot >= slots.Length || slots[slot] == null) return false;
                if (part.SubMounts != null)
                    foreach (var sub in part.SubMounts)
                        if (!sub || sub.MountedAttachments == null) return false;
                (parts ??= new List<Attachment>()).Add(part);
            }
            if (magazine && !foundMagazine) return false;
            if (parts == null) return true;
            var leaf = parts[0];
            bool direct = parts.Count == 1 && !leaf.HasSubAttachments() &&
                !leaf.AttachedMount.submountOf && leaf.AttachedMount.virtualRigidbody == group.root &&
                !leaf.AttachedMountSlot.IsSemiPermanent;
            result = new MountedParts(parts.ToArray(),direct);
            return true;
        }

        private static Interactable PrivateLeaf(Attachment part,SharedItems shared)
        {
            if (!part.TryGetComponent<Interactable>(out var body) || shared.RegisteredItem(body) ||
                part.HasSubAttachments() || part.Attached || body.Root != body ||
                (body.virtualRigidbody && body.virtualRigidbody.parent))
                throw new NativeGearPendingException("Transferred accessory is not a loose private item.");
            return body;
        }

        private void ReconcileAttachments(Interactable item,Magazine magazine,MountedParts confirmed,SharedItems shared,bool preflight)
        {
            var actual = ReadMountedParts(item,magazine,shared);
            if (actual.SameAs(confirmed)) return;
            // A semi-permanent child's Detach can remove its parent instead.
            // Never detach across an unconfirmed branch of the mount tree.
            if (!confirmed.CanSeparate || !actual.CanSeparate)
                throw new NativeGearPendingException("Cannot safely separate changed weapon attachments.");
            var original = confirmed.Members.Length == 0 ? null : confirmed.Members[0];
            var oldBody = original ? PrivateLeaf(original,shared) : null;
            if (actual.Members.Length != 0)
            {
                var replacement = actual.Members[0];
                if (!replacement.TryGetComponent<Storable>(out var loose))
                    throw new NativeGearPendingException("Offline accessory has no storage component.");
                if (preflight) return;
                if (!replacement.Detach(false))
                    throw new NativeGearPendingException("Cannot release the offline accessory.");
                var body = PrivateLeaf(replacement,shared);
                if (ReadMountedParts(item,magazine,shared).Members.Length != 0)
                    throw new NativeGearPendingException("Unexpected weapon membership after detachment.");
                if (!body.IsBeingHeld && !loose.IsInStorage) ReleaseRemainder(loose,1);
            }
            if (preflight || !oldBody) return;
            var stored = oldBody.GetComponent<Storable>();
            if (stored && stored.IsHarnessed) stored.ClearHarnessed();
            if (stored && stored.IsInStorage) stored.inStorage.Remove(stored);
            if (PersonalHand(player.LeftInteractionHand) == oldBody) DownedFireGate.Release(player.LeftInteractionHand);
            if (PersonalHand(player.RightInteractionHand) == oldBody) DownedFireGate.Release(player.RightInteractionHand);
            shared.Consume(PrivateLeaf(original,shared));
        }
    }
}
