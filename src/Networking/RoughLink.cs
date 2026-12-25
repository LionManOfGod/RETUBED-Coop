using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;

namespace RetubedCoop
{
    // For trials: a bad connection. Each packet that arrives is late by a different time, or lost.
    // RETUBED_COOP_TRIAL_NET is "delay ms, jitter ms, loss percent" for each direction.
    internal sealed class RoughLink : IDatagramLink
    {
        private readonly struct Late
        {
            internal readonly long Due;
            internal readonly byte[] Data;
            internal readonly IPEndPoint Source;
            internal Late(long due, byte[] data, IPEndPoint source) { Due = due; Data = data; Source = source; }
        }

        private readonly IDatagramLink inner;
        private readonly int delay, jitter, loss;
        private readonly Random random = new Random(1);
        private readonly List<Late> waiting = new List<Late>();
        private readonly byte[] buffer = new byte[4096];
        private readonly Func<long> clock;

        internal RoughLink(IDatagramLink inner, int delay, int jitter, int loss, Func<long> clock = null)
        {
            this.inner = inner;
            this.delay = delay;
            this.jitter = jitter;
            this.loss = loss;
            this.clock = clock ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);
        }

        // The link itself without the setting.
        internal static IDatagramLink Wrap(IDatagramLink link)
        {
            var parts = (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_NET") ?? "").Split(',');
            return parts.Length == 3 && int.TryParse(parts[0], out int delay) && int.TryParse(parts[1], out int jitter) && int.TryParse(parts[2], out int loss)
                ? new RoughLink(link, delay, jitter, loss) : link;
        }

        public IPEndPoint Local => inner.Local;
        public bool TrySend(byte[] data, int length, IPEndPoint target) => inner.TrySend(data, length, target);

        public Arrival Take(byte[] into, out int length, out IPEndPoint source)
        {
            long now = clock();
            Arrival arrival;
            while ((arrival = inner.Take(buffer, out int size, out var from)) != Arrival.None)
            {
                if (arrival == Arrival.Dropped || random.Next(100) < loss) continue;
                var data = new byte[size];
                Array.Copy(buffer, data, size);
                waiting.Add(new Late(now + delay + random.Next(jitter + 1), data, from));
            }
            int first = -1;
            for (int i = 0; i < waiting.Count; i++)
                if (waiting[i].Due <= now && (first < 0 || waiting[i].Due < waiting[first].Due)) first = i;
            length = 0;
            source = null;
            if (first < 0) return Arrival.None;
            var late = waiting[first];
            waiting.RemoveAt(first);
            length = late.Data.Length;
            source = late.Source;
            Array.Copy(late.Data, into, length);
            return Arrival.Packet;
        }

        public IDatagramLink Reopen() => inner.Reopen() is { } again ? new RoughLink(again, delay, jitter, loss, clock) : null;
        public void Dispose() => inner.Dispose();
    }
}
