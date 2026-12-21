using System;

namespace RetubedCoop
{
    public enum PingKind : uint { Location, Danger }

    public readonly struct WorldPing
    {
        public const int Size = 56;
        public const int Lifetime = 6000;
        public const int Cooldown = 750;
        public readonly ulong Player;
        public readonly uint Sequence, TimeMilliseconds;
        public readonly float X, Y, Z;
        public readonly PingKind Kind;

        public WorldPing(ulong player, uint sequence, uint time, float x, float y, float z, PingKind kind)
        {
            Player = player;
            Sequence = sequence;
            TimeMilliseconds = time;
            X = x;
            Y = y;
            Z = z;
            Kind = kind;
        }

        public bool Valid => Player != 0 && Kind <= PingKind.Danger &&
            Math.Abs(X) <= 10000 && Math.Abs(Y) <= 10000 && Math.Abs(Z) <= 10000;

        public bool Near(TrackedPose head)
        {
            float x = X - head.X, y = Y - head.Y, z = Z - head.Z;
            return x*x + y*y + z*z <= 64 * 64;
        }

        internal void Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 6, Player);
            PosePacket.Write(buffer, 32, Sequence);
            PosePacket.Write(buffer, 36, TimeMilliseconds);
            PosePacket.WriteFloat(buffer, 40, X);
            PosePacket.WriteFloat(buffer, 44, Y);
            PosePacket.WriteFloat(buffer, 48, Z);
            PosePacket.Write(buffer, 52, (uint)Kind);
        }

        internal static bool TryDecode(byte[] buffer, int length, byte[] session, uint room, out WorldPing ping)
        {
            ping = default;
            if (!PosePacket.ReadHeader(buffer, length, session, room, 6, Size, out ulong id)) return false;
            ping = new WorldPing(id, PosePacket.Read(buffer, 32), PosePacket.Read(buffer, 36),
                PosePacket.ReadFloat(buffer, 40), PosePacket.ReadFloat(buffer, 44),
                PosePacket.ReadFloat(buffer, 48), (PingKind)PosePacket.Read(buffer, 52));
            return ping.Valid;
        }
    }

    public readonly struct ActivePing
    {
        public readonly WorldPing Ping;
        public readonly long ReceivedAt;
        public ActivePing(WorldPing ping, long receivedAt)
        {
            Ping = ping;
            ReceivedAt = receivedAt;
        }
    }
}
