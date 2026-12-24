using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal event Action<ulong,Strike> StrikeReceived;
        private readonly byte[] strikePacket = new byte[Strike.Size];
        private readonly Dictionary<ulong,EventWindow> strikeWindows = new Dictionary<ulong,EventWindow>();
        private readonly List<(byte[] Data, int Left)> strikes = new List<(byte[],int)>();
        private uint strikeSequence = (uint)Environment.TickCount;
        private long nextStrike;

        // Sent three times over 60 ms. A swing must not vanish with one lost datagram.
        internal bool ReportStrike(Strike strike)
        {
            if (host == null || !strike.Valid || strikes.Count >= 32) return false;
            var data = new byte[Strike.Size];
            PosePacket.WriteHeader(data,session,room,75,LocalId);
            strike.Write(data,++strikeSequence);
            Send(data,host,data.Length);
            // The next one replaces a steady push that got lost.
            if (strike.Kind != StrikeKind.Lean) strikes.Add((data,2));
            return true;
        }

        private void RetryStrikes(long now)
        {
            if (strikes.Count == 0 || now < nextStrike) return;
            nextStrike = now+30;
            for (int i = strikes.Count-1; i >= 0; i--)
            {
                var entry = strikes[i];
                Send(entry.Data,host,entry.Data.Length);
                if (--entry.Left == 0) strikes.RemoveAt(i); else strikes[i] = entry;
            }
        }

        private bool ReceiveStrike(IPEndPoint source, int length)
        {
            if (host != null || !PosePacket.ReadHeader(incoming,length,session,room,75,Strike.Size,out ulong player) ||
                !routes.TryGetValue(player,out var route) || !route.Equals(source)) return false;
            var strike = Strike.Read(incoming);
            if (!strike.Valid) return false;
            if (!strikeWindows.TryGetValue(player,out var window)) strikeWindows.Add(player,window = new EventWindow());
            if (!window.Admit(PosePacket.Read(incoming,32))) return true;
            StrikeReceived?.Invoke(player,strike);
            return true;
        }
    }
}
