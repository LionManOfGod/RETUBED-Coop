using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal sealed class Fallen
        {
            internal readonly TrackedPose[] Links = new TrackedPose[4];
            internal uint Sequence;
            internal long Received;
        }

        internal readonly Dictionary<ulong,Fallen> Bodies = new();
        private readonly byte[] bodyPacket = new byte[36 + 4*28];
        private uint bodySequence;

        internal void PublishBody(ulong id, TrackedPose[] links)
        {
            if (host != null) return;
            PosePacket.WriteHeader(bodyPacket, session, room, 44, id);
            PosePacket.Write(bodyPacket,32,++bodySequence);
            for (int i=0; i<4; i++) PosePacket.WritePose(bodyPacket,36+i*28,links[i]);
            // The fallen player sees their own body lying there too.
            Broadcast(bodyPacket, 0, bodyPacket.Length);
        }

        private bool ReceiveBody(int length, long now)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,44,bodyPacket.Length,out var id) ||
                (id == LocalId ? !LocalHealth.HasValue || LocalHealth.Value.Phase == Life.Standing :
                    !tracks.ContainsKey(id) || !healthStates.TryGetValue(id,out var state) || state.Phase == Life.Standing)) return false;
            uint sequence = PosePacket.Read(incoming,32);
            if (Bodies.TryGetValue(id,out var existing) && unchecked((int)(sequence-existing.Sequence)) <= 0) return false;
            var last = default(TrackedPose);
            for (int i=0; i<4; i++)
            {
                var point = PosePacket.ReadPose(incoming,36+i*28);
                if (!point.IsValid || (i != 0 && ItemLease.DistanceSquared(last,point) > 1f)) return false;
                last = point;
            }
            var body = existing ?? new Fallen();
            for (int i=0; i<4; i++) body.Links[i] = PosePacket.ReadPose(incoming,36+i*28);
            body.Sequence = sequence;
            body.Received = now;
            Bodies[id] = body;
            return true;
        }
    }
}
