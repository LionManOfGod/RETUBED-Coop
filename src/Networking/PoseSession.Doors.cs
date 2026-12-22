using System;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Indexes address the ordered facility door list included in the layout check.
        public const int MaxDoors = 200, MaxCoinLocks = 200;
        private const int DoorSize = 40 + MaxDoors, PressSize = 48;
        private readonly byte[] doorBuffer = new byte[DoorSize + MaxCoinLocks * 4];
        private readonly byte[] pressBuffer = new byte[PressSize];
        private uint doorSequence, pressSequence;
        private bool receivedDoors, pressing;
        private long pressedAt, repeatAt;
        public event Action<ulong, int, PoseFrame> DoorPressed;
        // The buffer is borrowed and only valid during the callback.
        public event Action<byte[], int, int, bool?> DoorsReceived;
        // Unknown when the room roll missed or the host has not bound its NPC.
        private const uint RescueKnown = 1u << 8, RescueFreed = 1u << 9;

        public event Action<byte[], int, int> CoinLocksReceived;

        // Each extra word contains a non-negative balance and the unlocked bit.
        public void PublishDoors(byte[] flags, uint[] locks = null, bool? rescueFreed = null)
        {
            int extra = locks?.Length ?? 0;
            if (host != null || !Playing || flags.Length > MaxDoors || extra > MaxCoinLocks) return;
            if (rescueFreed.HasValue && (Sandbox || !RescueRoomEligible)) return;
            uint state = rescueFreed.HasValue ? RescueKnown | (rescueFreed.Value ? RescueFreed : 0u) : 0u;
            PosePacket.WriteHeader(doorBuffer, session, room, 10, LocalId);
            PosePacket.Write(doorBuffer, 32, ++doorSequence);
            PosePacket.Write(doorBuffer, 36, (uint)(flags.Length | (extra << 16)) | state);
            Buffer.BlockCopy(flags, 0, doorBuffer, 40, flags.Length);
            for (int i = 0; i < extra; i++) PosePacket.Write(doorBuffer, DoorSize + 4*i, locks[i]);
            Broadcast(doorBuffer, 0, DoorSize + 4*extra);
        }

        public bool PressDoor(int index, long now, int buttonOrdinal = 0)
        {
            if (host == null || !Playing || !CanInteract(LocalId) || index < 0 || index >= MaxDoors || (uint)buttonOrdinal > byte.MaxValue ||
                !localFrame.Head.IsValid || (pressing && now - pressedAt < 350)) return false;
            PosePacket.WriteHeader(pressBuffer, session, room, 11, LocalId);
            PosePacket.Write(pressBuffer, 32, ++pressSequence);
            PosePacket.Write(pressBuffer, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(pressBuffer, 40, (uint)(index | buttonOrdinal << 8));
            PosePacket.Write(pressBuffer, 44, LocalHealth?.Revision ?? 0);
            pressing = true;
            pressedAt = repeatAt = now;
            Send(pressBuffer, host, PressSize);
            return true;
        }

        private void RetryPress(long now)
        {
            if (!pressing) return;
            if (!CanInteract(LocalId) || now - pressedAt >= 350) pressing = false;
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
                if (length < DoorSize || length > doorBuffer.Length ||
                    !PosePacket.ReadHeader(incoming, length, session, room, 10, length, out ulong owner)
                    || owner != leader) return false;
                uint sequence = PosePacket.Read(incoming, 32);
                uint counts = PosePacket.Read(incoming, 36);
                int extra = (int)(counts >> 16);
                if (length != DoorSize + 4*extra) return false;
                uint state = counts & 0xff00u;
                if ((state & ~(RescueKnown | RescueFreed)) != 0 || state == RescueFreed ||
                    (state != 0 && (Sandbox || !RescueRoomEligible))) return false;
                uint count = counts & 255u;
                if (count > MaxDoors || (receivedDoors && unchecked((int)(sequence - doorSequence)) <= 0))
                    return false;
                for (int i = 0; i < count; i++) if (incoming[40 + i] > 3) return false;
                receivedDoors = true;
                doorSequence = sequence;
                bool? freed = state == 0 ? (bool?)null : (state & RescueFreed) != 0;
                DoorsReceived?.Invoke(incoming, 40, (int)count, freed);
                CoinLocksReceived?.Invoke(incoming, DoorSize, extra);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming, length, session, room, 11, PressSize, out ulong player)
                || !routes.TryGetValue(player, out var route) || !route.Equals(source)) return false;
            var track = tracks[player];
            uint request = PosePacket.Read(incoming, 32);
            uint index = PosePacket.Read(incoming, 40);
            uint stamp = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            if ((index & 255) >= MaxDoors || index > ushort.MaxValue || age < -100 || age > 450 ||
                (track.LastPress.HasValue && (unchecked((int)(request - track.LastPress.Value)) <= 0 ||
                now - track.PressedAt < 350))) return false;
            track.LastPress = request;
            if (now - track.ReceivedAt > 250 || track.PredatesResume(stamp) ||
                !track.AllowsInput(stamp, PosePacket.Read(incoming, 44)) || !CanInteract(player)) return false;
            track.PressedAt = now;
            DoorPressed?.Invoke(player, (int)index, track.Latest);
            return true;
        }
    }
}
