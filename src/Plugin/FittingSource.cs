using Footlong;
using Footlong.Serialization;
using System.Collections.Generic;
using UnityEngine;

namespace RetubedCoop
{
    // Flatten submounts into the reference frame used by each remote weapon.
    internal sealed class FittingSource
    {
        private readonly List<AttachmentMount> mounts = new List<AttachmentMount>();
        private readonly HashSet<Transform> visited = new HashSet<Transform>();
        private readonly ItemState.Part[] parts = new ItemState.Part[ItemState.MaxParts];
        private readonly Attachment[] attachments = new Attachment[ItemState.MaxParts];
        private readonly Component[] things = new Component[ItemState.MaxParts];
        internal readonly Component[] Shown = new Component[Appearance.MaxFittings];
        private int count;
        private Vector3 origin;
        private Quaternion inverse;
        private CombatItems catalog;

        private void Add(Component c)
        {
            if (!c || count >= parts.Length || !c.TryGetComponent<SerializableObjectRoot>(out var root) ||
                !visited.Add(root.transform)) return;
            var def = root.ItemDef.GetAsset();
            if (!def || !catalog.TryGetId(def, out var id)) return;
            var p = inverse * (root.transform.position - origin);
            var r = inverse * root.transform.rotation;
            var part = new ItemState.Part(id, new TrackedPose(p.x,p.y,p.z,r.x,r.y,r.z,r.w));
            if (!part.Valid) return;
            things[count] = c;
            attachments[count] = c as Attachment;
            parts[count++] = part;
            if (c is Attachment a)
                foreach (var sub in a.SubMounts)
                    if (sub) foreach (var child in sub.MountedAttachments) Add(child);
        }

        private void Read(CombatItems items, Transform source, Vector3 position, Quaternion rotation, bool magazines)
        {
            catalog = items;
            count = 0;
            visited.Clear();
            origin = position;
            inverse = Quaternion.Inverse(rotation);
            if (magazines && source.TryGetComponent<FirearmBase>(out var gun))
                foreach (var well in gun.GetMagazineWells())
                    if (well) Add(well.CurrentMagazine);
            source.GetComponentsInChildren(true, mounts);
            foreach (var mount in mounts)
                foreach (var part in mount.MountedAttachments) Add(part);
        }

        public void Append(CombatItems items, Appearance look, Transform source, Vector3 position,
            Quaternion rotation, uint parent, uint parentId)
        {
            Read(items, source, position, rotation, true);
            for (int i=0; i<count && look.FittingCount<Appearance.MaxFittings; i++)
            {
                Shown[look.FittingCount] = things[i];
                look.Fittings[look.FittingCount++] = new Appearance.Fitting {
                    Parent = parent, ParentId = parentId, Item = parts[i].Item, Pose = parts[i].Pose
                };
            }
        }

        public ItemState.Part[] Snapshot(CombatItems items, Transform source, ItemState.Part[] previous, Attachment[] mounted,
            Dictionary<Attachment,uint> installed)
        {
            Read(items, source, source.position, source.rotation, false);
            if (installed != null)
                for (int i=0; i<count; i++)
                    if (attachments[i] && installed.TryGetValue(attachments[i],out uint id))
                        parts[i] = new ItemState.Part(parts[i].Item,parts[i].Pose,id);
            System.Array.Copy(attachments, mounted, count);
            if (count == 0) return null;
            if (previous != null && previous.Length == count)
            {
                int i=0;
                while (i<count && previous[i].Item == parts[i].Item &&
                    previous[i].LooseId == parts[i].LooseId && previous[i].Pose.Equals(parts[i].Pose)) i++;
                if (i == count) return previous;
            }
            var snapshot = new ItemState.Part[count];
            System.Array.Copy(parts, snapshot, count);
            return snapshot;
        }
    }
}
