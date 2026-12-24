using System.Collections.Generic;

namespace RetubedCoop
{
    // Where the host's Hub characters stand and how they move. Newest wins.
    internal sealed class ActorTrack
    {
        internal uint Sequence;
        internal long ReceivedAt;
        internal readonly TrackedPose[] Links = new TrackedPose[EnemySnapshot.LinkCount];
    }

    public sealed partial class PoseSession
    {
        internal const int MaxActors = 24, ActorSize = 44 + EnemySnapshot.LinkCount * 28;
        internal readonly Dictionary<ulong,ActorTrack> Actors = new Dictionary<ulong,ActorTrack>();
        private readonly byte[] actorPacket = new byte[ActorSize];
        private uint actorSequence;

        internal void PublishActor(ulong id, TrackedPose[] links)
        {
            if (host != null || id == 0) return;
            foreach (var link in links) if (!link.IsValid) return;
            PosePacket.WriteHeader(actorPacket,session,room,77,LocalId);
            PosePacket.Write(actorPacket,32,++actorSequence);
            System.BitConverter.GetBytes(id).CopyTo(actorPacket,36);
            for (int i = 0; i < links.Length; i++) PosePacket.WritePose(actorPacket,44+i*28,links[i]);
            Broadcast(actorPacket,0,ActorSize);
        }

        private bool ReceiveActor(int length, long now)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,77,ActorSize,out _)) return false;
            ulong id = System.BitConverter.ToUInt64(incoming,36);
            uint sequence = PosePacket.Read(incoming,32);
            if (id == 0) return false;
            if (!Actors.TryGetValue(id,out var actor))
            {
                if (Actors.Count >= MaxActors) return false;
                actor = new ActorTrack { Sequence = sequence-1 };
            }
            if (unchecked((int)(sequence-actor.Sequence)) <= 0) return true;
            var links = new TrackedPose[EnemySnapshot.LinkCount];
            for (int i = 0; i < links.Length; i++) if (!(links[i] = PosePacket.ReadPose(incoming,44+i*28)).IsValid) return false;
            links.CopyTo(actor.Links,0);
            actor.Sequence = sequence;
            actor.ReceivedAt = now;
            Actors[id] = actor;
            return true;
        }
    }
}
