using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal event Action<uint,uint,TrackedPose> DroneReceived;
        private readonly byte[] dronePacket = new byte[44+PosePacket.WorldPose];
        private readonly Dictionary<uint,(uint Sequence,uint Content)> droneStates = new();
        private uint droneSequence;

        internal void PublishDrone(uint id,uint content,TrackedPose pose)
        {
            if (host != null || !Playing || Sandbox || id == 0 || !pose.IsValid) return;
            PosePacket.WriteHeader(dronePacket,session,room,63,LocalId);
            PosePacket.Write(dronePacket,32,++droneSequence);
            PosePacket.Write(dronePacket,36,id);
            PosePacket.Write(dronePacket,40,content);
            PosePacket.WriteWorldPose(dronePacket,44,pose);
            Broadcast(dronePacket,0,dronePacket.Length);
            if (content == 0) Broadcast(dronePacket,0,dronePacket.Length);
        }

        private bool ReceiveDrone(int length)
        {
            if (host == null || !Playing || Sandbox ||
                !PosePacket.ReadHeader(incoming,length,session,room,63,dronePacket.Length,out var sender) ||
                sender != leader) return false;
            uint seq = PosePacket.Read(incoming,32), id = PosePacket.Read(incoming,36), content = PosePacket.Read(incoming,40);
            var pose = PosePacket.ReadWorldPose(incoming,44);
            if (id == 0 || !pose.IsValid) return false;
            // Actor IDs are single-use within a facility. A delayed movement
            // update must never recreate a destroyed drone.
            if (droneStates.TryGetValue(id,out var prior))
            {
                if (prior.Content == 0 || unchecked((int)(seq-prior.Sequence)) <= 0) return true;
                if (content != 0 && content != prior.Content) return false;
            }
            droneStates[id] = (seq,content);
            DroneReceived?.Invoke(id,content,pose);
            return true;
        }
    }
}
