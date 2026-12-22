using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ShopBoardTransport()
    {
        const int Page = 1156, Limit = PoseSession.MaxOrderBytes;
        Check(Limit == 64 * Page && Limit > ushort.MaxValue, "order board reaches the last bitmap bit");
        var card = new OrderCard { Id="shop", Steps=Array.Empty<OrderCard.Step>() };
        var cards = new[] { card };
        byte[] Board(uint? mask) => OrderCard.Pack(cards,cannedMeatVisible:true,shopMask:mask);
        void Expect(byte[] data,uint? expected,string reason)
        {
            var rows = OrderCard.Unpack(data,out var stories,out var tasks,out var canned,out var mask);
            Check(rows?.Length == 1 && rows[0].Id == card.Id && stories.Count == 0 && tasks.Count == 0 &&
                canned == true && mask == expected,reason);
        }

        // Choose a description whose byte length prefix has the same width as
        // the final one. All shop information is on the 64th datagram.
        card.Description = new string('x',65536);
        card.Description += new string('x',Limit - Board(0).Length);
        var hidden = Board(0);
        Check(hidden.Length == Limit,"known-empty shop board exactly fills the transport");
        var extra = new Dictionary<string,string> { ["seller"]="quest" };
        var tooLarge = OrderCard.Pack(cards,extra,null,true,0);
        Check(tooLarge.Length > Limit,"story offer forces omission on maximum board");
        void Reject(byte[] data)
        {
            Check(OrderCard.Unpack(data,out var offers,out var generated,out var canned,out var mask) == null &&
                offers == null && generated == null && canned == null && mask == null,
                "incomplete or oversized details cannot expose decoded shop visibility");
        }
        Reject(tooLarge);
        Reject(hidden[..^1]); // generated offer count is incomplete after valid visibility

        var local = new IPEndPoint(IPAddress.Loopback,0);
        var key = Guid.NewGuid();
        void Until(PoseSession peer,long now,Func<bool> done,string reason)
        {
            Check(SpinWait.SpinUntil(() => { peer.Pump(now); return done(); },1000),reason);
        }
        card.Description = "";
        var visible = Board(2);
        Reject(OrderCard.Pack(cards,extra,null,true,2)[..^3]); // truncated story payload after a visible mask
        var unknown = Board(null);
        var empty = Board(0);
        using (var source = new UdpClient(local))
        using (var guest = new PoseSession(key,18,local,(IPEndPoint)source.Client.LocalEndPoint) { CampaignEnabled=true })
        {
            long now = 0;
            void Send(uint revision,byte[] board,int offset=0,bool reject=false)
            {
                int length = Math.Min(Page,board.Length-offset);
                var packet = new byte[44+length];
                PosePacket.WriteHeader(packet,key.ToByteArray(),18,42,10);
                PosePacket.Write(packet,32,revision);
                PosePacket.Write(packet,36,(uint)board.Length);
                PosePacket.Write(packet,40,(uint)offset);
                Buffer.BlockCopy(board,offset,packet,44,length);
                long accepted = guest.Accepted, rejected = guest.Rejected;
                source.Send(packet,packet.Length,guest.LocalEndpoint);
                Until(guest,++now,()=>guest.Accepted+guest.Rejected > accepted+rejected,"missing order page");
                Check(guest.Accepted == accepted+(reject ? 0 : 1) && guest.Rejected == rejected+(reject ? 1 : 0),
                    "wrong order page acceptance");
            }
            Send(1,visible);
            var prior = guest.OrderBoard;
            Expect(prior,2,"initial Starter availability");
            Send(2,hidden,63*Page);
            for (int page=0;page<62;page++) Send(2,hidden,page*Page);
            Send(2,hidden,63*Page);
            Send(3,tooLarge,reject:true);
            Check(ReferenceEquals(guest.OrderBoard,prior),"shop mask must not escape the last page early");
            Send(2,hidden,62*Page);
            Check(hidden.SequenceEqual(guest.OrderBoard),"oversized update cannot cancel a valid pending revision");
            Expect(guest.OrderBoard,0,"known-zero shop mask on a board over 64 KiB");
            Send(3,unknown);
            Expect(guest.OrderBoard,null,"an unspecified board clears the last known shop mask");

            // Use the guest wrist's decision rule on real reassembled data.
            bool Read(HubShopBoard projection)
            {
                var rows = OrderCard.Unpack(guest.OrderBoard,out _,out _,out _,out var shops);
                return projection.Accept(rows,shops);
            }
            var scope = new HubShopBoard();
            Check(Read(scope) && scope.Mask == null,"initial shop preparation must be allowed");
            Send(4,visible);
            Check(Read(scope) && scope.Mask == 2,"guest failed to admit the first complete shop decision");
            var stable = guest.OrderBoard;
            var broken = hidden[..^1]; // valid visibility, then a truncated procedural count
            Send(5,broken,63*Page);
            Check(ReferenceEquals(guest.OrderBoard,stable) && Read(scope) && scope.Mask == 2,
                "a partial malformed board must not change the existing view");
            for (int page=0;page<63;page++) Send(5,broken,page*Page);
            Check(broken.SequenceEqual(guest.OrderBoard) && !Read(scope) && !scope.Mask.HasValue,
                "complete malformed revision kept a stale visible shop");
            Send(6,empty);
            Check(!Read(scope) && !scope.Mask.HasValue,"failed projection reopened before retirement");
            var fresh = new HubShopBoard();
            Check(Read(fresh) && fresh.Mask == 0,"new projection must admit confirmed empty stock");
            var other = new HubShopBoard();
            Check(Read(other) && other.Mask == 0,"second guest missed the same decision");
            Send(7,visible);
            Check(!Read(fresh) && fresh.Mask == null,"a changed shop decision replaced a confirmed empty Hub");
            Send(8,unknown);
            Check(!Read(other) && other.Mask == null,"withdrawn shop decision kept the prior confirmed mask");
        }

        // A new guest has no cached board, even when the leader retains the
        // old revision. Repeating identical bytes must still deliver it.
        using var host = new PoseSession(key,18,local) { CampaignEnabled=true };
        void Join(long now)
        {
            using var peer = new PoseSession(key,18,local,host.LocalEndpoint) { CampaignEnabled=true };
            peer.Publish(Frame(1,(uint)now));
            Until(host,now,()=>host.Tracks.ContainsKey(peer.LocalId),"fresh Hub guest attached");
            Check(peer.OrderBoard == null,"no previous endpoint cache on a fresh guest");
            host.PublishOrders(empty);
            Until(peer,now+1,()=>peer.OrderBoard != null,"complete board repeated to fresh guest");
            Expect(peer.OrderBoard,0,"known-zero board delivered to joining guest");
        }
        Join(10);
        var cached = host.OrderBoard;
        host.Pump(10+RemoteTrack.TimeoutMs);
        Check(host.Tracks.Count == 0 && ReferenceEquals(host.OrderBoard,cached),"host keeps Hub board after guest timeout");
        host.PublishOrders(tooLarge);
        Check(ReferenceEquals(host.OrderBoard,cached),"oversized board does not replace cached fallback");
        Join(20+RemoteTrack.TimeoutMs);
        Console.WriteLine("PASS final order page, omitted offers, malformed shop board and fresh guest replay");
    }
}
