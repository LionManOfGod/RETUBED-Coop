using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] lookBuffer = new byte[Appearance.MaxSize];
        private readonly Dictionary<ulong, Appearance> looks = new Dictionary<ulong, Appearance>();
        public IReadOnlyDictionary<ulong, Appearance> Looks => looks;

        public void PublishLook(Appearance look, int part)
        {
            if (Returning || (CampaignSeed.HasValue && !Playing) || !localFrame.Head.IsValid) return;
            int n = look.Encode(lookBuffer, session, room, LocalId, part, localFrame.TimeMilliseconds);
            if (host == null) Broadcast(lookBuffer, 0, n);
            else Send(lookBuffer, host, n);
        }

        private bool ReceiveLook(IPEndPoint source, int length, long now)
        {
            if (length < Appearance.Header || length > Appearance.MaxSize ||
                !PosePacket.ReadHeader(incoming, length, session, room, incoming[3], length, out var id) ||
                id == LocalId || !tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 500 ||
                (host == null && !routes[id].Equals(source))) return false;
            int age = unchecked((int)(track.Latest.TimeMilliseconds - PosePacket.Read(incoming, 36)));
            if (age < -200 || age > 750) return false;
            if (!looks.TryGetValue(id, out var look)) looks.Add(id, look = new Appearance());
            if (!look.Accept(incoming, length, incoming[3] - 27, now)) return false;
            if (host == null) Broadcast(incoming, id, length);
            return true;
        }
    }
}
