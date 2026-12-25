namespace RetubedCoop
{
    // Positions in metres relative to a shared scene origin.
    public readonly struct TrackedPose
    {
        public readonly float X, Y, Z, Qx, Qy, Qz, Qw;

        public TrackedPose(float x, float y, float z, float qx, float qy, float qz, float qw)
        {
            X = x; Y = y; Z = z;
            Qx = qx; Qy = qy; Qz = qz; Qw = qw;
        }

        internal bool Empty => X == 0 && Y == 0 && Z == 0 && Qx == 0 && Qy == 0 && Qz == 0 && Qw == 0;

        public bool IsValid
        {
            get
            {
                float norm = Qx * Qx + Qy * Qy + Qz * Qz + Qw * Qw;
                return norm >= 0.99f && norm <= 1.01f &&
                    System.Math.Abs(X) <= 10000f && System.Math.Abs(Y) <= 10000f &&
                    System.Math.Abs(Z) <= 10000f;
            }
        }
    }

    public readonly struct HeldGun
    {
        public readonly uint Item, Token;
        public readonly TrackedPose Root, Muzzle;

        public const byte BoltSteps = 15;
        public readonly byte Bolt;

        public HeldGun(uint item, TrackedPose root, TrackedPose muzzle, uint token = 0, byte bolt = 0)
        {
            Bolt = bolt;
            Item = item;
            Token = token;
            Root = root;
            Muzzle = muzzle;
        }

        internal HeldGun At(TrackedPose root, TrackedPose muzzle) =>
            Item == 0 || !root.IsValid || !muzzle.IsValid ? this : new HeldGun(Item, root, muzzle, Token, Bolt);

        private static bool Near(TrackedPose point, TrackedPose head)
        {
            float x = point.X - head.X, y = point.Y - head.Y, z = point.Z - head.Z;
            return x * x + y * y + z * z <= 6.25f;
        }

        public bool ValidFor(TrackedPose head) => Item == 0
            ? Token == 0 && Bolt == 0 && Root.Empty && Muzzle.Empty
            : Token <= 1024 && Bolt <= BoltSteps && Root.IsValid && Muzzle.IsValid && Near(Root, head) && Near(Muzzle, head);
    }

    public readonly struct Holster
    {
        // Zero means no native anchor. Capacities 1..4 correspond to Small..ExtraLarge.
        public const byte Occupied = 255;
        public const int Count = (int)Side.LastPocket - (int)Side.FirstPocket + 1;
        public readonly byte Capacity;
        public readonly TrackedPose Anchor;
        public Holster(byte capacity, TrackedPose anchor) { Capacity = capacity; Anchor = anchor; }
        public bool ValidFor(TrackedPose head) => Capacity == 0 ? Anchor.Empty :
            (Capacity <= 4 || Capacity == Occupied) && Anchor.IsValid &&
            ItemLease.DistanceSquared(Anchor, head) <= 2.25f;
    }

    public readonly struct PoseFrame
    {
        public readonly uint Sequence, TimeMilliseconds;
        public readonly TrackedPose Head, LeftHand, RightHand;

        public readonly HeldGun LeftGun, RightGun;
        public readonly Grip LeftGrip, RightGrip;
        public readonly Holster LeftSlot, RightSlot;
        public readonly Holster[] Pockets;
        public readonly bool LeftSqueeze, RightSqueeze;
        public readonly byte Foregrip, CapButton, Movement;
        // Bits 0..5 follow EventFilter.MovementType. Bit 6 marks a native sample.
        public const byte MovementSample = 64;
        public PoseFrame WithMovement(byte movement) =>
            new PoseFrame(Sequence, TimeMilliseconds, Head, LeftHand, RightHand, LeftGun, RightGun,
                LeftGrip, RightGrip, LeftSlot, RightSlot, Pockets, LeftSqueeze, RightSqueeze,
                LeftReference, RightReference, Foregrip, Patient, RescueHand, CapButton, movement, Strong);
        public readonly ulong Patient;
        public readonly Side RescueHand;
        // Both hands on the same body. Two bits on the wire, so it is left and right together.
        internal const Side BothHands = (Side)3;
        internal static bool Covers(Side rescue, Side side) => rescue == side || rescue == BothHands && (side == Side.Left || side == Side.Right);
        internal bool Rescues(Side side) => Patient != 0 && Covers(RescueHand, side);

        // The helper pulls with the game's strength effect.
        public readonly bool Strong;

        public PoseFrame GrabBody(ulong patient, Side side, bool strong = false) =>
            new PoseFrame(Sequence, TimeMilliseconds, Head, LeftHand, RightHand, LeftGun, RightGun,
                LeftGrip, RightGrip, LeftSlot, RightSlot, Pockets, LeftSqueeze, RightSqueeze,
                LeftReference, RightReference, Foregrip, patient, side, CapButton, Movement, strong);
        public readonly TrackedPose LeftReference, RightReference;
        internal static bool NearController(TrackedPose p) => p.IsValid &&
            p.X*p.X + p.Y*p.Y + p.Z*p.Z <= .25f*.25f;
        private static bool ValidReference(TrackedPose p, Grip grip, HeldGun gun) =>
            p.Empty || (grip.Id != 0 && gun.Item == 0 && NearController(p));
        public Holster Slot(Side side)
        {
            if (side == Side.LeftHip) return LeftSlot;
            if (side == Side.RightHip) return RightSlot;
            int index = (int)side - (int)Side.FirstPocket;
            return Pockets != null && (uint)index < Pockets.Length ? Pockets[index] : default;
        }

        public bool CanResume(Side slot, int required)
        {
            if (slot == Side.Left) return LeftGrip.Id == 0 && LeftGun.Item == 0;
            if (slot == Side.Right) return RightGrip.Id == 0 && RightGun.Item == 0;
            if (slot < Side.LeftHip || slot > Side.LastPocket) return false;
            byte capacity = Slot(slot).Capacity;
            if (capacity == 0) return slot <= Side.RightHip;
            return capacity != Holster.Occupied && required > 0 && capacity >= required;
        }

        private bool ValidPockets()
        {
            if (Pockets == null) return true;
            if (Pockets.Length != Holster.Count) return false;
            foreach (var pocket in Pockets) if (!pocket.ValidFor(Head)) return false;
            return true;
        }
        public TrackedPose Hip(Side side) => Slot(side).Capacity == 0 ? ItemLease.Hip(Head, side) : Slot(side).Anchor;

        public PoseFrame(uint sequence, uint timeMilliseconds, TrackedPose head,
                         TrackedPose leftHand, TrackedPose rightHand,
                         HeldGun leftGun = default, HeldGun rightGun = default,
                         Grip leftGrip = default, Grip rightGrip = default,
                         Holster leftSlot = default, Holster rightSlot = default, Holster[] pockets = null,
                         bool leftSqueeze = false, bool rightSqueeze = false,
                         TrackedPose leftReference = default, TrackedPose rightReference = default, byte foregrip = 0, ulong patient = 0, Side rescueHand = Side.None, byte capButton = 0, byte movement = 0, bool strong = false)
        {
            Sequence = sequence;
            TimeMilliseconds = timeMilliseconds;
            Head = head; LeftHand = leftHand; RightHand = rightHand;
            LeftGun = leftGun; RightGun = rightGun;
            LeftGrip = leftGrip; RightGrip = rightGrip;
            LeftSlot = leftSlot; RightSlot = rightSlot; Pockets = pockets;
            Foregrip = foregrip;
            CapButton = capButton;
            Movement = movement;
            Patient = patient;
            RescueHand = rescueHand;
            Strong = strong;
            LeftSqueeze = leftSqueeze; RightSqueeze = rightSqueeze;
            LeftReference = leftReference; RightReference = rightReference;
        }

        public const int MountedStart = 128;
        private bool ValidSupport(Grip grip) => grip.Trigger == 0 || Foregrip >= MountedStart;
        private bool ValidForegrip => Foregrip == 0 ||
            (Foregrip < MountedStart + ItemState.MaxParts && LeftGrip.Id != 0 && LeftGrip.Id == RightGrip.Id && LeftGrip.Epoch == RightGrip.Epoch &&
             LeftGun.Item == 0 && RightGun.Item == 0 &&
             ((LeftReference.Empty && ValidSupport(LeftGrip) && !RightReference.Empty) ||
              (RightReference.Empty && ValidSupport(RightGrip) && !LeftReference.Empty)));

        private bool ValidRescue => Patient == 0 ? RescueHand == Side.None && !Strong :
            RescueHand is Side.Left or Side.Right or BothHands &&
            (!Rescues(Side.Left) || !LeftSqueeze && LeftGun.Item == 0 && LeftGrip.Id == 0) &&
            (!Rescues(Side.Right) || !RightSqueeze && RightGun.Item == 0 && RightGrip.Id == 0);

        private bool ValidCap => CapButton == 0 || (CapButton <= 2 && Patient == 0 && Foregrip == 0 &&
            (LeftSqueeze && RightGrip.Id != 0 && RightGun.Item == 0 ||
             RightSqueeze && LeftGrip.Id != 0 && LeftGun.Item == 0));

        public bool IsValid => (Movement == 0 || (Movement & 192) == MovementSample) && ValidCap && ValidRescue && ValidForegrip && ValidReference(LeftReference, LeftGrip, LeftGun) &&
            ValidReference(RightReference, RightGrip, RightGun) && (!LeftSqueeze || (LeftGrip.Id == 0 && LeftGun.Item == 0)) &&
            (!RightSqueeze || (RightGrip.Id == 0 && RightGun.Item == 0)) && Head.IsValid && LeftHand.IsValid && RightHand.IsValid &&
            LeftGun.ValidFor(Head) && RightGun.ValidFor(Head) &&
            (LeftGun.Token == 0 || LeftGun.Token != RightGun.Token) && LeftGrip.Valid && RightGrip.Valid &&
            LeftSlot.ValidFor(Head) && RightSlot.ValidFor(Head) && ValidPockets();
    }
}
