using System;
using System.Net;

namespace RetubedCoop
{
    // Same bit order as RoomEligibility. An unbound or absent NPC has neither bit.
    public readonly struct CaptiveSnapshot
    {
        public readonly uint Known, Freed, Leaving;
        public CaptiveSnapshot(uint known, uint freed, uint leaving = 0) { Known = known; Freed = freed; Leaving = leaving; }
        public bool? Canned => (Known & 1u) == 0 ? (bool?)null : (Freed & 1u) != 0;

        internal bool Valid(uint eligibility) => (Known & ~(eligibility & PoseSession.RoomEligibilityMask)) == 0 && (Freed & ~Known) == 0 && (Leaving & ~Freed) == 0;

        // Retain Canned bits 8/9. The top byte holds merchant known and freed
        // nibbles, leaving the coin lock count intact.
        internal uint Bits => ((Known & 1u) << 8) | ((Freed & 1u) << 9) | (Leaving << 10) |
            ((Known >> 1) << 24) | ((Freed >> 1) << 28);
        internal static CaptiveSnapshot FromCounts(uint word) => new CaptiveSnapshot(
            ((word >> 8) & 1u) | ((word >> 23) & 0x1eu),
            ((word >> 9) & 1u) | ((word >> 27) & 0x1eu), (word >> 10) & 31u);
    }

    public sealed partial class PoseSession
    {
        // Indexes address the ordered facility door list included in the layout check.
        // A raid joins up to seven facilities, so an index takes the lower half of a word.
        public const int MaxDoors = 512, MaxCoinLocks = 160;
        private const int DoorHeader = 44, PressSize = 48;
        private readonly byte[] doorBuffer = new byte[DoorHeader + MaxDoors + MaxCoinLocks * 4];
        private readonly byte[] pressBuffer = new byte[PressSize];
        private uint doorSequence, pressSequence;
        private bool receivedDoors, pressing;
        private long pressedAt, repeatAt;
        public event Action<ulong, int, PoseFrame> DoorPressed;
        // The buffer is borrowed and only valid during the callback.
        public event Action<byte[], int, int, CaptiveSnapshot> DoorsReceived;

        public event Action<byte[], int, int> CoinLocksReceived;

        // Each extra word contains a non-negative balance and the unlocked bit.
        public void PublishDoors(byte[] flags, uint[] locks = null, CaptiveSnapshot captives = default)
        {
            int extra = locks?.Length ?? 0;
            if (host != null || !Playing || flags.Length > MaxDoors || extra > MaxCoinLocks) return;
            if (!captives.Valid(Sandbox ? 0u : RoomEligibility)) return;
            PosePacket.WriteHeader(doorBuffer, session, room, 10, LocalId);
            PosePacket.Write(doorBuffer, 32, ++doorSequence);
            PosePacket.Write(doorBuffer, 36, (uint)(extra << 16) | captives.Bits);
            PosePacket.Write(doorBuffer, 40, (uint)flags.Length);
            Buffer.BlockCopy(flags, 0, doorBuffer, DoorHeader, flags.Length);
            for (int i = 0; i < extra; i++) PosePacket.Write(doorBuffer, DoorHeader + flags.Length + 4*i, locks[i]);
            Broadcast(doorBuffer, 0, DoorHeader + flags.Length + 4*extra);
        }

        public bool PressDoor(int index, long now, int buttonOrdinal = 0)
        {
            if (host == null || !Playing || !CanInteract(LocalId) || index < 0 || index >= MaxDoors || (uint)buttonOrdinal > byte.MaxValue ||
                !localFrame.Head.IsValid || (pressing && now - pressedAt < 350)) return false;
            PosePacket.WriteHeader(pressBuffer, session, room, 11, LocalId);
            PosePacket.Write(pressBuffer, 32, ++pressSequence);
            PosePacket.Write(pressBuffer, 36, localFrame.TimeMilliseconds);
            PosePacket.Write(pressBuffer, 40, (uint)(index | buttonOrdinal << 16));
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
                if (length < DoorHeader || length > doorBuffer.Length ||
                    !PosePacket.ReadHeader(incoming, length, session, room, 10, length, out ulong owner)
                    || owner != leader) return false;
                uint sequence = PosePacket.Read(incoming, 32);
                uint counts = PosePacket.Read(incoming, 36);
                int extra = (int)((counts >> 16) & 255u);
                uint count = PosePacket.Read(incoming, 40);
                if (extra > MaxCoinLocks || count > MaxDoors || length != DoorHeader + count + 4*extra || (counts & 0x80ffu) != 0) return false;
                var captives = CaptiveSnapshot.FromCounts(counts);
                if (!captives.Valid(Sandbox ? 0u : RoomEligibility)) return false;
                if (receivedDoors && unchecked((int)(sequence - doorSequence)) <= 0)
                    return false;
                for (int i = 0; i < count; i++) if (incoming[DoorHeader + i] > 31) return false;
                receivedDoors = true;
                doorSequence = sequence;
                DoorsReceived?.Invoke(incoming, DoorHeader, (int)count, captives);
                CoinLocksReceived?.Invoke(incoming, DoorHeader + (int)count, extra);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming, length, session, room, 11, PressSize, out ulong player)
                || !routes.TryGetValue(player, out var route) || !route.Equals(source)) return false;
            var track = tracks[player];
            uint request = PosePacket.Read(incoming, 32);
            uint index = PosePacket.Read(incoming, 40);
            uint stamp = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            if ((index & 0xffff) >= MaxDoors || index >> 16 > byte.MaxValue || age < -100 || age > 450 ||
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
