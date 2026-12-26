namespace RetubedCoop
{
    public readonly struct ShotModifiers
    {
        public const int MaxDevices = 4;
        public readonly float Roll;
        private readonly uint first, second, third, fourth;

        public ShotModifiers(float roll, uint a = 0, uint b = 0, uint c = 0, uint d = 0)
        {
            Roll = roll;
            first = a;
            second = b;
            third = c;
            fourth = d;
        }

        public uint this[int i] => i == 0 ? first : i == 1 ? second : i == 2 ? third :
            i == 3 ? fourth : throw new System.ArgumentOutOfRangeException(nameof(i));

        internal bool Valid => Roll >= 0 && Roll <= 1 && (second == 0 || first != 0) &&
            (third == 0 || second != 0) && (fourth == 0 || third != 0);
    }

    public readonly struct PelletDirection
    {
        public readonly float X, Y, Z;
        public PelletDirection(float x, float y, float z) { X = x; Y = y; Z = z; }

        internal bool Valid
        {
            get
            {
                float square = X*X + Y*Y + Z*Z;
                return square >= .999f && square <= 1.001f;
            }
        }
    }

    // A guest submits a muzzle pose, never a damage value or velocity. The aimed player only tells
    // the host whose movement since then to make up for. It is no hit.
    public readonly struct ShotRequest
    {
        public const int Size = 120;
        public const int MaxProjectiles = 91;
        public const int Maximum = Size + 12 * (MaxProjectiles - 1);
        public readonly byte Barrel;
        private readonly PelletDirection[] extra;
        public int Count => 1 + (extra?.Length ?? 0);
        public int Length => Size + 12 * (Count - 1);
        public PelletDirection Additional(int index) => extra[index];
        public const int AckSize = 36;
        public readonly ulong Player;
        public readonly uint Sequence;
        public readonly uint TimeMilliseconds;
        public readonly uint Weapon, Token, HealthRevision, Generation;
        public readonly uint Round;
        // The host's clock at the moment the guest was looking at. 0: it saw no enemy.
        public readonly uint Seen;
        // The player in the line of fire, and the moment of that player's own clock the shooter was looking at.
        // Only its low half travels, so that the largest shell still fits into one packet.
        public readonly ulong Aimed;
        private readonly ushort aimedAt;
        // The moment nearest to what that player last sent.
        internal uint AimedAt(uint latest) => unchecked(latest - (uint)(short)(ushort)(latest - aimedAt));
        public readonly TrackedPose Muzzle;
        public readonly ShotModifiers Modifiers;

        public ShotRequest(ulong player, uint sequence, uint time, uint weapon, uint round, TrackedPose muzzle, ShotModifiers modifiers = default,
            byte barrel = 0, PelletDirection[] additional = null, uint token = 0, uint healthRevision = 0, uint generation = 0, uint seen = 0, ulong aimed = 0, uint aimedAt = 0)
        {
            Aimed = aimed;
            this.aimedAt = unchecked((ushort)aimedAt);
            Seen = seen;
            Player = player;
            Sequence = sequence;
            TimeMilliseconds = time;
            Weapon = weapon;
            Token = token;
            HealthRevision = healthRevision;
            Generation = generation;
            Round = round;
            Muzzle = muzzle;
            Modifiers = modifiers;
            Barrel = barrel;
            extra = additional == null ? null : (PelletDirection[])additional.Clone();
        }

        public bool Valid
        {
            get
            {
                if (Player == 0 || Token > 1024 || Generation > (uint.MaxValue >> 11) || Weapon == 0 || Round == 0 || !Muzzle.IsValid || !Modifiers.Valid ||
                    Count > MaxProjectiles) return false;
                for (int i = 0; i < Count - 1; i++) if (!extra[i].Valid) return false;
                return true;
            }
        }

        internal void Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 4, Player);
            PosePacket.Write(buffer, 32, Sequence);
            PosePacket.Write(buffer, 36, TimeMilliseconds);
            PosePacket.Write(buffer, 40, Weapon);
            PosePacket.Write(buffer, 44, Round);
            PosePacket.WritePose(buffer, 48, Muzzle);
            PosePacket.WriteFloat(buffer, 76, Modifiers.Roll);
            for (int i = 0; i < ShotModifiers.MaxDevices; i++) PosePacket.Write(buffer, 80 + 4*i, Modifiers[i]);
            buffer[96] = Barrel;
            buffer[97] = (byte)Count;
            PosePacket.Write(buffer, 98, Token | (Generation << 11));
            PosePacket.Write(buffer, 102, HealthRevision);
            PosePacket.Write(buffer, 106, Seen);
            PosePacket.Write(buffer, 110, (uint)Aimed);
            PosePacket.Write(buffer, 114, (uint)(Aimed >> 32));
            buffer[118] = (byte)aimedAt;
            buffer[119] = (byte)(aimedAt >> 8);
            for (int i = 0; i < Count - 1; i++)
            {
                int at = Size + 12*i;
                PosePacket.WriteFloat(buffer, at, extra[i].X);
                PosePacket.WriteFloat(buffer, at+4, extra[i].Y);
                PosePacket.WriteFloat(buffer, at+8, extra[i].Z);
            }
        }

        internal static bool TryDecode(byte[] buffer, int length, byte[] session, uint room, out ShotRequest shot)
        {
            shot = default;
            if (length < Size || length > Maximum ||
                !PosePacket.ReadHeader(buffer, length, session, room, 4, length, out ulong id) ||
                length != Size + 12*(buffer[97] - 1)) return false;
            var directions = length == Size ? null : new PelletDirection[buffer[97] - 1];
            for (int at = Size; at < length; at += 12)
                directions[(at-Size)/12] = new PelletDirection(PosePacket.ReadFloat(buffer, at),
                    PosePacket.ReadFloat(buffer, at+4), PosePacket.ReadFloat(buffer, at+8));
            shot = new ShotRequest(id, PosePacket.Read(buffer, 32), PosePacket.Read(buffer, 36),
                PosePacket.Read(buffer, 40), PosePacket.Read(buffer, 44), PosePacket.ReadPose(buffer, 48),
                new ShotModifiers(PosePacket.ReadFloat(buffer, 76), PosePacket.Read(buffer, 80),
                    PosePacket.Read(buffer, 84), PosePacket.Read(buffer, 88), PosePacket.Read(buffer, 92)), buffer[96], directions,
                PosePacket.Read(buffer, 98) & 2047u, PosePacket.Read(buffer, 102), PosePacket.Read(buffer, 98) >> 11, PosePacket.Read(buffer, 106),
                PosePacket.Read(buffer, 110) | (ulong)PosePacket.Read(buffer, 114) << 32, (uint)(buffer[118] | buffer[119] << 8));
            return shot.Valid;
        }
    }
}
