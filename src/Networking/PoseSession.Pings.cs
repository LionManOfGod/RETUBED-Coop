using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] pingBuffer = new byte[WorldPing.Size];
        private readonly Dictionary<ulong, ActivePing> pings = new Dictionary<ulong, ActivePing>();
        public IReadOnlyDictionary<ulong, ActivePing> Pings => pings;
        public System.Func<ulong, bool> AllowPing { get; set; }
        private PoseFrame localFrame;
        private long lastPingAt = -WorldPing.Cooldown;
        private long lastRepeat;
        private WorldPing sentPing;
        private uint pingSequence;
        private bool awaitingPing;

        public bool Ping(PingKind kind, float x, float y, float z, long now)
        {
            var ping = new WorldPing(LocalId, unchecked(pingSequence + 1), PacketTime(now), x, y, z, kind);
            if (AllowPing != null && !AllowPing(LocalId)) return false;
            if (!ping.Valid || !localFrame.Head.IsValid || !ping.Near(localFrame.Head) ||
                now - lastPingAt < WorldPing.Cooldown) return false;
            sentPing = ping;
            pingSequence = ping.Sequence;
            lastPingAt = now;
            awaitingPing = host != null;
            if (host == null) pings[LocalId] = new ActivePing(ping, now);
            SendPing(ping);
            return true;
        }

        private void SendPing(WorldPing ping)
        {
            ping.Encode(pingBuffer, session, room);
            if (host == null)
            {
                foreach (var route in routes)
                    if (SameSquad(route.Key, ping.Player)) Send(pingBuffer, route.Value, WorldPing.Size);
            }
            else Send(pingBuffer, host, WorldPing.Size);
        }

        private bool ReceivePing(IPEndPoint source, int length, long now)
        {
            if (!WorldPing.TryDecode(incoming, length, session, room, out var ping)) return false;
            if (ping.Player == LocalId)
            {
                if (host == null || !awaitingPing || !ping.Equals(sentPing) || now - lastPingAt > 1000)
                    return false;
                awaitingPing = false;
            }
            else
            {
                if (!tracks.TryGetValue(ping.Player, out var track) ||
                    (track.LastPing.HasValue && unchecked((int)(ping.Sequence - track.LastPing.Value)) <= 0))
                    return false;
                int age = unchecked((int)(track.Latest.TimeMilliseconds - ping.TimeMilliseconds));
                if (age < -250 || age > 1000 || now - track.ReceivedAt > 500 ||
                    track.PredatesResume(ping.TimeMilliseconds)) return false;
                if (host == null)
                {
                    if (!routes[ping.Player].Equals(source) || !ping.Near(track.Latest.Head) ||
                        (AllowPing != null && !AllowPing(ping.Player)) ||
                        now - track.PingAt < WorldPing.Cooldown) return false;
                    SendPing(ping);
                }
                track.LastPing = ping.Sequence;
                track.PingAt = now;
                if (!Teammate(ping.Player)) return true;
            }
            pings[ping.Player] = new ActivePing(ping, now);
            return true;
        }

        private void TickPings(long now)
        {
            bool repeat = now - lastRepeat >= 125;
            if (repeat)
            {
                lastRepeat = now;
                if (awaitingPing && now - lastPingAt <= 500) SendPing(sentPing);
            }
            expired.Clear();
            foreach (var pair in pings)
            {
                long age = now - pair.Value.ReceivedAt;
                if (age >= WorldPing.Lifetime) expired.Add(pair.Key);
                else if (host == null && repeat && age > 0 && age <= 500) SendPing(pair.Value.Ping);
            }
            foreach (var id in expired) pings.Remove(id);
        }
    }
}
