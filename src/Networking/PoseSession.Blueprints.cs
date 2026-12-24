using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Blueprints that a player uploaded or shares. Learning one twice changes nothing.
        internal const int MaxBlueprints = 256;
        internal event Action<ulong,uint[]> BlueprintsReceived;
        private uint blueprintSequence = (uint)Environment.TickCount;

        internal bool PublishBlueprints(IReadOnlyList<uint> items)
        {
            if (LocalId == 0 || tracks.Count == 0 || items == null || items.Count == 0) return false;
            for (int from = 0; from < items.Count; from += MaxBlueprints)
            {
                int count = Math.Min(MaxBlueprints, items.Count - from);
                var data = new byte[40 + count*4];
                PosePacket.WriteHeader(data,session,room,83,LocalId);
                PosePacket.Write(data,32,++blueprintSequence);
                PosePacket.Write(data,36,(uint)count);
                for (int i = 0; i < count; i++) PosePacket.Write(data,40+i*4,items[from+i]);
                Tell(data,data.Length,0,true);
            }
            return true;
        }

        private bool ReceiveBlueprints(IPEndPoint source, int length)
        {
            if (length < 44 || !PosePacket.ReadHeader(incoming,length,session,room,83,length,out ulong player) || player == LocalId ||
                host == null && (!routes.TryGetValue(player,out var route) || !route.Equals(source))) return false;
            uint count = PosePacket.Read(incoming,36);
            if (count == 0 || count > MaxBlueprints || length != 40 + count*4) return false;
            if (!Fresh(player,83,PosePacket.Read(incoming,32))) return true;
            var items = new uint[count];
            for (int i = 0; i < count; i++) items[i] = PosePacket.Read(incoming,40+i*4);
            BlueprintsReceived?.Invoke(player,items);
            if (host != null) return true;
            var data = new byte[length];
            Buffer.BlockCopy(incoming,0,data,0,length);
            Tell(data,length,player,true);
            return true;
        }
    }
}
