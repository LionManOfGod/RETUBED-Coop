using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] spawnRequest = new byte[52];
        private readonly byte[] spawnReply = new byte[40];
        private readonly Dictionary<ulong, (uint Sequence, long At, bool Accepted)> spawnHistory =
            new Dictionary<ulong, (uint, long, bool)>();
        private long spawnUntil, spawnRetry, spawnCooldown;
        private uint spawnSequence;
        public Func<ulong, PoseFrame, uint, uint, int, bool> SpawnRequested;
        public bool? SpawnAccepted { get; private set; }

        public bool RequestSpawn(uint device, uint content, int count, long now)
        {
            if (!Sandbox || !Playing || host == null || device == 0 || content == 0 ||
                (count != 1 && count != 8) || !localFrame.Head.IsValid || now < spawnUntil || now < spawnCooldown)
                return false;
            PosePacket.WriteHeader(spawnRequest, session, room, 30, LocalId);
            PosePacket.Write(spawnRequest, 32, ++spawnSequence);
            PosePacket.Write(spawnRequest, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(spawnRequest, 40, device);
            PosePacket.Write(spawnRequest, 44, content);
            PosePacket.Write(spawnRequest, 48, (uint)count);
            SpawnAccepted = null;
            spawnCooldown = now + 200;
            spawnUntil = now + 800;
            spawnRetry = now;
            RetrySpawn(now);
            return true;
        }

        private void RetrySpawn(long now)
        {
            if (spawnUntil == 0 || !Playing) return;
            if (now >= spawnUntil)
            {
                spawnUntil = 0;
                SpawnAccepted = false;
                return;
            }
            if (now < spawnRetry) return;
            Send(spawnRequest, host, spawnRequest.Length);
            spawnRetry = now + 100;
        }

        private bool ReceiveSpawn(IPEndPoint source, int length, long now)
        {
            if (!Sandbox || !Playing) return false;
            if (host != null)
            {
                if (spawnUntil == 0 || !PosePacket.ReadHeader(incoming, length, session, room, 31,
                    spawnReply.Length, out var sender) || sender != leader ||
                    PosePacket.Read(incoming, 32) != spawnSequence || PosePacket.Read(incoming, 36) > 1) return false;
                spawnUntil = 0;
                SpawnAccepted = PosePacket.Read(incoming, 36) == 1;
                return true;
            }
            if (!PosePacket.ReadHeader(incoming, length, session, room, 30, spawnRequest.Length, out var id) ||
                !routes.TryGetValue(id, out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 350) return false;
            uint seq = PosePacket.Read(incoming, 32);
            uint device = PosePacket.Read(incoming, 40);
            uint content = PosePacket.Read(incoming, 44);
            uint count = PosePacket.Read(incoming, 48);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - PosePacket.Read(incoming, 36)));
            if (device == 0 || content == 0 || (count != 1 && count != 8) || age < -120 || age > 900) return false;
            bool known = spawnHistory.TryGetValue(id, out var prior);
            if (!known || seq != prior.Sequence)
            {
                if (known && (unchecked((int)(seq - prior.Sequence)) <= 0 || now - prior.At < 160)) return false;
                bool accepted = SpawnRequested?.Invoke(id, track.Latest, device, content, (int)count) == true;
                spawnHistory[id] = prior = (seq, now, accepted);
            }
            PosePacket.WriteHeader(spawnReply, session, room, 31, LocalId);
            PosePacket.Write(spawnReply, 32, seq);
            PosePacket.Write(spawnReply, 36, prior.Accepted ? 1u : 0u);
            Send(spawnReply, source, spawnReply.Length);
            return true;
        }
    }
}
