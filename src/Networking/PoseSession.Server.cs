using System;
using System.Net;

namespace RetubedCoop
{
    // A room whose host nobody plays. The host stays connected like any other and is not shown,
    // and whoever pulls a lever asks it to start that level for everybody.
    public sealed partial class PoseSession
    {
        internal enum Lever : uint { Campaign = 1, Raid, Range, Continue, Match, Remove }
        internal readonly struct LeverPull
        {
            internal readonly Lever Kind;
            internal readonly uint A, B, C;
            internal LeverPull(Lever kind, uint a, uint b = 0, uint c = 0) { Kind = kind; A = a; B = b; C = c; }
        }
        private const byte LeverPacket = 102;
        private const int LeverSize = 52;
        private uint leverSequence = (uint)Environment.TickCount;

        internal bool Server { get; private set; }
        internal void BeServer() { if (host == null) Server = true; }
        internal bool IsServer(ulong id) => Server && id != 0 && id == (host == null ? LocalId : HostId);
        // Players beside this one, players in all, and how many fit.
        internal int Others => tracks.Count - (host != null && Server && tracks.ContainsKey(HostId) ? 1 : 0);
        internal int People => Others + (host == null && Server ? 0 : 1);
        internal int Seats => Server ? MaxPeers : MaxPeers + 1;

        // Host: a player pulled a lever.
        internal event Action<ulong, LeverPull> LeverPulled;

        internal void PullLever(LeverPull pull)
        {
            if (!MayPull) return;
            var data = new byte[LeverSize];
            PosePacket.WriteHeader(data, session, room, LeverPacket, LocalId);
            PosePacket.Write(data, 32, ++leverSequence);
            PosePacket.Write(data, 36, (uint)pull.Kind);
            PosePacket.Write(data, 40, pull.A);
            PosePacket.Write(data, 44, pull.B);
            PosePacket.Write(data, 48, pull.C);
            Tell(data, data.Length, 0, true);
        }

        private bool ReceiveLever(IPEndPoint source, int length)
        {
            if (host != null || !PosePacket.ReadHeader(incoming, length, session, room, LeverPacket, LeverSize, out ulong player) ||
                !ShirtSender(source, player) || !tracks.ContainsKey(player) || !Server && player != LeaderId) return false;
            uint kind = PosePacket.Read(incoming, 36);
            if (kind < (uint)Lever.Campaign || kind > (uint)Lever.Remove) return false;
            if (!Fresh(player, LeverPacket, PosePacket.Read(incoming, 32))) return true;
            LeverPulled?.Invoke(player, new LeverPull((Lever)kind, PosePacket.Read(incoming, 40), PosePacket.Read(incoming, 44), PosePacket.Read(incoming, 48)));
            return true;
        }
    }
}
