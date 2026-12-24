using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Who struck, and what it did to this player.
        internal event Action<ulong,Knock> Knocked;
        private uint knockSequence = (uint)Environment.TickCount;

        internal bool PublishKnock(Knock knock)
        {
            if (LocalId == 0 || !knock.Valid || host == null && !routes.ContainsKey(knock.Victim)) return false;
            var data = new byte[Knock.Size];
            PosePacket.WriteHeader(data,session,room,79,LocalId);
            knock.Write(data,++knockSequence);
            Tell(data,data.Length,0,true);
            return true;
        }

        private bool ReceiveKnock(IPEndPoint source, int length)
        {
            if (!PosePacket.ReadHeader(incoming,length,session,room,79,Knock.Size,out ulong player) || player == LocalId ||
                host == null && (!routes.TryGetValue(player,out var route) || !route.Equals(source))) return false;
            var knock = Knock.Read(incoming);
            if (!knock.Valid || host == null && knock.Kind == KnockKind.Enemy) return false;
            if (!Fresh(player,79,PosePacket.Read(incoming,32))) return true;
            if (knock.Victim == LocalId || host == null && knock.Kind == KnockKind.Hurt) { Knocked?.Invoke(player,knock); return true; }
            if (host != null || !routes.ContainsKey(knock.Victim)) return true;
            // The host counts what wakes somebody, and they hear it land.
            if (knock.Kind == KnockKind.Wake) Knocked?.Invoke(player,knock);
            var data = new byte[length];
            Buffer.BlockCopy(incoming,0,data,0,length);
            Tell(data,length,player,true);
            return true;
        }
    }
}
