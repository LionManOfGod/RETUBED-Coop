using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public readonly struct Grip
    {
        public readonly uint Id, Epoch;
        public readonly byte Trigger;
        public Grip(uint id, uint epoch, byte trigger = 0) { Id = id; Epoch = epoch; Trigger = trigger; }
        public bool Valid => Id == 0 ? Epoch == 0 && Trigger == 0 : Epoch != 0;
        public Grip WithTrigger(byte value) => Id == 0 ? default : new Grip(Id, Epoch, value);
    }

    // Grabbing with the trigger already squeezed must not discharge a shared gun.
    public sealed class TriggerLatch
    {
        private bool ready;
        public void Reset() => ready = false;
        public float Read(byte input, long age)
        {
            if (age < 0 || age > 150) ready = false;
            else if (input <= 10) ready = true;
            return ready ? input / 255f : 0;
        }
    }

    // Require a release on this exact mount, then 500 ms of fresh samples.
    internal struct DetachLatch
    {
        private uint epoch;
        private int mount;
        private long last, start;
        private bool armed, pressing;

        internal bool Read(uint current, int part, byte main, byte support, long received, long now)
        {
            if (main > 10 || received > now || now-received > 150)
            {
                this = default;
                return false;
            }
            if (current != epoch || part != mount || received < last || received-last > 150)
                this = new DetachLatch { epoch = current, mount = part };
            last = received;
            if (support <= 10) armed = true;
            if (!armed || support < 180)
            {
                pressing = false;
                return false;
            }
            if (!pressing) start = received;
            pressing = true;
            if (received-start < 500) return false;
            armed = pressing = false;
            return true;
        }
    }

    // An offhand press belongs to one particular pair of item leases.
    internal struct ReloadLatch
    {
        private Grip gun, spare;
        private bool armed;

        internal bool Pressed(Grip main, Grip other, uint id, uint epoch, long age)
        {
            if (age < 0 || age > 150 || main.Id != id || main.Epoch != epoch ||
                other.Id == 0 || other.Id == id || other.Epoch == 0)
            {
                this = default;
                return false;
            }
            if (gun.Id != id || gun.Epoch != epoch || spare.Id != other.Id || spare.Epoch != other.Epoch)
            {
                gun = main;
                spare = other;
                armed = false;
            }
            if (other.Trigger <= 10) armed = true;
            if (!armed || other.Trigger < 180) return false;
            armed = false;
            return main.Trigger <= 10;
        }
    }

    public enum Side : uint { None, Left, Right, LeftHip, RightHip, FirstPocket = 5, LastPocket = 32 }

    // Each free-to-held cycle uses a different epoch. Old requests cannot grab a released item.
    public sealed class ItemLease
    {
        public readonly uint Id;
        public uint Epoch { get; private set; } = 1;
        public ulong Owner { get; private set; }
        public Side Hand { get; private set; }

        public ItemLease(uint id)
        {
            if (id == 0) throw new ArgumentException();
            Id = id;
        }

        private long resumeUntil;

        // New scene, new body ID. Give the owner time to see the replacement
        // before requiring the new grip ID in their next pose.
        public void Resume(ulong player, Side slot, long now)
        {
            if (Owner != 0 || player == 0 || slot < Side.Left || slot > Side.LastPocket)
                throw new ArgumentException("Invalid carry slot");
            Owner = player;
            Hand = slot;
            resumeUntil = Stored ? 0 : now + 750;
        }

        public void Release()
        {
            if (Owner != 0) Invalidate();
        }

        public void Invalidate()
        {
            resumeUntil = 0;
            Owner = 0;
            Hand = Side.None;
            if (++Epoch == 0) Epoch = 1;
        }

        public void HostGrab(ulong host, Side side)
        {
            if (host == 0 || side == Side.None || side > Side.Right) throw new ArgumentException();
            if (Owner != host || Hand != side) Release();
            Owner = host;
            Hand = side;
        }

        public static float DistanceSquared(TrackedPose a, TrackedPose b)
        {
            float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return x*x + y*y + z*z;
        }

        private bool Wants(PoseFrame p, Side side)
        {
            bool left = side == Side.Left;
            var grip = left ? p.LeftGrip : p.RightGrip;
            var hand = left ? p.LeftHand : p.RightHand;
            return grip.Id == Id && grip.Epoch == Epoch && DistanceSquared(hand, p.Head) <= 2.25f &&
                (left ? p.LeftGun : p.RightGun).Item == 0;
        }

        // A contact can run after a new pose arrives but before Resolve moves
        // or releases the body. Revalidate the actual hand at transaction time.
        public ulong ConfirmedHolder(IReadOnlyDictionary<ulong, RemoteTrack> tracks, long now)
        {
            if (Owner == 0 || Stored || !tracks.TryGetValue(Owner, out var track)) return 0;
            long age = now - track.ReceivedAt;
            return age >= 0 && age <= 200 && !track.RejectRestartHand(this,now) && Wants(track.Latest, Hand) ? Owner : 0;
        }

        public bool Stored => Hand >= Side.LeftHip && Hand <= Side.LastPocket;

        public static TrackedPose Hip(TrackedPose head, Side slot)
        {
            float x = 1 - 2 * (head.Qy * head.Qy + head.Qz * head.Qz);
            float z = 2 * (head.Qx * head.Qz - head.Qw * head.Qy);
            float length = (float)Math.Sqrt(x * x + z * z);
            if (length < .01f) { x = 1; z = 0; length = 1; }
            float distance = (slot == Side.LeftHip ? -.26f : .26f) / length;
            return new TrackedPose(head.X + x * distance, head.Y - .62f, head.Z + z * distance,
                0, 0, 0, 1);
        }

        private void ReleaseOrStore(PoseFrame frame, TrackedPose item, Func<ulong, Side, bool> available, int required)
        {
            if (available != null && (Hand == Side.Left ? frame.LeftGrip : frame.RightGrip).Id == 0)
            {
                var hand = Hand == Side.Left ? frame.LeftHand : frame.RightHand;
                Side best = Side.None;
                float nearest = .14f * .14f;
                bool nearNative = false;
                for (Side slot = Side.LeftHip; slot <= Side.LastPocket; slot++)
                {
                    var capacity = frame.Slot(slot).Capacity;
                    if (capacity == 0) continue;
                    var mount = frame.Hip(slot);
                    float distance = DistanceSquared(hand, mount);
                    if (distance > nearest) continue;
                    nearNative = true;
                    if (capacity == Holster.Occupied || capacity < required ||
                        DistanceSquared(item, mount) > .42f * .42f || !available(Owner, slot)) continue;
                    nearest = distance;
                    best = slot;
                }
                if (!nearNative)
                    for (Side slot = Side.LeftHip; slot <= Side.RightHip; slot++)
                    {
                        if (frame.Slot(slot).Capacity != 0) continue;
                        var hip = frame.Hip(slot);
                        if (DistanceSquared(hand, hip) <= nearest && DistanceSquared(item, hip) <= .42f * .42f &&
                            available(Owner, slot)) { best = slot; break; }
                    }
                if (best != Side.None)
                {
                    Hand = best;
                    if (++Epoch == 0) Epoch = 1;
                    return;
                }
            }
            Release();
        }

        public void Resolve(IReadOnlyDictionary<ulong, RemoteTrack> tracks, long now, TrackedPose item,
            Func<ulong, bool> allowed, Func<TrackedPose, TrackedPose, bool> visible,
            Func<ulong, Side, bool> available = null, int required = 1, TrackedPose support = default)
        {
            if (Owner != 0)
            {
                if (!tracks.TryGetValue(Owner, out var held) || now - held.ReceivedAt > 350 ||
                    held.RejectRestartHand(this,now) || !allowed(Owner)) { Release(); return; }
                var frame = held.Latest;
                if (Stored)
                {
                    var capacity = frame.Slot(Hand).Capacity;
                    if (capacity == Holster.Occupied || (Hand >= Side.FirstPocket && capacity == 0))
                    { Release(); return; }
                    for (Side side = Side.Left; side <= Side.Right; side++)
                    {
                        if (!Wants(frame, side)) continue;
                        var hand = side == Side.Left ? frame.LeftHand : frame.RightHand;
                        if (DistanceSquared(hand, frame.Hip(Hand)) > .3f * .3f) continue;
                        Hand = side;
                        break;
                    }
                }
                else if (Wants(frame, Hand)) resumeUntil = 0;
                else if (now >= resumeUntil)
                {
                    // A single ordered pose moves the grip without freeing the body.
                    var other = Hand == Side.Left ? Side.Right : Side.Left;
                    var next = other == Side.Left ? frame.LeftHand : frame.RightHand;
                    var previous = Hand == Side.Left ? frame.LeftGrip : frame.RightGrip;
                    long age = now - held.ReceivedAt;
                    if (support.IsValid && previous.Id == 0 && age >= 0 && age <= 150 &&
                        Wants(frame, other) && DistanceSquared(next, support) <= .16f*.16f &&
                        visible(frame.Head, next) && visible(next, support))
                    {
                        Hand = other;
                        resumeUntil = 0;
                    }
                    else ReleaseOrStore(frame, item, available, required);
                }
                return;
            }
            float best = .3f * .3f;
            foreach (var pair in tracks)
            {
                if (now - pair.Value.ReceivedAt > 250 || !allowed(pair.Key)) continue;
                var p = pair.Value.Latest;
                for (Side side = Side.Left; side <= Side.Right; side++)
                {
                    if (!Wants(p, side)) continue;
                    float d = DistanceSquared(side == Side.Left ? p.LeftHand : p.RightHand, item);
                    if (d > best || (d == best && Owner != 0 && pair.Key >= Owner) ||
                        !visible(p.Head, item)) continue;
                    Owner = pair.Key;
                    Hand = side;
                    best = d;
                }
            }
            if (Owner != 0) tracks[Owner].GrantedLooseHand(this);
        }
    }
}
