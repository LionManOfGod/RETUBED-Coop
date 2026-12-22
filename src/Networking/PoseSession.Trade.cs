using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int ListItem = Deposit + 1, BuyItem = Deposit + 2, Unlist = Deposit + 3;
        internal const int MaxPrice = 999999;
        internal enum TradeResult : uint { None, Listed, Bought, Sold, Removed, Changed, Refused }
        internal readonly struct Offer
        {
            internal readonly uint Token, Product;
            internal readonly int Price;
            internal readonly bool Mine;
            internal readonly TradeDetail[] Details;
            internal Offer(uint token,uint product,int price,bool mine,TradeDetail[] details)
            {
                Token = token;
                Product = product;
                Price = price;
                Mine = mine;
                Details = details;
            }
        }
        internal readonly Offer[] Offers = new Offer[4];
        internal TradeResult TradeStatus { get; private set; }
        internal uint StashRevision { get; private set; }
        internal Func<ulong,int,string> TradeRecord;
        internal Func<string,TradeDetail[]> DescribeTrade;
        internal Func<ulong,ulong,int,string,int,bool> SettleTrade;
        private uint lastToken, pageStamp, displayedStamp;

        private sealed class Listing
        {
            internal uint Token, Product;
            internal int Index, Price;
            internal string Record;
            internal TradeDetail[] Details;
        }

        internal bool HasOffer(ulong id) => plans.TryGetValue(id,out var plan) && plan.Sale != null;

        private void Delist(ulong id)
        {
            if (!plans.TryGetValue(id,out var plan) || plan.Sale == null) return;
            plan.Sale = null;
            plan.Result = TradeResult.Removed;
            nextPage = 0;
        }

        private int WriteOffers(ulong player,Plan plan)
        {
            PosePacket.Write(page,44,plan.Revision);
            PosePacket.Write(page,48,++pageStamp);
            PosePacket.Write(page,52,(uint)plan.Result);
            Array.Clear(page,80,64);
            int at = 80, end = PageSize;
            foreach (var pair in plans)
            {
                var sale = pair.Value.Sale;
                if (sale == null || (pair.Key != LocalId && !routes.ContainsKey(pair.Key))) continue;
                PosePacket.Write(page,at,sale.Token);
                PosePacket.Write(page,at+4,sale.Product);
                PosePacket.Write(page,at+8,(uint)sale.Price);
                PosePacket.Write(page,at+12,(pair.Key == player ? 1u : 0u) | ((uint)sale.Details.Length<<8));
                foreach (var detail in sale.Details)
                {
                    detail.Write(page,end);
                    end += TradeDetail.Size;
                }
                at += 16;
            }
            return end;
        }

        internal bool DisplayOffers(byte[] bytes,int length)
        {
            if (length<PageSize || length>bytes.Length) return false;
            uint stamp = PosePacket.Read(bytes,48);
            if (HasPage && unchecked((int)(stamp-displayedStamp)) <= 0) return false;
            int end = PageSize;
            for (int i=0;i<Offers.Length;i++)
            {
                int at = 80+16*i;
                uint flags = PosePacket.Read(bytes,at+12);
                int count = (int)(flags>>8);
                if (PosePacket.Read(bytes,at+8)>MaxPrice || (flags & 254)!=0 || count>TradeDetail.Limit ||
                    (PosePacket.Read(bytes,at)==0 && flags!=0) || end+count*TradeDetail.Size>length) return false;
                for (int n=0;n<count;n++,end+=TradeDetail.Size)
                    if (!TradeDetail.Read(bytes,end).Valid) return false;
            }
            if (end!=length) return false;
            end = PageSize;
            for (int i=0;i<Offers.Length;i++)
            {
                int at = 80+16*i;
                uint flags = PosePacket.Read(bytes,at+12);
                int count = (int)(flags>>8);
                var details = count==0 ? Array.Empty<TradeDetail>() : new TradeDetail[count];
                for (int n=0;n<count;n++,end+=TradeDetail.Size) details[n] = TradeDetail.Read(bytes,end);
                Offers[i] = new Offer(PosePacket.Read(bytes,at),PosePacket.Read(bytes,at+4),
                    (int)PosePacket.Read(bytes,at+8),(flags & 1)!=0,details);
            }
            StashRevision = PosePacket.Read(bytes,44);
            displayedStamp = stamp;
            TradeStatus = (TradeResult)PosePacket.Read(bytes,52);
            return true;
        }

        private void TradeChoice(ulong id,Plan plan,uint action,uint item,uint price)
        {
            plan.Result = TradeResult.Refused;
            if (TradeRecord == null || SettleTrade == null || price > MaxPrice) return;
            if (action == ListItem)
            {
                if (item >= Rows || plan.Sale != null || lastToken == uint.MaxValue) return;
                int index = plan.Start+(int)item;
                if (index >= plan.Contents.Length || plan.Contents[index] == 0) return;
                string record = TradeRecord(id,index);
                if (record == null) return;
                var details = DescribeTrade?.Invoke(record) ?? Array.Empty<TradeDetail>();
                if (details.Length > TradeDetail.Limit || Array.Exists(details,d => !d.Valid)) return;
                plan.Sale = new Listing { Token=++lastToken, Product=plan.Contents[index], Price=(int)price,
                    Index=index, Record=record, Details=details };
                plan.Result = TradeResult.Listed;
                return;
            }
            if (action == Unlist)
            {
                if (plan.Sale?.Token == item) Delist(id);
                return;
            }
            plan.Result = TradeResult.Changed;
            foreach (var pair in plans)
            {
                var sale = pair.Value.Sale;
                if (sale == null || sale.Token != item || sale.Price != price || pair.Key == id ||
                    (pair.Key != LocalId && !routes.ContainsKey(pair.Key))) continue;
                if (!ReferenceEquals(TradeRecord(pair.Key,sale.Index),sale.Record))
                {
                    Delist(pair.Key);
                    return;
                }
                if (!SettleTrade(pair.Key,id,sale.Index,sale.Record,sale.Price))
                {
                    plan.Result = TradeResult.Refused;
                    return;
                }
                pair.Value.Sale = null;
                RefreshStash(pair.Key);
                RefreshStash(id);
                pair.Value.Result = TradeResult.Sold;
                plan.Result = TradeResult.Bought;
                return;
            }
        }
    }
}
