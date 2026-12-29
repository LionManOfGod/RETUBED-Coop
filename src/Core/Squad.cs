using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public enum Life : uint { Standing, Down, Out, Wiped }

    public sealed class Squad
    {
        public const int BleedMs = 60000;
        // Whoever is being woken does not die in the middle of it. Every blow leaves at least this long for the next.
        internal const int HelpMs = 10000;
        // In a raid only the own squad helps. Without one a fall is the end, as soon as the hands are empty.
        internal const int AloneMs = 3000;
        internal Func<ulong, ulong, bool> SameSide;
        // In the Hub nobody is out for good. Who is down there waits for help, or comes out of a spawner.
        internal bool Home;
        // Blunt blows wake a downed player. Progress counts hundredths of a point of damage,
        // and one blow alone is never enough.
        public const int WakeFull = 4000;
        internal const float HardestBlow = 25;
        public sealed class Member
        {
            public readonly float Maximum;
            public float Health { get; internal set; }
            public Life Phase { get; internal set; }
            public bool Connected { get; internal set; }
            internal long Deadline;
            internal uint Woken;
            internal bool Struck;
            internal TrackedPose[] Body;
            internal uint Revision;
            // Delayed interactions must not cross a fall or disconnect, even
            // when the player is standing again before the callback resumes.
            internal uint InteractionRevision;
            internal PoseFrame Pose;
            internal long Seen;
            public HealthSnapshot State { get; internal set; }

            internal Member(float maximum)
            {
                Maximum = Health = maximum;
                State = new HealthSnapshot(0, maximum);
            }

            internal void Revive(bool nextStage = false)
            {
                Phase = Life.Standing;
                Health = nextStage ? Maximum * .3f : Math.Min(1f, Maximum);
                Body = null;
                Deadline = 0;
                Struck = false;
                Woken = 0;
            }

            // Left the raid, but still there to run it for the others.
            internal void Retire()
            {
                if (Phase == Life.Standing) InteractionRevision++;
                Phase = Life.Out;
                Health = 0;
                Body = null;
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
                if (Health == 0)
                {
                    Phase = Life.Down;
                    InteractionRevision++;
                }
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
                m.Revive(true);
                m.State = new HealthSnapshot(++m.Revision, m.Health);
            }
        }

        internal float TravelHealth(ulong id)
        {
            var member = members[id];
            if (member.Phase != Life.Standing || member.Health <= 0) throw new InvalidOperationException("Unavailable travel health.");
            return member.Health;
        }

        // A prepared panel can be cancelled before the native grinder finishes.
        // Validate all health values now, but leave the live Hub squad alone.
        internal sealed class TravelHealthBatch
        {
            private readonly (Member Player, uint Interaction, float Health)[] entries;
            private bool applied;

            internal TravelHealthBatch(Squad squad, ulong[] players, float[] health)
            {
                if (players == null || health == null || players.Length == 0 || players.Length != health.Length)
                    throw new InvalidOperationException("Missing travel health.");
                entries = new (Member,uint,float)[players.Length];
                var seen = new HashSet<ulong>();
                for (int i = 0; i < entries.Length; i++)
                {
                    if (!seen.Add(players[i]) || !squad.members.TryGetValue(players[i],out var member) ||
                        !(health[i] > 0 && health[i] <= member.Maximum))
                        throw new InvalidOperationException("Invalid travel health.");
                    entries[i] = (member,member.InteractionRevision,health[i]);
                }
                if (!Valid) throw new InvalidOperationException("Unavailable travel member.");
            }

            internal bool Valid
            {
                get
                {
                    if (applied) return false;
                    foreach (var entry in entries)
                        if (!entry.Player.Connected || entry.Player.Phase != Life.Standing ||
                            entry.Player.InteractionRevision != entry.Interaction) return false;
                    return true;
                }
            }

            internal void Apply()
            {
                if (!Valid) throw new InvalidOperationException("Stale travel health.");
                applied = true;
                foreach (var entry in entries)
                {
                    var member = entry.Player;
                    member.Health = entry.Health;
                    member.State = new HealthSnapshot(++member.Revision,entry.Health);
                }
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

        internal Member StandingMember(ulong id) =>
            members.TryGetValue(id, out var member) && member.Connected && member.Phase == Life.Standing ? member : null;

        public void Leave(ulong id)
        {
            var member = members[id];
            if (member.Connected) member.InteractionRevision++;
            member.Connected = false;
        }

        public void Track(ulong id, PoseFrame frame, long received)
        {
            var m = members[id];
            m.Pose = frame;
            m.Seen = received;
        }

        private static bool Touch(TrackedPose hand, TrackedPose head, TrackedPose[] body)
        {
            float x = hand.X - head.X, y = hand.Y - head.Y, z = hand.Z - head.Z;
            return x*x + y*y + z*z <= 2.25f && Reach(hand, body) <= Hold;
        }

        // How close a hand has to be to take hold of somebody, and to keep hold.
        // The shown body is wider than its four joints and has arms.
        internal const float Grab = .32f, Hold = .55f, Slip = 1f;

        // From a hand to the line through a fallen body.
        internal static float Reach(TrackedPose hand, TrackedPose[] body)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < body.Length; i++)
            {
                var a = body[i];
                var b = body[Math.Min(i + 1, body.Length - 1)];
                float x = b.X - a.X, y = b.Y - a.Y, z = b.Z - a.Z, length = x*x + y*y + z*z;
                float t = length < 1e-6f ? 0 : ((hand.X - a.X)*x + (hand.Y - a.Y)*y + (hand.Z - a.Z)*z) / length;
                t = Math.Max(0, Math.Min(1, t));
                x = hand.X - a.X - x*t; y = hand.Y - a.Y - y*t; z = hand.Z - a.Z - z*t;
                best = Math.Min(best, x*x + y*y + z*z);
            }
            return (float)Math.Sqrt(best);
        }

        private static bool Fresh(Member m, long now) =>
            m.Connected && m.Pose.Head.IsValid && now >= m.Seen && now - m.Seen <= 250;

        // A blow on a downed player by somebody who stands. True when it wakes them.
        internal bool Wake(ulong id, ulong by, float damage)
        {
            if (!(damage > 0) || StandingMember(by) == null || !members.TryGetValue(id, out var m) ||
                !m.Connected || m.Phase != Life.Down || m.Deadline == 0 || SameSide?.Invoke(id, by) == false) return false;
            m.Struck = true;
            m.Woken += (uint)(Math.Min(damage, HardestBlow) * 100);
            if (m.Woken < WakeFull) return false;
            m.Revive();
            return true;
        }

        // The player asked for a spawner. They start over with full health.
        internal bool Respawn(ulong id)
        {
            if (!Home || !members.TryGetValue(id, out var m) || !m.Connected || m.Phase != Life.Down) return false;
            m.Revive();
            m.Health = m.Maximum;
            return true;
        }

        // Out of the Hub everybody starts whole. From level to level health stays what it was.
        internal void FullHealth()
        {
            if (Wiped) return;
            foreach (var m in members.Values)
            {
                if (!m.Connected || m.Phase > Life.Down || m.Phase == Life.Standing && m.Health == m.Maximum) continue;
                if (m.Phase == Life.Down) m.Revive();
                m.Health = m.Maximum;
                m.State = new HealthSnapshot(++m.Revision, m.Health);
            }
        }

        // The level goes on at another PC. Nobody gets well by that.
        internal void Keep(ulong id, float health)
        {
            if (!members.TryGetValue(id, out var m) || m.Phase != Life.Standing) return;
            m.Health = Math.Max(1, Math.Min(m.Maximum, health));
            m.State = new HealthSnapshot(++m.Revision, m.Health);
        }

        // Every hand that holds on to a downed player.
        internal IEnumerable<(ulong By, Side Side, TrackedPose Hand, bool Strong)> Holders(ulong id, long now)
        {
            if (!members.TryGetValue(id, out var patient) || !patient.Connected || patient.Phase != Life.Down) yield break;
            foreach (var entry in members)
            {
                var helper = entry.Value;
                if (helper == patient || helper.Phase != Life.Standing || !Fresh(helper, now)) continue;
                var p = helper.Pose;
                if (!p.IsValid || p.Patient != id) continue;
                if (p.Rescues(Side.Left)) yield return (entry.Key, Side.Left, p.LeftHand, p.Strong);
                if (p.Rescues(Side.Right)) yield return (entry.Key, Side.Right, p.RightHand, p.Strong);
            }
        }

        // Taking hold needs a hand at the body and nothing in between.
        internal bool CanHold(ulong by, TrackedPose hand, TrackedPose[] body, Func<TrackedPose, TrackedPose, bool> clear)
        {
            var head = members[by].Pose.Head;
            if (body == null || !Touch(hand, head, body)) return false;
            if (clear == null) return true;
            foreach (var point in body) if (clear(head, point)) return true;
            return false;
        }

        private bool Helped(ulong id)
        {
            foreach (var other in members)
                if (other.Key != id && other.Value.Connected && other.Value.Phase == Life.Standing && SameSide(id, other.Key)) return true;
            return false;
        }

        public void Tick(long now, bool awaitingPeers = false)
        {
            bool any = false, standing = false;
            foreach (var m in members.Values)
            {
                if (!m.Connected) continue;
                any = true;
                standing |= m.Phase == Life.Standing;
            }
            Wiped |= any && !standing && !awaitingPeers && SameSide == null && !Home;
            foreach (var entry in members)
            {
                var m = entry.Value;
                uint remaining = 0, progress = 0;
                if (Wiped) m.Phase = Life.Wiped;
                if (m.Phase == Life.Down)
                {
                    if (m.Deadline == 0) m.Deadline = now + BleedMs;
                    if (Home && m.Deadline < now + BleedMs / 2) m.Deadline = now + BleedMs / 2;
                    if (SameSide != null && m.Deadline > now + AloneMs && !Helped(entry.Key)) m.Deadline = now + AloneMs;
                    if (m.Struck && m.Deadline < now + HelpMs) m.Deadline = now + HelpMs;
                    m.Struck = false;
                    if (now >= m.Deadline) m.Phase = Life.Out;
                    else
                    {
                        progress = Math.Min(m.Woken, WakeFull - 1);
                        remaining = (uint)(m.Deadline - now);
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
