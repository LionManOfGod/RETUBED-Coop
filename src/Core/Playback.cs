using System;

namespace RetubedCoop
{
    // Shows what another PC sent on that PC's own clock, a little late. Packets that come unevenly or
    // out of order then still make an even movement. The delay follows how uneven they are.
    internal sealed class Playback
    {
        internal const double MaxDelay = 140;
        private bool started;
        private uint last;
        private long newest;
        private double way, spread, gap, delay, heard, asked, shown;

        internal double Delay => delay;
        // The moment on the sender's clock that was last shown. 0 before that.
        internal uint Shown => started && asked > 0 ? unchecked(last + (uint)(int)(shown - newest)) : 0;

        // The same moment as this stamp, on the clock that Observe answers with.
        internal long Time(uint stamp) => newest + unchecked((int)(stamp - last));

        internal long Observe(uint stamp, double now)
        {
            int step = started ? unchecked((int)(stamp - last)) : 0;
            if (!started || Math.Abs((long)step) > 5000)
            {
                started = true;
                last = stamp;
                newest += 100000;
                way = now;
                spread = asked = delay = 0;
                gap = 33;
                shown = double.MinValue;
                heard = now;
                way -= newest;
                return newest;
            }
            long time = newest + step;
            if (step > 0)
            {
                if (step < 120) gap += (step - gap) * .1;
                last = stamp;
                newest = time;
            }
            double passed = Math.Max(0, now - heard), offset = now - time;
            // The quickest packets show the difference between the clocks. Clocks drift and routes change.
            way = Math.Min(way + passed * .005, offset);
            spread = Math.Max(offset - way, spread * Math.Exp(-passed / 4000));
            heard = now;
            return time;
        }

        internal double At(double now)
        {
            double wanted = Math.Min(MaxDelay, Math.Max(20, gap * 1.2 + spread));
            if (asked == 0) delay = wanted;
            else
            {
                double passed = Math.Max(0, now - asked);
                delay += Math.Max(-.05 * passed, Math.Min(.1 * passed, wanted - delay));
            }
            asked = now;
            return shown = Math.Max(shown, now - way - delay);
        }
    }

    // The last few places of some things that move together.
    internal sealed class Motion
    {
        private const int Size = 16, FarthestGap = 1000;
        private const float Jump = 1.5f;
        private readonly long[] times = new long[Size];
        private readonly TrackedPose[][] places = new TrackedPose[Size][];
        private int count, next;

        internal Motion(int things) { for (int i = 0; i < Size; i++) places[i] = new TrackedPose[things]; }

        internal void Clear() => count = 0;
        // Fill this in for a newer time than the last one. Null: it is not newer.
        internal TrackedPose[] Add(long time)
        {
            if (count > 0)
            {
                long before = times[(next + Size - 1) % Size];
                // The clock started again.
                if (time < before - 5000 || time > before + 60000) count = 0;
                else if (time <= before) return null;
            }
            times[next] = time;
            var place = places[next];
            next = (next + 1) % Size;
            if (count < Size) count++;
            return place;
        }

        internal bool Sample(double time, TrackedPose[] into)
        {
            if (count == 0) return false;
            int newer = (next + Size - 1) % Size;
            for (int i = 1; i < count && times[newer] > time; i++)
            {
                int older = (newer + Size - 1) % Size;
                if (times[older] <= time)
                {
                    double length = times[newer] - times[older];
                    float part = length > FarthestGap ? 0 : (float)((time - times[older]) / length);
                    for (int n = 0; n < into.Length; n++) into[n] = Between(places[older][n], places[newer][n], part);
                    return true;
                }
                newer = older;
            }
            Array.Copy(places[newer], into, into.Length);
            return true;
        }

        private static TrackedPose Between(TrackedPose a, TrackedPose b, float part)
        {
            if (!a.IsValid || !b.IsValid) return b;
            float x = b.X - a.X, y = b.Y - a.Y, z = b.Z - a.Z;
            if (x * x + y * y + z * z > Jump * Jump) return a;
            float sign = a.Qx * b.Qx + a.Qy * b.Qy + a.Qz * b.Qz + a.Qw * b.Qw < 0 ? -part : part, rest = 1 - part;
            float qx = a.Qx * rest + b.Qx * sign, qy = a.Qy * rest + b.Qy * sign, qz = a.Qz * rest + b.Qz * sign, qw = a.Qw * rest + b.Qw * sign;
            float size = (float)Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            return new TrackedPose(a.X + x * part, a.Y + y * part, a.Z + z * part, qx / size, qy / size, qz / size, qw / size);
        }
    }

    // Host: something that keeps still is told less often. The last state still arrives if a packet is lost.
    internal sealed class Pace
    {
        internal const int StillMs = 250;
        private readonly TrackedPose[] sent;
        private long at = long.MinValue / 2;
        private int mark;

        internal Pace(int things) { sent = new TrackedPose[things]; }

        // The mark stands for everything that is not a place.
        internal bool Due(long now, TrackedPose[] places, int mark)
        {
            if (now - at < StillMs && mark == this.mark && Still(places)) return false;
            at = now;
            this.mark = mark;
            Array.Copy(places, sent, sent.Length);
            return true;
        }

        private bool Still(TrackedPose[] places)
        {
            for (int i = 0; i < sent.Length; i++)
            {
                TrackedPose a = sent[i], b = places[i];
                float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
                if (x * x + y * y + z * z > .005f * .005f || Math.Abs(a.Qx * b.Qx + a.Qy * b.Qy + a.Qz * b.Qz + a.Qw * b.Qw) < .99995f) return false;
            }
            return true;
        }
    }

    // Host: a guest aims at what it sees, which is a moment old. The shot is moved to the side by as much as
    // the enemy it was aimed at has moved since.
    internal static class Rewind
    {
        internal const int Oldest = 500;
        private const float Close = .35f, Farthest = 1.5f;

        // How far the line passes from this body, or infinity.
        internal static float Miss(TrackedPose from, float dx, float dy, float dz, TrackedPose[] body, out int part, out float along)
        {
            float best = float.PositiveInfinity;
            part = 0;
            along = 0;
            for (int i = 0; i < body.Length; i++)
                for (int half = 0; half < (i + 1 < body.Length ? 2 : 1); half++)
                {
                    float x = body[i].X, y = body[i].Y, z = body[i].Z;
                    if (half == 1) { x = (x + body[i + 1].X) / 2; y = (y + body[i + 1].Y) / 2; z = (z + body[i + 1].Z) / 2; }
                    x -= from.X; y -= from.Y; z -= from.Z;
                    float t = x * dx + y * dy + z * dz;
                    if (t <= 0) continue;
                    x -= dx * t; y -= dy * t; z -= dz * t;
                    float miss = (float)Math.Sqrt(x * x + y * y + z * z);
                    if (miss >= best) continue;
                    best = miss;
                    part = i;
                    along = t;
                }
            return best <= Close ? best : float.PositiveInfinity;
        }

        // A player is a line from the head down to the knees.
        internal static float MissPlayer(TrackedPose from, float dx, float dy, float dz, TrackedPose head, TrackedPose[] body, out float along)
        {
            for (int i = 0; i < body.Length; i++) body[i] = new TrackedPose(head.X, head.Y - .35f * i, head.Z, head.Qx, head.Qy, head.Qz, head.Qw);
            return Miss(from, dx, dy, dz, body, out _, out along);
        }

        // The sideways part of the way from then to now.
        internal static (float X, float Y, float Z) Shift(TrackedPose then, TrackedPose now, float dx, float dy, float dz)
        {
            float x = now.X - then.X, y = now.Y - then.Y, z = now.Z - then.Z;
            if (x * x + y * y + z * z > Farthest * Farthest) return default;
            float t = x * dx + y * dy + z * dz;
            return (x - dx * t, y - dy * t, z - dz * t);
        }
    }
}
