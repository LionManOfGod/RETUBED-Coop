namespace RetubedCoop
{
    public enum ChamberState : uint { None, Empty, Live, Spent }

    public readonly struct ItemState
    {
        public const int Size = 160, MaxParts = 24, PartSize = 36, MaxSize = 1200, CartridgeSize = 33, MaxChambers = 12;
        public static int DisplayLimit(int parts) => (MaxSize - Size - parts*PartSize) / CartridgeSize;
        public readonly struct Part
        {
            public readonly uint Item, LooseId;
            public readonly TrackedPose Pose;
            public Part(uint item, TrackedPose pose, uint looseId = 0) { Item = item; Pose = pose; LooseId = looseId; }
            public bool Valid => Item != 0 && Pose.IsValid &&
                Pose.X*Pose.X + Pose.Y*Pose.Y + Pose.Z*Pose.Z <= 4;
        }
        public readonly struct Cartridge
        {
            public readonly uint Item;
            public readonly TrackedPose Pose;
            public readonly bool Fired, Chambered;

            public Cartridge(uint item, TrackedPose pose, bool fired, bool chambered)
            {
                Item = item;
                Pose = pose;
                Fired = fired;
                Chambered = chambered;
            }
        }

        public readonly Cartridge[] Displays;
        public int DisplayCount => Displays?.Length ?? 0;

        private bool ValidDisplays()
        {
            if (DisplayCount == 0) return true;
            if (Stock.Product != 0 || DisplayCount > DisplayLimit(PartCount)) return false;
            int inMagazine = 0;
            for (int i = 0; i < DisplayCount; i++)
            {
                var d = Displays[i];
                var p = d.Pose;
                if (d.Item == 0 || !p.IsValid || p.X*p.X + p.Y*p.Y + p.Z*p.Z > 4) return false;
                if (d.Chambered)
                {
                    if (inMagazine != 0 || i >= MaxChambers || Chamber < ChamberState.Live) return false;
                    if (i == 0 ? Chamber != (d.Fired ? ChamberState.Spent : ChamberState.Live) :
                        !d.Fired && Displays[i-1].Fired) return false;
                }
                else if (Chamber != ChamberState.None && ++inMagazine > Rounds) return false;
            }
            return true;
        }

        public readonly struct Offer
        {
            public readonly uint Product;
            public readonly int Quantity, Price;
            public readonly bool Sold; // Paid for, still in its box.
            public Offer(uint product,int quantity,int price,bool sold = false) { Product=product; Quantity=quantity; Price=price; Sold=sold; }
            public bool ForSale => Product != 0 && !Sold;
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
        public readonly byte Grenade; // 1/2/4 safety, ring, lever. 8 selects cap mode with 1/2 cap, ribbon.
        public readonly byte CapProgress;
        public readonly uint Shots, Magazine, Rounds;
        // The former loose item ID retires when the gun adopts that magazine.
        public readonly uint InsertedId;
        public readonly TrackedPose MagazinePose;

        public ItemState(uint id, uint content, uint epoch, uint sequence, ulong owner, Side hand, TrackedPose pose,
            ChamberState chamber = ChamberState.None, uint shots = 0, TrackedPose muzzle = default,
            uint magazine = 0, uint rounds = 0, TrackedPose magazinePose = default, Part[] parts = null, uint insertedId = 0, byte bolt = 0, Offer stock = default, Cartridge[] displays = null, byte grenade = 0, byte capProgress = 0)
        {
            Grenade = grenade;
            CapProgress = capProgress;
            Stock = stock;
            Displays = displays;
            Id = id; Content = content; Epoch = epoch; Sequence = sequence;
            Owner = owner; Hand = hand; Pose = pose;
            Chamber = chamber; Shots = shots; Muzzle = muzzle;
            Magazine = magazine; Rounds = rounds; MagazinePose = magazinePose; Parts = parts; InsertedId = insertedId; Bolt = bolt;
        }

        public bool Valid => Id != 0 && Content != 0 && Epoch != 0 && Pose.IsValid && ValidParts() && ValidDisplays() &&
            (Stock.Product == 0 ? Stock.Quantity == 0 && Stock.Price == 0 :
                Stock.Valid && Chamber == ChamberState.None && PartCount == 0 && (Stock.Sold || Hand <= Side.Right)) &&
            (Grenade == 0 || (Chamber == ChamberState.None && Stock.Product == 0 && PartCount == 0 && DisplayCount == 0)) &&
            (Grenade switch {
                0 or 1 or 2 or 3 or 6 or 7 => CapProgress == 0,
                8 => CapProgress < 255,
                9 or 11 => CapProgress == 255,
                _ => false
            }) &&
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
            PosePacket.Write(buffer, 84, (uint)Chamber | ((uint)Grenade << 4) | ((uint)PartCount << 8) | ((uint)DisplayCount << 17) | ((uint)(Grenade >= 8 ? CapProgress : Bolt) << 24));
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
                PosePacket.Write(buffer,Size+4,(uint)Stock.Quantity | (Stock.Sold ? 1u << 31 : 0));
                PosePacket.Write(buffer,Size+8,(uint)Stock.Price);
                return Size+12;
            }
            for (int i=0; i<PartCount; i++)
            {
                PosePacket.Write(buffer, Size + i*PartSize, Parts[i].Item);
                PosePacket.WritePose(buffer, Size + i*PartSize + 4, Parts[i].Pose);
                PosePacket.Write(buffer, Size + i*PartSize + 32, Parts[i].LooseId);
            }
            int offset = Size + PartCount*PartSize;
            for (int i = 0; i < DisplayCount; i++, offset += CartridgeSize)
            {
                var d = Displays[i];
                PosePacket.Write(buffer, offset, d.Item);
                PosePacket.WritePose(buffer, offset+4, d.Pose);
                buffer[offset+32] = (byte)((d.Fired ? 1 : 0) | (d.Chambered ? 2 : 0));
            }
            return offset;
        }

        internal static bool Decode(byte[] bytes, int length, byte[] session, uint room, out ItemState state)
        {
            state = default;
            if (length < Size || length > MaxSize ||
                !PosePacket.ReadHeader(bytes, length, session, room, 8, length, out var id) ||
                id > uint.MaxValue) return false;
            uint flags = PosePacket.Read(bytes,84);
            bool offer = flags == (1u << 16);
            if (!offer && (flags & (1u << 16)) != 0) return false;
            int count = (int)((flags >> 8) & 255);
            int visible = (int)((flags >> 17) & 127);
            if (count > MaxParts || length != Size + (offer ? 12 : count*PartSize + visible*CartridgeSize)) return false;
            var displays = visible == 0 ? null : new Cartridge[visible];
            for (int i = 0; i < visible; i++)
            {
                int offset = Size + count*PartSize + i*CartridgeSize;
                byte bits = bytes[offset+32];
                if (bits > 3) return false;
                displays[i] = new Cartridge(PosePacket.Read(bytes,offset), PosePacket.ReadPose(bytes,offset+4),
                    (bits & 1) != 0, (bits & 2) != 0);
            }
            var stock = offer ? new Offer(PosePacket.Read(bytes,Size),(int)(PosePacket.Read(bytes,Size+4) & int.MaxValue),
                (int)PosePacket.Read(bytes,Size+8),PosePacket.Read(bytes,Size+4) >> 31 != 0) : default;
            if (offer && !stock.Valid) return false;
            var parts = count == 0 ? null : new Part[count];
            for (int i=0; i<count; i++)
                parts[i] = new Part(PosePacket.Read(bytes,Size+i*PartSize), PosePacket.ReadPose(bytes,Size+i*PartSize+4),
                    PosePacket.Read(bytes,Size+i*PartSize+32));
            byte grenade = (byte)((flags >> 4) & 15);
            byte motion = (byte)(flags >> 24);
            state = new ItemState((uint)id, PosePacket.Read(bytes, 32), PosePacket.Read(bytes, 36),
                PosePacket.Read(bytes, 40), PosePacket.Read(bytes, 44) | ((ulong)PosePacket.Read(bytes, 48) << 32),
                (Side)PosePacket.Read(bytes, 52), PosePacket.ReadPose(bytes, 56),
                (ChamberState)(flags & 15), PosePacket.Read(bytes, 88), PosePacket.ReadPose(bytes, 92),
                PosePacket.Read(bytes, 120), PosePacket.Read(bytes, 124), PosePacket.ReadPose(bytes, 128), parts, PosePacket.Read(bytes, 156), grenade >= 8 ? (byte)0 : motion, stock, displays, grenade, grenade >= 8 ? motion : (byte)0);
            return state.Valid;
        }
    }
}
