using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public enum Life : uint { Standing, Down, Out, Wiped }

    public sealed class Squad
    {
        public const int BleedMs = 60000, ReviveMs = 5000;
        public sealed class Member
        {
            public readonly float Maximum;
            public float Health { get; internal set; }
            public Life Phase { get; internal set; }
            public bool Connected { get; internal set; }
            internal long Deadline, Started, LastContact;
            internal ulong Helper;
            internal uint Revision;
            internal PoseFrame Pose;
            internal long Seen;
            public HealthSnapshot State { get; internal set; }

            internal Member(float maximum)
            {
                Maximum = Health = maximum;
                State = new HealthSnapshot(0, maximum);
            }

            internal void Revive()
            {
                Phase = Life.Standing;
                Health = Maximum * .3f;
                Helper = 0;
                Started = LastContact = Deadline = 0;
            }

            public void Heal(float amount)
            {
                if (!Connected || Phase != Life.Standing || !(amount > 0) || float.IsInfinity(amount)) return;
                Health = Math.Min(Maximum, Health + amount);
            }

            public void Damage(float amount)
            {
                if (Phase != Life.Standing || !(amount > 0) || float.IsInfinity(amount)) return;
                Health = Math.Max(0, Health - amount);
                if (Health == 0) Phase = Life.Down;
            }
        }

        private readonly Dictionary<ulong, Member> members = new Dictionary<ulong, Member>();
        public bool Wiped { get; private set; }

        private int stage;

        // Called after packing gear and before scene teardown disconnects peers.
        public void AdvanceStage(int next)
        {
            if (next <= stage || Wiped) return;
            stage = next;
            bool survivor = false;
            foreach (var m in members.Values)
                survivor |= m.Connected && m.Phase == Life.Standing;
            if (!survivor) return;
            foreach (var m in members.Values)
            {
                m.Pose = default;
                if (m.Phase != Life.Down && m.Phase != Life.Out) continue;
                m.Revive();
                m.State = new HealthSnapshot(++m.Revision, m.Health);
            }
        }

        public Member Join(ulong id, float maximum)
        {
            if (id == 0 || !(maximum > 0 && maximum <= 100000)) throw new ArgumentException();
            if (!members.TryGetValue(id, out var member))
            {
                member = new Member(maximum);
                members.Add(id, member);
            }
            member.Connected = true;
            if (Wiped) member.Phase = Life.Wiped;
            return member;
        }

        public void Leave(ulong id)
        {
            var member = members[id];
            member.Connected = false;
            member.Helper = 0;
            foreach (var m in members.Values) if (m.Helper == id) m.Helper = 0;
        }

        public void Track(ulong id, PoseFrame frame, long received)
        {
            var m = members[id];
            m.Pose = frame;
            m.Seen = received;
        }

        private static bool Touch(TrackedPose hand, TrackedPose head, TrackedPose patient)
        {
            float x = hand.X - head.X, y = hand.Y - head.Y, z = hand.Z - head.Z;
            if (x*x + y*y + z*z > 2.25f) return false;
            x = hand.X - patient.X;
            y = hand.Y - patient.Y + .32f;
            z = hand.Z - patient.Z;
            return x*x + y*y + z*z <= .09f;
        }

        private static bool Fresh(Member m, long now) =>
            m.Connected && m.Pose.Head.IsValid && now >= m.Seen && now - m.Seen <= 250;

        private ulong FindHelper(Member patient, long now, Func<TrackedPose, TrackedPose, bool> clear)
        {
            if (!Fresh(patient, now)) return 0;
            ulong candidate = 0;
            foreach (var entry in members)
            {
                var helper = entry.Value;
                if (helper.Phase != Life.Standing || !Fresh(helper, now)) continue;
                var p = helper.Pose;
                var chest = patient.Pose.Head;
                if (!(p.LeftGun.Item == 0 && p.LeftGrip.Id == 0 && Touch(p.LeftHand, p.Head, chest)) &&
                    !(p.RightGun.Item == 0 && p.RightGrip.Id == 0 && Touch(p.RightHand, p.Head, chest))) continue;
                if (clear != null && !clear(p.Head, chest)) continue;
                if (entry.Key == patient.Helper) return entry.Key;
                if (candidate == 0 || entry.Key < candidate) candidate = entry.Key;
            }
            return candidate;
        }

        public void Tick(long now, Func<TrackedPose, TrackedPose, bool> clear = null, bool awaitingPeers = false)
        {
            bool any = false, standing = false;
            foreach (var m in members.Values)
            {
                if (!m.Connected) continue;
                any = true;
                standing |= m.Phase == Life.Standing;
            }
            Wiped |= any && !standing && !awaitingPeers;
            foreach (var m in members.Values)
            {
                uint remaining = 0, progress = 0;
                if (Wiped) m.Phase = Life.Wiped;
                if (m.Phase == Life.Down)
                {
                    if (m.Deadline == 0) m.Deadline = now + BleedMs;
                    if (now >= m.Deadline) m.Phase = Life.Out;
                    else
                    {
                        ulong id = FindHelper(m, now, clear);
                        if (id != m.Helper || now - m.LastContact > 250) m.Started = now;
                        m.Helper = id;
                        m.LastContact = now;
                        if (id != 0) progress = (uint)(now - m.Started);
                        if (progress >= ReviveMs)
                        {
                            m.Revive();
                            progress = 0;
                        }
                        else remaining = (uint)(m.Deadline - now);
                    }
                }
                if (m.Phase == Life.Wiped) m.Health = 0;
                var old = m.State;
                if (old.Health != m.Health || old.Phase != m.Phase ||
                    old.Remaining != remaining || old.Progress != progress)
                    m.State = new HealthSnapshot(++m.Revision, m.Health, m.Phase, remaining, progress);
            }
        }
    }
}
