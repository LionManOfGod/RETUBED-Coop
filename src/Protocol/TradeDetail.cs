namespace RetubedCoop
{
    internal readonly struct TradeDetail
    {
        internal const int Limit = 28, Size = 8;
        internal enum Kind : byte { Part=1, Magazine, Empty, Live, Spent, Unknown, More }
        internal readonly Kind Type;
        internal readonly uint Product;
        internal readonly int Rounds, Spent;

        internal TradeDetail(Kind type,uint product=0,int rounds=0,int spent=0)
        {
            Type=type;
            Product=product;
            Rounds=rounds;
            Spent=spent;
        }

        internal bool Valid => Type switch
        {
            Kind.Magazine => Product!=0 && (uint)Rounds<=4095 && (uint)Spent<=4095,
            Kind.Part => Product!=0 && Rounds==0 && Spent==0,
            Kind.Empty or Kind.Live or Kind.Spent or Kind.Unknown or Kind.More =>
                Product==0 && Rounds==0 && Spent==0,
            _ => false
        };

        internal void Write(byte[] bytes,int at)
        {
            PosePacket.Write(bytes,at,Product);
            PosePacket.Write(bytes,at+4,(uint)Type | ((uint)Rounds<<8) | ((uint)Spent<<20));
        }

        internal static TradeDetail Read(byte[] bytes,int at)
        {
            uint data = PosePacket.Read(bytes,at+4);
            return new TradeDetail((Kind)(data & 255),PosePacket.Read(bytes,at),(int)((data>>8)&4095),(int)(data>>20));
        }
    }
}
