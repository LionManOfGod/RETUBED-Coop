using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private void DetachForegrips(long now)
        {
            foreach (var body in bodies.Values)
            {
                var lease = body.Lease;
                if (!body.Gun || !body.Driven || body.Suspended || lease.Stored || body.Control == null ||
                    !Allowed(lease.Owner) || !session.Tracks.TryGetValue(lease.Owner,out var track))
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
                if (!body.Detach.Read(lease.Epoch,part.GetInstanceID(),main.Trigger,grip.Trigger,
                    track.ReceivedAt,now) || bodies.Count >= Limit) continue;
                var item = part.GetComponent<Interactable>();
                if (!item || !part.Detach(false)) continue;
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
