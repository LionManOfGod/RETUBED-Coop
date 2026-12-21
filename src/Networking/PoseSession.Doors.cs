using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Indexes address the ordered facility door list included in the layout check.
        public const int MaxDoors = 200;
        private const int DoorSize = 40 + MaxDoors, PressSize = 44;
        private readonly byte[] doorBuffer = new byte[DoorSize];
        private readonly byte[] pressBuffer = new byte[PressSize];
        private uint doorSequence, pressSequence;
        private bool receivedDoors, pressing;
        private long pressedAt, repeatAt;
        public event Action<ulong, int, PoseFrame> DoorPressed;
        // The buffer is borrowed and only valid during the callback.
        public event Action<byte[], int, int> DoorsReceived;

        public void PublishDoors(byte[] flags)
        {
            if (host != null || !Playing || flags.Length > MaxDoors) return;
            PosePacket.WriteHeader(doorBuffer, session, room, 10, LocalId);
            PosePacket.Write(doorBuffer, 32, ++doorSequence);
            PosePacket.Write(doorBuffer, 36, (uint)flags.Length);
            Buffer.BlockCopy(flags, 0, doorBuffer, 40, flags.Length);
            Broadcast(doorBuffer, 0, DoorSize);
        }

        public bool PressDoor(int index, long now)
        {
            if (host == null || !Playing || index < 0 || index >= MaxDoors ||
                !localFrame.Head.IsValid || (pressing && now - pressedAt < 350)) return false;
            PosePacket.WriteHeader(pressBuffer, session, room, 11, LocalId);
            PosePacket.Write(pressBuffer, 32, ++pressSequence);
            PosePacket.Write(pressBuffer, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(pressBuffer, 40, (uint)index);
            pressing = true;
            pressedAt = repeatAt = now;
            Send(pressBuffer, host, PressSize);
            return true;
        }

        private void RetryPress(long now)
        {
            if (!pressing) return;
            if (now - pressedAt >= 350) pressing = false;
            else if (now - repeatAt >= 80)
            {
                repeatAt = now;
                Send(pressBuffer, host, PressSize);
            }
        }

        private bool ReceiveDoors(IPEndPoint source, int length, long now)
        {
            if (!Playing) return false;
            if (host != null)
            {
                if (!PosePacket.ReadHeader(incoming, length, session, room, 10, DoorSize, out ulong owner)
                    || owner != leader) return false;
                uint sequence = PosePacket.Read(incoming, 32);
                uint count = PosePacket.Read(incoming, 36);
                if (count > MaxDoors || (receivedDoors && unchecked((int)(sequence - doorSequence)) <= 0))
                    return false;
                for (int i = 0; i < count; i++) if (incoming[40 + i] > 3) return false;
                receivedDoors = true;
                doorSequence = sequence;
                DoorsReceived?.Invoke(incoming, 40, (int)count);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming, length, session, room, 11, PressSize, out ulong player)
                || !routes.TryGetValue(player, out var route) || !route.Equals(source)) return false;
            var track = tracks[player];
            uint request = PosePacket.Read(incoming, 32);
            uint index = PosePacket.Read(incoming, 40);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - PosePacket.Read(incoming, 36)));
            if (index >= MaxDoors || age < -100 || age > 450 || now - track.ReceivedAt > 250 ||
                (track.LastPress.HasValue && (unchecked((int)(request - track.LastPress.Value)) <= 0 ||
                now - track.PressedAt < 350))) return false;
            track.LastPress = request;
            track.PressedAt = now;
            DoorPressed?.Invoke(player, (int)index, track.Latest);
            return true;
        }
    }
}
