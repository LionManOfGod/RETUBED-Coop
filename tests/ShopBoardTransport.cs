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
        // Exercise real unchanged sends and host-only poses. Each run gets
        // a fresh socket, owner and decision, including after a rescue.
        void Refused(PoseSession g,long tick,string reason)
        {
            try { g.MenuBoardReady(tick); }
            catch (InvalidOperationException) { return; }
            catch (TimeoutException) { return; }
            Check(false,reason);
        }
        void Menu(string scenario)
        {
            using var h = new PoseSession(key,21,local) { CampaignEnabled=true };
            using var g = new PoseSession(key,21,local,h.LocalEndpoint) { CampaignEnabled=true };
            g.WatchMenuBoard();
            if (scenario != "late") Check(!g.MenuBoardReady(0),"fresh Hub inherited an active shop");
            g.Publish(Frame(1,1));
            Until(h,1,()=>h.Tracks.ContainsKey(g.LocalId),"menu guest attached");
            void Receive(long tick,Action send)
            {
                long before = g.Accepted;
                send();
                Until(g,tick,()=>g.Accepted > before,"menu delivery " + scenario);
            }
            void Pose(uint tick) => Receive(tick,()=>h.Publish(Frame(tick,tick)));
            Receive(2,()=>h.PublishOrders(unknown,2));
            if (scenario != "late") Check(!g.MenuBoardReady(2),"preparation is not a shop decision");
            var initial = scenario == "rescue" ? visible : empty;
            if (scenario != "waiting") Receive(3,()=>h.PublishOrders(initial,3));
            if (scenario != "late") Check(!g.MenuBoardReady(3),"board without host opened shops");
            Pose(4);
            if (scenario != "late") Check(!g.MenuBoardReady(4),"plain relayed pose authorized a shop");
            h.SetDifficulty(0);
            Pose(5);
            if (scenario == "waiting")
            {
                Pose((uint)PoseSession.MenuBoardTimeoutMs);
                Refused(g,PoseSession.MenuBoardTimeoutMs,"unknown mask waited forever");
                return;
            }
            Check(g.MenuBoardReady(5),"complete decision with exact host not usable");
            Expect(g.OrderBoard,scenario == "rescue" ? 2u : 0u,"new Hub decision");
            if (scenario == "late")
            {
                Check(g.MenuBoardReady(6) && g.MenuBoardReady(7),"second wrist missed current decision");
                return;
            }
            if (scenario == "travel" || scenario == "range")
            {
                bool range = scenario == "range";
                g.ConfirmMenuShops(5,0);
                if (range) h.StartSandbox(19,6);
                else h.StartCampaign(19,6);
                Until(g,7,()=>g.CampaignSeed == 19,"menu departure");
                Check(g.Sandbox == range && h.Sandbox == range &&
                    g.OrderBoard == null && h.OrderBoard == null &&
                    !g.WatchingMenuBoard && g.AllowsStockGrip(Side.Left,true,null),
                    "menu decision leaked on travel");
                Refused(g,7,"watch survived travel");
                return;
            }
            if (scenario == "lost")
            {
                Receive(5+RemoteTrack.TimeoutMs,()=>h.PublishOrders(initial,5+RemoteTrack.TimeoutMs));
                Refused(g,5+RemoteTrack.TimeoutMs,"orders alone kept an absent host alive");
                return;
            }
            if (scenario == "invalid" || scenario == "withdrawn" || scenario == "changed")
            {
                var bad = scenario == "invalid" ? initial[..^1] : scenario == "withdrawn" ? unknown : visible;
                Receive(6,()=>h.PublishOrders(bad,6));
                // No wrist poll between the two revisions.
                long dropped = g.Rejected;
                h.PublishOrders(initial,7);
                Until(g,7,()=>g.Rejected > dropped,"failed watch reopened on follow-up");
                Refused(g,7,"invalid intermediate decision escaped before rendering");
                return;
            }
            var displayed = g.OrderBoard;
            for (uint tick=1003;tick<=PoseSession.MenuBoardTimeoutMs+3;tick+=1000)
            {
                Pose(tick);
                Receive(tick,()=>h.PublishOrders(initial,scenario == "replay" ? 3 : (long)tick));
                if (scenario == "replay" && tick == PoseSession.MenuBoardTimeoutMs+3)
                    Refused(g,tick,"repeated stale revision renewed the board");
                else Check(g.MenuBoardReady(tick) && ReferenceEquals(g.OrderBoard,displayed),
                    "unchanged fresh board expired or rebuilt wrist");
            }
        }
        foreach (string scenario in new[] { "waiting","late","travel","range","lost","invalid","withdrawn","changed","replay","rescue" })
            Menu(scenario);
        using (var seller = new PoseSession(key,22,local) { CampaignEnabled=true })
        using (var buyer = new PoseSession(key,22,local,seller.LocalEndpoint) { CampaignEnabled=true })
        {
            Check(buyer.AllowsStockGrip(Side.Left,true,null),"ordinary unguarded stock was blocked");
            buyer.WatchMenuBoard();
            seller.WatchMenuSales();
            seller.SetDifficulty(0);
            int scans = 0;
            seller.Scanned += (_,_,_,_,_) => scans++;
            var hand = new TrackedPose(0,1,0,0,0,0,1);
            var box = new TrackedPose(.6f,1,0,0,0,0,1);
            void Grip(uint tick)
            {
                buyer.Publish(new PoseFrame(tick,tick,hand,hand,box,rightGrip:new Grip(7,2)));
                Until(seller,tick,()=>seller.Tracks.TryGetValue(buyer.LocalId,out var track) &&
                    track.Latest.Sequence == tick,"fresh guest grip before checkout");
            }
            bool Scan(long tick) => buyer.ScanOffer(7,2,250,hand,tick);
            Check(!buyer.AllowsStockGrip(Side.Left,true,1) &&
                !buyer.AllowsStockGrip(Side.Right,false,1),"box available before the guest had any board");
            Grip(1);
            Check(!Scan(2) && !seller.AllowsMenuBuyer(2,2),"checkout before board");
            seller.Publish(Frame(3,3));
            seller.PublishOrders(visible,4);
            Until(buyer,5,()=>buyer.MenuBoardReady(5),"checkout decision missing");
            Check(!Scan(6) && !seller.AllowsMenuBuyer(6,null) && !seller.AllowsMenuBuyer(6,0) &&
                seller.AllowsMenuBuyer(6,2),"wrong bound mask or unconfirmed projection permitted a sale");
            Check(!buyer.AllowsStockGrip(Side.Left,true,6) &&
                !buyer.AllowsStockGrip(Side.Right,false,6),"decoded board bypassed physical readiness");
            buyer.ConfirmMenuShops(7,0);
            Check(!Scan(8),"buyer confirmed a different mask");
            buyer.ConfirmMenuShops(9,2);
            Check(!buyer.AllowsStockGrip(Side.Left,true,9) && buyer.AllowsStockGrip(Side.Right,true,9) &&
                !buyer.AllowsStockGrip(Side.Right,true,null),"pending squeeze or untimed request admitted");
            buyer.AllowsStockGrip(Side.Left,false,9);
            Check(buyer.AllowsStockGrip(Side.Left,true,10),"new left press rejected after release");
            Check(Scan(10),"confirmed scanner refused");
            Until(seller,11,()=>scans==1,"authorized menu checkout");
            buyer.ConfirmMenuShops(12,null);
            buyer.Pump(110);
            Check(!Scan(320),"retired scanner reopened");
            buyer.ConfirmMenuShops(321,2);
            Check(!buyer.AllowsStockGrip(Side.Left,true,321) &&
                !buyer.AllowsStockGrip(Side.Right,true,321),"physical readiness loss missed between pose sends");
            buyer.AllowsStockGrip(Side.Right,false,321);
            Check(buyer.AllowsStockGrip(Side.Right,true,322),"repress after renewed projection refused");
            Grip(322);
            Check(Scan(323),"restored projection rejected a fresh trigger");
            Until(seller,324,()=>scans==2,"restored scanner failed");
            long beforeWithdraw = buyer.Accepted;
            seller.PublishOrders(unknown,325);
            Until(buyer,420,()=>buyer.Accepted > beforeWithdraw,"withdrawn board missing");
            Check(!buyer.AllowsStockGrip(Side.Right,true,420),"stock grip continued on withdrawn board");
            Check(!Scan(700) && !seller.AllowsMenuBuyer(700,2),"withdrawn board allowed a scan");
            Refused(buyer,701,"withdrawn sales board reopened");
            Grip(702);
            Check(seller.Rejected==0,"an invalidated retry reached the host");
        }
        // A small receive queue can preserve only the front of every
        // burst. Simulate this deterministically instead of depending on
        // platform socket defaults or thread timing.
        void TailLoss(byte[] board,int pages)
        {
            const uint room = 23;
            using var relay = new UdpClient(local);
            relay.Client.ReceiveBufferSize = 512*1024;
            relay.Client.ReceiveTimeout = 1500;
            using var sender = new PoseSession(key,room,local) { CampaignEnabled=true };
            using var reader = new PoseSession(key,room,local,(IPEndPoint)relay.Client.LocalEndPoint) { CampaignEnabled=true };
            var pose = new byte[PosePacket.Size];
            Check(new PosePacket(reader.LocalId,Frame(1,1)).Encode(pose,key.ToByteArray(),room),"queue fixture enrollment");
            relay.Send(pose,pose.Length,sender.LocalEndpoint);
            Until(sender,1,()=>sender.Tracks.ContainsKey(reader.LocalId),"queue fixture route");
            sender.SetDifficulty(0);
            reader.WatchMenuBoard();
            IPEndPoint source = null;
            byte[] Read(byte kind)
            {
                var data = relay.Receive(ref source);
                Check(source.Equals(sender.LocalEndpoint) && data[3] == kind,"unexpected burst sender or type");
                return data;
            }
            void Forward(byte[] data,long now)
            {
                long accepted = reader.Accepted;
                relay.Send(data,data.Length,reader.LocalEndpoint);
                Until(reader,now,()=>reader.Accepted > accepted,"missing forwarded board packet");
            }
            void SendPages(uint tick,bool menu,bool final=false)
            {
                sender.PublishOrders(board,menu ? (long)tick : (long?)null);
                var seen = new HashSet<int>();
                for (int i=0;i<pages;i++)
                {
                    var data = Read(42);
                    int offset = (int)PosePacket.Read(data,40);
                    Check(PosePacket.Read(data,36) == board.Length && offset >= 0 && offset < board.Length &&
                        offset % Page == 0 && seen.Add(offset) && data.Length == 44+Math.Min(Page,board.Length-offset),
                        "burst did not preserve every page exactly once");
                    if (!menu) Check(offset == i*Page,"ordinary publication order changed");
                    else if (i < (final ? pages - 3*((pages+3)/4) : (pages+3)/4)) Forward(data,tick);
                }
            }
            // The first four sends fill one complete revision. A second
            // unchanged revision arrives 15 s later. The third would only
            // finish exactly 20 s later, too late to revive the display.
            byte[] displayed = null;
            for (int second=0;second<=38;second++)
            {
                uint tick = 100+(uint)second*1000;
                sender.Publish(Frame(tick,tick));
                Forward(Read(62),tick);
                if (second <= 3 || (second >= 15 && second <= 18) || second >= 35)
                    SendPages(tick,true,second == 38);
                if (second < 3)
                    Check(!reader.MenuBoardReady(tick) && reader.OrderBoard == null,"incomplete front pages applied");
                else if (second == 38) Refused(reader,tick,"late final page reopened an expired board");
                else
                {
                    Check(reader.MenuBoardReady(tick),"fixed burst tail loss starved menu board");
                    displayed ??= reader.OrderBoard;
                    Check(ReferenceEquals(displayed,reader.OrderBoard) && displayed.AsSpan().SequenceEqual(board),
                        "heartbeat rebuilt or changed the displayed board");
                }
            }
            SendPages(40100,false);
            SendPages(41100,false);
        }
        TailLoss(hidden,64);
        card.Description = new string('x',6*Page);
        TailLoss(Board(2),7); // short final page and non-integral quarter
        Console.WriteLine("PASS bounded shop bursts recover from tail loss and reject late completion");
        Console.WriteLine("PASS shop pages, late wrist, stale or changed host boards, guest replay and checkout readiness");
    }
}
