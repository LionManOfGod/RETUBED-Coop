using System.Collections.Generic;

namespace RetubedCoop
{
    internal static class SharedGunInput
    {
        // A lease can survive an unconfirmed pose during scene transfer. Keep
        // the body reserved, but never borrow controls from the previous grip.
        internal static bool Confirmed(ItemLease lease, IReadOnlyDictionary<ulong, RemoteTrack> tracks, long now)
        {
            return lease.Owner != 0 && lease.ConfirmedHolder(tracks,now) == lease.Owner &&
                now - tracks[lease.Owner].ReceivedAt <= 150;
        }

        // A stalled host can accept a new pose before Drive observes the
        // previous one going stale. Its age is zero, but the old release expired.
        internal static bool ResetAfterGap(TriggerLatch latch, long previous, long received, bool switched = false)
        {
            if (!switched && received >= previous && received - previous <= 150) return false;
            latch.Reset();
            return true;
        }

        internal static float Pressure(TriggerLatch latch, Grip grip, long age, bool confirmed, bool primary, bool sliding)
        {
            if (confirmed && primary && !sliding) return latch.Read(grip.Trigger,age);
            latch.Reset();
            return 0;
        }
    }
}
