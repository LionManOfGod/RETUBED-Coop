using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        public const int MaxWorldRequests = 64;
        private const int WorldRequestSize = 48;
        // The snapshot is borrowed and only valid during the callback.
        public event Action<WorldSnapshot> WorldReceived;
        // Player, requested object, or -1 when that player set off the alarm.
        public event Action<ulong,int,PoseFrame> WorldRequested;
        private readonly byte[] worldPacket = new byte[WorldSnapshot.MaxSize];
        private readonly byte[] worldRequest = new byte[WorldRequestSize + MaxWorldRequests*4];
        private readonly WorldSnapshot world = new WorldSnapshot();
        private uint worldSequence;
        private bool receivedWorld;

        public void PublishWorld(WorldSnapshot state)
        {
            if (host != null || !Playing || Sandbox || !state.Valid) return;
            PosePacket.WriteHeader(worldPacket,session,room,67,LocalId);
            PosePacket.Write(worldPacket,32,++worldSequence);
            Broadcast(worldPacket,0,state.Encode(worldPacket));
        }

        // Breaking something twice is harmless, and each alarm carries its own token.
        // The caller repeats this until the host's snapshot shows the result.
        public bool RequestWorld(IReadOnlyList<int> objects, uint alarm)
        {
            int count = Math.Min(objects.Count,MaxWorldRequests);
            if (host == null || !Playing || Sandbox || count == 0 && alarm == 0 || !CanInteract(LocalId) ||
                !localFrame.Head.IsValid) return false;
            PosePacket.WriteHeader(worldRequest,session,room,68,LocalId);
            PosePacket.Write(worldRequest,32,localFrame.TimeMilliseconds);
            PosePacket.Write(worldRequest,36,LocalHealth?.Revision ?? 0);
            PosePacket.Write(worldRequest,40,alarm);
            PosePacket.Write(worldRequest,44,(uint)count);
            for (int i = 0; i < count; i++) PosePacket.Write(worldRequest,WorldRequestSize+i*4,(uint)objects[i]);
            Send(worldRequest,host,WorldRequestSize+count*4);
            return true;
        }

        private bool ReceiveWorld(IPEndPoint source, int length, long now)
        {
            if (!Playing || Sandbox) return false;
            if (host != null)
            {
                if (!PosePacket.ReadHeader(incoming,length,session,room,67,length,out var owner) || owner != leader ||
                    length < WorldSnapshot.Header) return false;
                uint sequence = PosePacket.Read(incoming,32);
                if (receivedWorld && unchecked((int)(sequence-worldSequence)) <= 0) return false;
                if (!world.Decode(incoming,length)) return false;
                receivedWorld = true;
                worldSequence = sequence;
                WorldReceived?.Invoke(world);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming,length,session,room,68,length,out var player) || length < WorldRequestSize ||
                !routes.TryGetValue(player,out var route) || !route.Equals(source)) return false;
            var track = tracks[player];
            uint stamp = PosePacket.Read(incoming,32);
            uint alarm = PosePacket.Read(incoming,40), count = PosePacket.Read(incoming,44);
            int age = unchecked((int)(track.Latest.TimeMilliseconds-stamp));
            if (count > MaxWorldRequests || length != WorldRequestSize+count*4 || age < -100 || age > 450) return false;
            for (int i = 0; i < count; i++)
                if (PosePacket.Read(incoming,WorldRequestSize+i*4) >= WorldSnapshot.MaxFlags) return false;
            if (now-track.ReceivedAt > 250 || track.PredatesResume(stamp) ||
                !track.AllowsInput(stamp,PosePacket.Read(incoming,36)) || !CanInteract(player)) return false;
            for (int i = 0; i < count; i++)
                WorldRequested?.Invoke(player,(int)PosePacket.Read(incoming,WorldRequestSize+i*4),track.Latest);
            if (alarm != 0 && alarm != track.LastAlarm)
            {
                track.LastAlarm = alarm;
                WorldRequested?.Invoke(player,-1,track.Latest);
            }
            return true;
        }
    }
}
