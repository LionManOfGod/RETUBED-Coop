using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public readonly struct Resources3
    {
        public readonly int Meat, Metal, Mustard;
        public Resources3(int meat, int metal, int mustard)
        {
            Meat = meat;
            Metal = metal;
            Mustard = mustard;
        }

        public bool Valid => Meat >= 0 && Meat <= 5000 && Metal >= 0 && Metal <= 5000 &&
            Mustard >= 0 && Mustard <= 5000;
        public bool Fits(Resources3 available) => Valid && Meat <= available.Meat &&
            Metal <= available.Metal && Mustard <= available.Mustard;
        public bool Any => Meat >= 200 || Metal >= 200 || Mustard >= 200;

        internal void Write(byte[] packet, int at)
        {
            PosePacket.Write(packet, at, (uint)Meat);
            PosePacket.Write(packet, at + 4, (uint)Metal);
            PosePacket.Write(packet, at + 8, (uint)Mustard);
        }

        internal static Resources3 Read(byte[] bytes, int at) => new Resources3(
            unchecked((int)PosePacket.Read(bytes, at)), unchecked((int)PosePacket.Read(bytes, at + 4)),
            unchecked((int)PosePacket.Read(bytes, at + 8)));
    }

    public enum ResourceAction : uint { None, Open, Recycle, Dispense, Denied, Spend }

    public sealed partial class PoseSession
    {
        private const int ResourceSize = 64;
        private readonly byte[] resourceRequest = new byte[ResourceSize], resourceStatus = new byte[ResourceSize];
        private uint requestId, statusId;
        private bool statusSeen;
        private long retryResources;
        private sealed class Response
        {
            public uint Id;
            public long LastAction = -350;
            public ResourceAction Action;
        }

        private readonly Dictionary<ulong, Response> responses = new Dictionary<ulong, Response>();
        public Resources3 Pool { get; private set; }
        public ResourceAction Waiting { get; private set; }
        // What the host said to the last request.
        internal ResourceAction Answer { get; private set; }
        // Host: what this player's squad has, when squads do not share.
        internal Func<ulong, Resources3> PoolOf;
        public event Action<uint, uint> MachineStatus;
        public Func<ulong, uint, ResourceAction, Resources3, PoseFrame, bool> ResourceHandler;

        public bool RequestResources(uint machine, ResourceAction action, Resources3 amount, long now)
        {
            if (host == null || Sandbox || !Playing || !CanInteract(LocalId) || (Waiting != ResourceAction.None && Waiting != ResourceAction.Open) || machine == 0 ||
                action < ResourceAction.Open || action > ResourceAction.Spend || action == ResourceAction.Denied || !amount.Valid ||
                (action == ResourceAction.Dispense && !amount.Any)) return false;
            Waiting = action;
            PosePacket.WriteHeader(resourceRequest, session, room, 14, LocalId);
            PosePacket.Write(resourceRequest, 32, ++requestId);
            PosePacket.Write(resourceRequest, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(resourceRequest, 40, machine);
            PosePacket.Write(resourceRequest, 44, (uint)action);
            amount.Write(resourceRequest, 48);
            PosePacket.Write(resourceRequest, 60, LocalHealth?.Revision ?? 0);
            retryResources = now;
            RetryResources(now);
            return true;
        }

        private void RetryResources(long now)
        {
            if (Waiting == ResourceAction.None) return;
            if (!CanInteract(LocalId)) { Waiting = ResourceAction.None; return; }
            if (now < retryResources) return;
            Send(resourceRequest, host, ResourceSize);
            retryResources = now + 150;
        }

        public void PublishResources(Resources3 total, uint machine, uint status)
        {
            if (host != null || Sandbox || !Playing || !total.Valid) return;
            Pool = total;
            ++statusId;
            foreach (var route in routes)
            {
                responses.TryGetValue(route.Key, out var result);
                PosePacket.WriteHeader(resourceStatus, session, room, 15, route.Key);
                PosePacket.Write(resourceStatus, 32, statusId);
                PosePacket.Write(resourceStatus, 36, result?.Id ?? 0);
                PosePacket.Write(resourceStatus, 40, machine);
                PosePacket.Write(resourceStatus, 60, status);
                PosePacket.Write(resourceStatus, 44, (uint)(result?.Action ?? ResourceAction.None));
                var share = PoolOf?.Invoke(route.Key) ?? total;
                (share.Valid ? share : default).Write(resourceStatus, 48);
                Send(resourceStatus, route.Value, ResourceSize);
            }
        }

        private bool ReceiveResources(IPEndPoint source, int length, long now)
        {
            if (Sandbox || !Playing || !PosePacket.ReadHeader(incoming, length, session, room,
                host == null ? (byte)14 : (byte)15, ResourceSize, out ulong id)) return false;
            uint seq = PosePacket.Read(incoming, 32);
            uint stamp = PosePacket.Read(incoming, 36);
            uint machine = PosePacket.Read(incoming, 40);
            var action = (ResourceAction)PosePacket.Read(incoming, 44);
            var value = Resources3.Read(incoming, 48);
            if (!value.Valid || action > ResourceAction.Spend) return false;
            if (host != null)
            {
                if (id != LocalId || (statusSeen && unchecked((int)(seq - statusId)) <= 0)) return false;
                statusSeen = true;
                statusId = seq;
                Pool = value;
                if (Waiting != ResourceAction.None && stamp == requestId &&
                    (action == Waiting || action == ResourceAction.Denied))
                {
                    Waiting = ResourceAction.None;
                    Answer = action;
                }
                MachineStatus?.Invoke(machine, PosePacket.Read(incoming, 60));
                return true;
            }
            if (machine == 0 || action == ResourceAction.None || action == ResourceAction.Denied ||
                !routes.TryGetValue(id, out var endpoint) || !endpoint.Equals(source)) return false;
            if (!responses.TryGetValue(id, out var reply)) responses[id] = reply = new Response();
            if (unchecked((int)(seq - reply.Id)) <= 0) return false;
            var track = tracks[id];
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            bool valid = CanInteract(id) && track.AllowsInput(stamp, PosePacket.Read(incoming, 60)) && age >= -150 && age <= 1500 && now - track.ReceivedAt <= 350 &&
                (action != ResourceAction.Dispense || value.Any) && (action == ResourceAction.Open || action == ResourceAction.Spend ||
                now - reply.LastAction >= 350);
            if (valid && action != ResourceAction.Open && action != ResourceAction.Spend) reply.LastAction = now;
            reply.Id = seq;
            reply.Action = ResourceAction.Denied;
            if (valid && ResourceHandler != null && ResourceHandler(id, machine, action, value, track.Latest))
            {
                reply.Action = action;
            }
            return true;
        }
    }
}
