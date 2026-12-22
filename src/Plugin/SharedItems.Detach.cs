using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private void DetachAccessories(long now)
        {
            foreach (var body in bodies.Values)
            {
                var lease = body.Lease;
                if (!body.Gun || !body.Driven || body.Suspended || lease.Stored || body.Control == null ||
                    !Allowed(lease.Owner) || !session.Tracks.TryGetValue(lease.Owner,out var track) ||
                    !SharedGunInput.Confirmed(lease,session.Tracks,now))
                {
                    body.Detach = default;
                    continue;
                }
                var frame = track.Latest;
                bool left = lease.Hand == Side.Right;
                var off = left ? frame.LeftHand : frame.RightHand;
                var side = left ? Side.Left : Side.Right;
                var main = left ? frame.RightGrip : frame.LeftGrip;
                var grip = left ? frame.LeftGrip : frame.RightGrip;
                var point = frame.Foregrip >= MountedStart ? HostPoint(body,frame.Foregrip) : null;
                var part = body.SelectedMount;
                if (!point || !part || part.AttachedMountSlot.IsSemiPermanent ||
                    main.Id != lease.Id || main.Epoch != lease.Epoch || grip.Id != lease.Id ||
                    grip.Epoch != lease.Epoch || !(left ? frame.RightReference : frame.LeftReference).IsValid ||
                    ItemLease.DistanceSquared(frame.Head,off) > 2.25f || !FreeSlot(lease.Owner,side) ||
                    (Position(off)-point.transform.position).sqrMagnitude > .12f*.12f ||
                    !Clear(frame.Head,off) || !Clear(off,PresencePlugin.Capture(point.transform)))
                {
                    body.Detach = default;
                    continue;
                }
                bool loaded = false;
                foreach (var sub in part.SubMounts)
                    if (sub && sub.MountedAttachments.Count > 0) loaded = true;
                if (loaded) { body.Detach = default; continue; }
                if (!body.Detach.Read(lease.Epoch,part.GetInstanceID(),main.Trigger,grip.Trigger,
                    track.ReceivedAt,now) || bodies.Count >= Limit) continue;
                var item = part.GetComponent<Interactable>();
                if (!item || !item.throwable || !item.TryGetComponent<SerializableObjectRoot>(out var root)) continue;
                var def = root.ItemDef.GetAsset();
                if (!def || !items.TryGetId(def,out _) || !part.Detach(false)) continue;
                // Detaching can rebuild the native affixment root after Drive.
                var weapon = FindBody(lease.Id);
                weapon.grabAllowed = weapon.Root.grabAllowed = false;
                body.Locked = weapon.Root;
                weapon.virtualRigidbody.IsKinematic = true;
                body.Installed?.Remove(part);
                Register(item,session.CampaignEnabled);
                if (bodies.TryGetValue(item,out var loose) && loose.Lease.Owner == 0)
                {
                    loose.Suspended = false;
                    loose.Lease.Resume(lease.Owner,side,now);
                }
                nextSend = 0;
                return;
            }
        }
    }
}
