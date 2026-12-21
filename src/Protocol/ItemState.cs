namespace RetubedCoop
{
    public enum ChamberState : uint { None, Empty, Live, Spent }

    public readonly struct ItemState
    {
        public const int Size = 160, MaxParts = 24, PartSize = 36, MaxSize = Size + PartSize * MaxParts;
        public readonly struct Part
        {
            public readonly uint Item, LooseId;
            public readonly TrackedPose Pose;
            public Part(uint item, TrackedPose pose, uint looseId = 0) { Item = item; Pose = pose; LooseId = looseId; }
            public bool Valid => Item != 0 && Pose.IsValid &&
                Pose.X*Pose.X + Pose.Y*Pose.Y + Pose.Z*Pose.Z <= 4;
        }
        public readonly struct Offer
        {
            public readonly uint Product;
            public readonly int Quantity, Price;
            public Offer(uint product,int quantity,int price) { Product=product; Quantity=quantity; Price=price; }
            public bool Valid => Product != 0 && Quantity > 0 && Quantity <= 100 && Price >= 0;
        }
        public readonly Offer Stock;
        public readonly Part[] Parts;
        public int PartCount => Parts?.Length ?? 0;
        private bool ValidParts()
        {
            if (PartCount > MaxParts) return false;
            for (int i=0; i<PartCount; i++)
            {
                if (!Parts[i].Valid) return false;
                var retired = Parts[i].LooseId;
                if (retired == 0) continue;
                if (Chamber == ChamberState.None || retired == Id || retired == InsertedId) return false;
                for (int j=0; j<i; j++) if (Parts[j].LooseId == retired) return false;
            }
            return true;
        }
        public readonly uint Id, Content, Epoch, Sequence;
        public readonly ulong Owner;
        public readonly Side Hand;
        public readonly TrackedPose Pose, Muzzle;
        public readonly ChamberState Chamber;
        public readonly byte Bolt;
        public readonly uint Shots, Magazine, Rounds;
        // The former loose item ID retires when the gun adopts that magazine.
        public readonly uint InsertedId;
        public readonly TrackedPose MagazinePose;

        public ItemState(uint id, uint content, uint epoch, uint sequence, ulong owner, Side hand, TrackedPose pose,
            ChamberState chamber = ChamberState.None, uint shots = 0, TrackedPose muzzle = default,
            uint magazine = 0, uint rounds = 0, TrackedPose magazinePose = default, Part[] parts = null, uint insertedId = 0, byte bolt = 0, Offer stock = default)
        {
            Stock = stock;
            Id = id; Content = content; Epoch = epoch; Sequence = sequence;
            Owner = owner; Hand = hand; Pose = pose;
            Chamber = chamber; Shots = shots; Muzzle = muzzle;
            Magazine = magazine; Rounds = rounds; MagazinePose = magazinePose; Parts = parts; InsertedId = insertedId; Bolt = bolt;
        }

        public bool Valid => Id != 0 && Content != 0 && Epoch != 0 && Pose.IsValid && ValidParts() &&
            (Stock.Product == 0 ? Stock.Quantity == 0 && Stock.Price == 0 :
                Stock.Valid && Chamber == ChamberState.None && PartCount == 0 && Hand <= Side.Right) &&
            Chamber <= ChamberState.Spent &&
            (Chamber == ChamberState.None ? Muzzle.Empty && Shots == 0 && Bolt == 0 :
                Muzzle.IsValid && ItemLease.DistanceSquared(Muzzle, Pose) < 9) &&
            InsertedId != Id && (Magazine == 0 ? InsertedId == 0 && Rounds == 0 && MagazinePose.Empty :
                Chamber != ChamberState.None && Rounds <= 10000 && MagazinePose.IsValid &&
                ItemLease.DistanceSquared(MagazinePose, Pose) < 4) &&
            Hand <= Side.LastPocket && (Hand == Side.None) == (Owner == 0);

        internal int Encode(byte[] buffer, byte[] session, uint room)
        {
            PosePacket.WriteHeader(buffer, session, room, 8, Id);
            PosePacket.Write(buffer, 32, Content);
            PosePacket.Write(buffer, 36, Epoch);
            PosePacket.Write(buffer, 40, Sequence);
            PosePacket.Write(buffer, 44, (uint)Owner);
            PosePacket.Write(buffer, 48, (uint)(Owner >> 32));
            PosePacket.Write(buffer, 52, (uint)Hand);
            PosePacket.WritePose(buffer, 56, Pose);
            PosePacket.Write(buffer, 84, (uint)Chamber | ((uint)PartCount << 8) | ((uint)Bolt << 24));
            PosePacket.Write(buffer, 88, Shots);
            PosePacket.WritePose(buffer, 92, Muzzle);
            PosePacket.Write(buffer, 120, Magazine);
            PosePacket.Write(buffer, 124, Rounds);
            PosePacket.WritePose(buffer, 128, MagazinePose);
            PosePacket.Write(buffer, 156, InsertedId);
            if (Stock.Product != 0)
            {
                PosePacket.Write(buffer,84,1u << 16);
                PosePacket.Write(buffer,Size,Stock.Product);
                PosePacket.Write(buffer,Size+4,(uint)Stock.Quantity);
                PosePacket.Write(buffer,Size+8,(uint)Stock.Price);
                return Size+12;
            }
            for (int i=0; i<PartCount; i++)
            {
                PosePacket.Write(buffer, Size + i*PartSize, Parts[i].Item);
                PosePacket.WritePose(buffer, Size + i*PartSize + 4, Parts[i].Pose);
                PosePacket.Write(buffer, Size + i*PartSize + 32, Parts[i].LooseId);
            }
            return Size + PartCount*PartSize;
        }

        internal static bool Decode(byte[] bytes, int length, byte[] session, uint room, out ItemState state)
        {
            state = default;
            if (length < Size || length > MaxSize ||
                !PosePacket.ReadHeader(bytes, length, session, room, 8, length, out var id) ||
                id > uint.MaxValue) return false;
            uint flags = PosePacket.Read(bytes,84);
            bool offer = flags == (1u << 16);
            int count = offer ? 0 : (int)((flags >> 8) & 65535);
            if (length != Size + (offer ? 12 : count*PartSize)) return false;
            var stock = offer ? new Offer(PosePacket.Read(bytes,Size),(int)PosePacket.Read(bytes,Size+4),
                (int)PosePacket.Read(bytes,Size+8)) : default;
            if (offer && !stock.Valid) return false;
            var parts = count == 0 ? null : new Part[count];
            for (int i=0; i<count; i++)
                parts[i] = new Part(PosePacket.Read(bytes,Size+i*PartSize), PosePacket.ReadPose(bytes,Size+i*PartSize+4),
                    PosePacket.Read(bytes,Size+i*PartSize+32));
            state = new ItemState((uint)id, PosePacket.Read(bytes, 32), PosePacket.Read(bytes, 36),
                PosePacket.Read(bytes, 40), PosePacket.Read(bytes, 44) | ((ulong)PosePacket.Read(bytes, 48) << 32),
                (Side)PosePacket.Read(bytes, 52), PosePacket.ReadPose(bytes, 56),
                (ChamberState)(flags & 255), PosePacket.Read(bytes, 88), PosePacket.ReadPose(bytes, 92),
                PosePacket.Read(bytes, 120), PosePacket.Read(bytes, 124), PosePacket.ReadPose(bytes, 128), parts, PosePacket.Read(bytes, 156), (byte)(flags >> 24), stock);
            return state.Valid;
        }
    }
}
