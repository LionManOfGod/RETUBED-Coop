using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void TradeRecovery()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            for (int step=0;step<3;step++)
            {
                string slot = Path.Combine(root.FullName,step.ToString());
                var seller = Guid.NewGuid();
                var buyer = Guid.NewGuid();
                var sell = Path.Combine(slot,step == 0 ? "host" : "guests");
                var buy = Path.Combine(slot,step == 1 ? "host" : "guests");
                var source = new CampaignAccount(sell,seller);
                var destination = new CampaignAccount(buy,buyer);
                source.Reward("quest",30,2,3,4,5,new[] { "keep","pistol+rounds+optic" });
                destination.Save(120,"pack");
                var wallets = new Wallets();
                wallets.Bind(1,source);
                wallets.Bind(2,destination);
                string FileOf(string folder,Guid id) => Path.Combine(folder,id.ToString("N")+".account");
                string a = FileOf(sell,seller), b = FileOf(buy,buyer);
                bool Pay(Action<int> stop = null) => CampaignAccount.Trade(slot,wallets,1,2,1,source.Stash[1],90,stop);
                Check(wallets.Reserve(2,31) && !Pay(),"trade respects reserved loadout");
                wallets.Cancel(2);
                using (File.Open(b+".trade",FileMode.Create,FileAccess.Write,FileShare.None))
                    Check(!Pay() && source.Stash.Count == 2 && wallets.Balance(2)==120,"failed staging leaves both untouched");
                bool stopped = false;
                try
                {
                    Pay(installed =>
                    {
                        // Interrupt immediately before either replacement, between
                        // the two, or just before deleting the decision record.
                        if (step == installed) throw new OperationCanceledException();
                    });
                }
                catch (OperationCanceledException) { stopped = true; }
                bool refused = false;
                try { destination.Save(123); } catch (IOException) { refused = true; }
                Check(stopped && refused,"pending decision blocks stale account saves");

                // Overlay a competing decision from a separate copy at the same revision.
                // Even a conflict on the second participant must block the first replacement.
                string marker = Path.Combine(slot,"trade.pending");
                var decision = File.ReadAllBytes(marker);
                var priorSeller = File.ReadAllBytes(a);
                var priorBuyer = File.ReadAllBytes(b);
                string fork = Directory.CreateDirectory(Path.Combine(slot,"fork")).FullName;
                foreach (var (account,id) in new[] { (a,seller), (b,buyer) })
                {
                    string copy = FileOf(fork,id);
                    File.Copy(account,copy);
                    var other = new CampaignAccount(fork,id);
                    using (other.LockExtractionTrial(false))
                    {
                        try { other.SaveExtraction("competing",() => throw new OperationCanceledException()); }
                        catch (OperationCanceledException) { }
                    }
                    File.Copy(copy+".extract",account+".extract");
                    File.Copy(copy+".deposit",account+".deposit");
                    refused = false;
                    try { CampaignAccount.RecoverTrade(slot); } catch (InvalidDataException) { refused = true; }
                    Check(refused && priorSeller.SequenceEqual(File.ReadAllBytes(a)) &&
                        priorBuyer.SequenceEqual(File.ReadAllBytes(b)) && decision.SequenceEqual(File.ReadAllBytes(marker)) &&
                        File.ReadAllBytes(copy+".deposit").SequenceEqual(File.ReadAllBytes(account+".deposit")) &&
                        File.ReadAllBytes(copy+".extract").SequenceEqual(File.ReadAllBytes(account+".extract")),
                        "overlapping trade and deposit must preserve both decisions and both primaries");
                    File.Delete(account+".deposit");
                    File.Delete(account+".extract");
                }
                if (step == 0)
                {
                    var bytes = File.ReadAllBytes(b+".trade");
                    File.WriteAllText(b+".trade","broken");
                    refused = false;
                    try { CampaignAccount.RecoverTrade(slot); } catch (InvalidDataException) { refused = true; }
                    Check(refused && File.Exists(a+".trade") && new CampaignAccount(sell,seller).Balance==30,
                        "verify both staged accounts before touching either");
                    File.WriteAllBytes(b+".trade",bytes);
                }
                CampaignAccount.RecoverTrade(slot);
                CampaignAccount.RecoverTrade(slot);
                var s = new CampaignAccount(sell,seller);
                var d = new CampaignAccount(buy,buyer);
                Check(s.Balance==120 && d.Balance==30 && s.Paid("quest") && s.Experience==5 && s.Meat==2 &&
                    s.Stash.Single()=="keep" && d.Stash.SequenceEqual(new[]{"pack","pistol+rounds+optic"}),
                    "one payment and one intact compound item after restart");
            }
            Console.WriteLine("PASS trade interruption before, between and after account replacements, invalid staging and replay");
        }
        finally { root.Delete(true); }
    }

    static void TradeNetwork()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string slot = root.FullName;
            var room = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(room,1,bind) { CampaignEnabled = true };
            using var seller = new PoseSession(room,1,bind,host.LocalEndpoint) { CampaignEnabled = true };
            using var b = new PoseSession(room,1,bind,host.LocalEndpoint) { CampaignEnabled = true };
            using var c = new PoseSession(room,1,bind,host.LocalEndpoint) { CampaignEnabled = true };
            var guests = new[] { seller,b,c };
            var wallets = new Wallets();
            host.ProfileJoined += (id,owner) =>
            {
                var account = new CampaignAccount(Path.Combine(slot,id==host.LocalId?"host":"guests"),owner);
                if (id==seller.LocalId) account.Save(0,"listed","secret");
                else account.Save(100);
                wallets.Bind(id,account);
            };
            host.SetProfile(Guid.NewGuid());
            host.ReadStash = id => wallets.Account(id).Stash.Select(x=>x=="listed"?10u:11u).ToArray();
            host.TradeRecord = (id,index) => wallets.Account(id).Stash.ElementAtOrDefault(index);
            var preview = new[] { new TradeDetail(TradeDetail.Kind.Live),
                new TradeDetail(TradeDetail.Kind.Magazine,210,3,1),new TradeDetail(TradeDetail.Kind.Part,220) };
            int inspections = 0;
            host.DescribeTrade = record =>
            {
                inspections++;
                return record=="listed" ? preview : Array.Empty<TradeDetail>();
            };
            int sales=0,draws=0;
            host.MoveStashItem = (_,_,_,_,_) => { draws++; return true; };
            host.SettleTrade = (from,to,index,record,price) =>
            {
                if (!CampaignAccount.Trade(slot,wallets,from,to,index,record,price)) return false;
                sales++;
                return true;
            };
            uint seq = 0;
            long tick = 0;
            void Pump()
            {
                tick+=250;
                seq++;
                foreach(var p in guests) { p.Publish(Frame(seq,(uint)tick)); p.Pump(tick); }
                Thread.Sleep(20);
                host.Pump(tick+10);
                Thread.Sleep(20);
                foreach(var p in guests) p.Pump(tick+20);
            }
            foreach (var p in guests) p.SetProfile(Guid.NewGuid());
            Pump(); Pump();
            Check(seller.StashCount==2 && host.StashCount==0 && seller.Choose(PoseSession.ListItem,tick,0,60),"guest lists");
            Pump();
            var offer = b.Offers[0];
            Check(offer.Token!=0 && offer.Price==60 && offer.Product==10 && !offer.Mine &&
                seller.Offers[0].Mine && b.Visible.All(v=>v==0) && c.Offers[1].Token==0,"only one public item");
            Check(inspections==1 && offer.Details.SequenceEqual(preview) && c.Offers[0].Details.SequenceEqual(preview)
                && seller.Offers[0].Details.SequenceEqual(preview) && b.Offers[1].Details.Length==0,
                "one preview per listing sent only for the listed item");
            var bad = new byte[152];
            PosePacket.Write(bad,48,5000);
            PosePacket.Write(bad,80,2);
            PosePacket.Write(bad,84,10);
            PosePacket.Write(bad,92,256);
            preview[1].Write(bad,144);
            Check(!b.DisplayOffers(bad,151),"truncated detail");
            PosePacket.Write(bad,92,0);
            Check(!b.DisplayOffers(bad,152),"trailing detail");
            PosePacket.Write(bad,92,256);
            PosePacket.Write(bad,148,255);
            Check(!b.DisplayOffers(bad,152) && b.Offers[0].Token==offer.Token &&
                b.Offers[0].Details.SequenceEqual(preview),"bad kind preserves previous review");
            Check(host.Choose(PoseSession.BuyItem,tick,offer.Token,1) && sales==0,"refuse changed price");
            Check(seller.Choose(PoseSession.Unlist,tick,offer.Token),"cancel");
            Pump();
            Check(b.Offers[0].Details.Length==0 && b.Offers[0].Token==0,"cancelled listing erased preview");
            Check(host.Choose(PoseSession.BuyItem,tick,offer.Token,60) && sales==0,"cancelled token refused");
            seller.Choose(PoseSession.ListItem,tick,0,60);
            Pump();
            var token = b.Offers[0].Token;
            Check(token!=offer.Token && token!=0,"new token after cancellation");
            b.Choose(PoseSession.BuyItem,tick,token,60);
            c.Choose(PoseSession.BuyItem,tick,token,60);
            b.Pump(tick+30); c.Pump(tick+30);
            Thread.Sleep(20);
            // The seller chose row zero before seeing it disappear.
            seller.Choose(0,tick+40);
            Pump(); Pump();
            Check(sales==1 && draws==0 && seller.Visible[0]==11 && b.StashCount+c.StashCount==1 &&
                wallets.Balance(seller.LocalId)==60 && wallets.Balance(b.LocalId)+wallets.Balance(c.LocalId)==140,
                "two competing buyers, duplicated datagrams and stale seller draw");
            seller.Choose(PoseSession.ListItem,tick,0,0);
            Pump();
            Check(host.Choose(PoseSession.BuyItem,tick,host.Offers[0].Token,0) &&
                host.Visible[0]==11 && sales==2 && wallets.Balance(host.LocalId)==100,"gift to host");
            host.Choose(PoseSession.ListItem,tick,0,1);
            Pump();
            Check(seller.Choose(PoseSession.BuyItem,tick,seller.Offers[0].Token,1),"guest buys from host");
            Pump();
            Check(sales==3 && seller.Visible[0]==11 && host.StashCount==0 && wallets.Balance(host.LocalId)==101,
                "host sale refreshes both pages");
            seller.Choose(PoseSession.ListItem,tick,0,1);
            Pump();
            // The row and catalog ID stay the same, but the saved assembly changes
            // after the buyer opens the offer and before the next stash refresh.
            var stale = host.Offers[0];
            var inventory = wallets.Account(seller.LocalId);
            inventory.Remove(0);
            inventory.Save(inventory.Balance,"secret+optic");
            Check(stale.Product==11 && stale.Token!=0 && host.Choose(PoseSession.BuyItem,tick,stale.Token,1) &&
                host.TradeStatus==PoseSession.TradeResult.Changed && sales==3 && host.StashCount==0 &&
                wallets.Balance(host.LocalId)==101 && wallets.Balance(seller.LocalId)==59 &&
                inventory.Stash.Single()=="secret+optic","changed assembly invalidates the reviewed offer");
            Pump();
            // The withdrawal is already queued when a different assembly takes
            // the same row. Neither the first datagram nor its retry may draw it.
            uint revision = seller.StashRevision;
            Check(seller.Visible[0]==11 && seller.Choose(0,tick),"queue withdrawal on prior stash page");
            inventory.Remove(0);
            inventory.Save(inventory.Balance,"secret+light");
            host.RefreshStash(seller.LocalId);
            seller.Pump(tick+30); // Allow the normal 150 ms retry before the host pumps.
            for (int pass=0;pass<2;pass++)
            {
                Pump();
                Check(draws==0 && !seller.Choosing && seller.TradeStatus==PoseSession.TradeResult.Changed &&
                    seller.StashRevision==unchecked(revision+1) && seller.Visible[0]==11 &&
                    seller.StashCount==1 && inventory.Stash.Single()=="secret+light" && host.StashCount==0 &&
                    b.StashCount+c.StashCount==1 && sales==3 && wallets.Balance(seller.LocalId)==59 &&
                    wallets.Balance(host.LocalId)==101 && wallets.Balance(b.LocalId)+wallets.Balance(c.LocalId)==140,
                    "stale withdrawal and replay leave the same-model replacement untouched");
            }
            Check(seller.Choose(PoseSession.ListItem,tick,0,1),"list replacement assembly");
            Pump();
            Check(host.Offers[0].Token!=0 && host.Offers[0].Token!=stale.Token,"replacement requires fresh review");
            seller.DisconnectHub();
            Thread.Sleep(20);
            host.Pump(tick+300);
            Check(host.Offers.All(x=>x.Token==0) && wallets.Account(seller.LocalId).Stash.Count==1,"delist on disconnect");
            Console.WriteLine("PASS four-player UDP trading, preview validation, privacy, changed assembly, stale draw, competing buyers, gifts, host sale and disconnect");
        }
        finally { root.Delete(true); }
    }
}
