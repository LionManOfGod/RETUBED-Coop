using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RetubedCoop
{
    // Native stations destroy the container after extraction. Keep a separate
    // atomic batch only when the normal account write failed.
    internal sealed class HostExtraction
    {
        private sealed class Batch
        {
            internal Guid Id;
            internal string[] Items;
            internal bool Durable;
        }

        private readonly CampaignAccount host;
        private readonly string folder;
        private readonly Queue<Batch> pending = new();
        private readonly Action<string> warn;
        private long retryAt;
        internal int Count => pending.Count;

        internal HostExtraction(string directory, CampaignAccount host, Action<string> warn)
        {
            this.host = host;
            this.warn = warn;
            folder = Path.Combine(directory, host.Owner.ToString("N") + ".extractions");
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder, "*.account"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
                    pending.Enqueue(new Batch { Id = id, Durable = true });
            Retry(0);
        }

        internal static bool SaveError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is InvalidDataException;

        internal void Defer(string[] items)
        {
            var batch = new Batch { Id = Guid.NewGuid(), Items = items };
            pending.Enqueue(batch);
            Persist(batch);
        }

        private void Persist(Batch batch)
        {
            try
            {
                var journal = new CampaignAccount(folder, batch.Id);
                if (!journal.Exists) journal.Save(0, batch.Items);
                batch.Durable = true;
            }
            catch (Exception e) when (SaveError(e))
            {
                warn($"Host extraction held in memory only. Keep the session open. {e.Message}");
            }
        }

        internal void Retry(long now)
        {
            if (pending.Count == 0 || now < retryAt) return;
            retryAt = now + 5000;
            int count = pending.Count;
            while (count-- > 0)
            {
                var batch = pending.Dequeue();
                if (!batch.Durable) Persist(batch);
                try
                {
                    string key = "host-extract/" + batch.Id.ToString("N");
                    if (!host.Paid(key))
                    {
                        var items = batch.Items ?? new CampaignAccount(folder, batch.Id).Stash.ToArray();
                        if (items.Length == 0) throw new InvalidDataException("Missing host extraction batch.");
                        host.Reward(key, 0, 0, 0, 0, 0, items);
                    }
                    // A crash or locked file here leaves a paid receipt for replay.
                    if (batch.Durable) File.Delete(Path.Combine(folder, batch.Id.ToString("N") + ".account"));
                }
                catch (Exception e) when (SaveError(e))
                {
                    pending.Enqueue(batch);
                    warn($"Host extraction recovery pending. {e.Message}");
                }
            }
        }
    }
}
