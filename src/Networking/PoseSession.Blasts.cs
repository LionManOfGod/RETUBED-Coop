using System;

namespace RetubedCoop
{
    internal enum BlastKind : uint { Force, Frag, Stun, Cryo, Volt, Chaff, Cleanse, Gravity }

    public sealed partial class PoseSession
    {
        internal event Action<BlastKind,uint,float,float,float> BlastReceived;
        private readonly byte[] blastPacket = new byte[56];
        private uint blastSequence, latestBlast, seenBlasts;

        internal void PublishBlast(BlastKind kind, uint prefab, float x, float y, float z)
        {
            if (host != null) return;
            PosePacket.WriteHeader(blastPacket,session,room,45,LocalId);
            PosePacket.Write(blastPacket,32,++blastSequence);
            PosePacket.Write(blastPacket,36,(uint)kind);
            PosePacket.WriteFloat(blastPacket,40,x);
            PosePacket.WriteFloat(blastPacket,44,y);
            PosePacket.WriteFloat(blastPacket,48,z);
            PosePacket.Write(blastPacket,52,prefab);
            Broadcast(blastPacket,0,blastPacket.Length);
            Broadcast(blastPacket,0,blastPacket.Length);
        }

        private bool ReceiveBlast(int length)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,45,blastPacket.Length,out _)) return false;
            uint seq = PosePacket.Read(incoming,32);
            var kind = (BlastKind)PosePacket.Read(incoming,36);
            float x = PosePacket.ReadFloat(incoming,40), y = PosePacket.ReadFloat(incoming,44), z = PosePacket.ReadFloat(incoming,48);
            if (kind > BlastKind.Gravity || !(Math.Abs(x) <= 10000 && Math.Abs(y) <= 10000 && Math.Abs(z) <= 10000)) return false;
            // Accept reordered bursts without replaying redundant copies.
            int delta = unchecked((int)(seq-latestBlast));
            if (seenBlasts == 0 || delta > 0)
            {
                seenBlasts = seenBlasts == 0 || delta >= 32 ? 1u : (seenBlasts << delta) | 1u;
                latestBlast = seq;
            }
            else
            {
                if (delta <= -32) return false;
                uint bit = 1u << -delta;
                if ((seenBlasts & bit) != 0) return true;
                seenBlasts |= bit;
            }
            BlastReceived?.Invoke(kind,PosePacket.Read(incoming,52),x,y,z);
            return true;
        }
    }
}
