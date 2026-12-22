using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void CompetingCashGrips(string folder)
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        CampaignAccount Open(Guid id) => new CampaignAccount(folder,id);
        var wallet = new Wallets();
        wallet.Bind(2,Open(first));
        wallet.Bind(4,Open(second));
        var tracks = new System.Collections.Generic.Dictionary<ulong,RemoteTrack> {
            [4] = new RemoteTrack(), [2] = new RemoteTrack()
        };
        var coin = new ItemLease(71);
        var head = new TrackedPose(0,1,0,0,0,0,1);
        var slot = new TrackedPose(0,1,.4f,0,0,0,1);
        PoseFrame Reach(uint seq,uint epoch,float z=.4f) => new PoseFrame(seq,seq*33,head,head,
            new TrackedPose(0,1,z,0,0,0,1),rightGrip:epoch == 0 ? default : new Grip(71,epoch));
        void Tick(long t) => coin.Resolve(tracks,t,slot,_=>true,(_,_)=>true);
        bool Contact(long t) => wallet.Deposit(coin.ConfirmedHolder(tracks,t),71,50);

        Check(tracks[4].Accept(Reach(1,1),10) && tracks[2].Accept(Reach(1,1),10),"both reach for cash");
        Tick(10);
        Check(coin.ConfirmedHolder(tracks,210)==2 && !Contact(211),"tie breaks by player ID and lost poses expire");
        Check(tracks[2].Accept(Reach(5,1,2),220) && !Contact(220),"out-of-reach grip cannot pay before next physics step");
        Check(tracks[2].Accept(Reach(6,1),230),"valid grip restored");
        bool blocked = false;
        using (wallet.Account(2).LockDepositTrial())
        {
            try { Contact(230); }
            catch (IOException) { blocked = true; }
        }
        Check(blocked && wallet.Balance(2)==0,"save lock leaves coin unpaid");
        Check(tracks[2].Accept(Reach(8,0),240) && !tracks[2].Accept(Reach(7,1),241) &&
            !Contact(241),"old grip cannot undo release");
        Tick(242);
        Check(tracks[4].Accept(Reach(9,1),250),"contender retries with stale grip");
        Tick(250);
        Check(coin.Owner==0 && !Contact(250),"old epoch cannot take released coin");
        Check(tracks[4].Accept(Reach(11,coin.Epoch),300),"contender sees released coin");
        Tick(300);
        Check(tracks[4].Accept(Reach(12,coin.Epoch),510),"contender keeps holding through cooldown");
        Tick(510);
        Check(tracks[2].Accept(Reach(12,1),710) && tracks[4].Accept(Reach(13,coin.Epoch),730),"retry after cooldown");
        Tick(731);
        Check(Contact(731) && !Contact(732) && Open(first).Balance==0 && Open(second).Balance==50,
            "only new holder paid once after failed contact");
        Console.WriteLine("PASS competing ATM grips, missing poses, delayed release and saved retry after transfer");
    }

    static void CashPayout()
    {
        var folder = Path.Combine(Path.GetTempPath(),"coop-atm-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            CompetingCashGrips(Path.Combine(folder,"competing"));
            var owner = Guid.NewGuid();
            CampaignAccount Open() => new CampaignAccount(folder,owner);
            var account = Open();
            account.Save(100,"tool");
            var wallet = new Wallets();
            wallet.Bind(7,account);
            int coins = 0, discarded = 0;
            Action Stage()
            {
                Check(Open().Balance == 100 && wallet.Balance(7) == 30,
                    "host restart during cash creation preserves disk total but holds live funds");
                Check(!wallet.PayCash(7,1,Stage) && !wallet.Withdraw(7,31,() => true),
                    "no second cash payout or spend of funds on hold");
                coins++;
                return () => { coins--; discarded++; };
            }
            Check(wallet.Reserve(7,40) && !wallet.PayCash(7,61,Stage) &&
                !wallet.PayCash(7,30,() => null) && wallet.Balance(7) == 60 && Open().Balance == 100,
                "unavailable cash cannot debit balance or loadout hold");
            bool failed = false;
            try { wallet.PayCash(7,30,() => throw new InvalidOperationException("spawn")); }
            catch (InvalidOperationException) { failed = true; }
            Check(failed && wallet.Balance(7) == 60 && Open().Balance == 100,"failed spawn releases temporary hold");
            failed = false;
            string staging = Path.Combine(folder,owner.ToString("N") + ".account.new");
            using (var locked = new FileStream(staging,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                try { wallet.PayCash(7,30,Stage); }
                catch (IOException) { failed = true; }
                Check(failed && discarded == 1 && coins == 0 && wallet.Balance(7) == 60 && Open().Balance == 100,
                    "locked account retracts cash without another disk write");
            }
            Check(wallet.PayCash(7,30,Stage) && coins == 1 && discarded == 1 && wallet.Balance(7) == 30 &&
                Open().Balance == 70 && Open().Stash[0] == "tool","exactly one committed cash payout");
            Check(wallet.Commit(7) && Open().Balance == 30,"original loadout hold survives ATM payout");
            foreach (bool host in new[] { true,false })
            {
                string slot = Path.Combine(folder,host ? "slot-1" : "slot-2");
                string bank = Path.Combine(slot,host ? "host" : "guests");
                CampaignAccount Saved() => new CampaignAccount(bank,owner);
                var buyer = Saved();
                buyer.Save(100,"kept");
                var wallets = new Wallets();
                wallets.Bind(8,buyer);
                var records = new CampaignStock(slot);
                var receipt = Guid.NewGuid();
                const uint machine = 911, product = 201;
                int loose = 0;
                Action Spawn()
                {
                    Check(wallets.Balance(8) == 10 && Saved().Balance == 100,
                        "pending cash reserves funds without committing early");
                    loose++;
                    return () => loose--;
                }
                bool Pay() => records.PayCash(wallets,8,host,machine,50,product,receipt,Spawn);
                Check(wallets.Reserve(8,40),"reserve campaign loadout");
                using (records.LockPickupTrial())
                {
                    bool denied = false;
                    try { Pay(); } catch (IOException) { denied = true; }
                    Check(denied && loose == 0 && wallets.Balance(8) == 60 && Saved().Balance == 100,
                        "locked ATM journal retracts the coin");
                }
                Check(Pay() && loose == 1 && wallets.Balance(8) == 10 && Saved().Balance == 50,
                    "Hub withdrawal commits one public payout");
                records = records.Reopen();
                var payout = records.Deliveries.Single();
                Check(payout.Shop == CampaignStock.OutletKey(machine,50) && payout.Id == receipt &&
                    payout.Product == product && Saved().Stash.Single() == "kept","cash identity survives process loss");
                Check(payout.MatchesCash(machine,50,product,false) &&
                    !payout.MatchesCash(machine+1,50,product,false) &&
                    !payout.MatchesCash(machine+1,100,product,true) &&
                    !payout.MatchesCash(machine+1,50,product+1,true) &&
                    records.Reopen().Deliveries.Single().MatchesCash(machine+1,50,product,true) &&
                    Saved().Balance == 50,"only a sole relocated ATM can restore identical outstanding cash");
                foreach (string invalidKey in new[] { "shop", "atm/0000038f/50", "atm/0000038F/050", "atm/notanid!/50" })
                    Check(!new CampaignStock.Delivery(receipt,invalidKey,product,payout.Pose).MatchesCash(machine+1,50,product,true),
                        "shop and malformed receipts cannot become ATM cash");
                wallets.Cancel(8);
                Check(!records.PayCash(wallets,8,host,machine,50,product,receipt,() =>
                    { loose++; return () => loose--; }) && loose == 1 && Saved().Balance == 50,
                    "a pending payout cannot charge twice");
                records.CompletedLevel();
                Check(records.Collect(receipt) && !records.Reopen().Collect(receipt) &&
                    Saved().Balance == 50,"pickup clears only the outstanding payment");

                // A blocked deposit must leave the public coin eligible for a
                // later holder. Repeated trigger callbacks must not reserve it.
                string otherBank = Path.Combine(slot,host ? "guests" : "host");
                var otherOwner = Guid.NewGuid();
                CampaignAccount Other() => new CampaignAccount(otherBank,otherOwner);
                var recipient = Other();
                recipient.Save(20,"other gear");
                wallets.Bind(9,recipient);
                const uint coin = 0xffff0011;
                Check(wallets.Reserve(8,35) && wallets.Reserve(9,5),"reserve both loadouts before deposit");
                using (var locked = new FileStream(Path.Combine(bank,owner.ToString("N")+".account.new"),
                    FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
                {
                    for (int attempt=0; attempt<2; attempt++)
                    {
                        bool blocked = false;
                        try { wallets.Deposit(8,coin,50); } catch (IOException) { blocked = true; }
                        Check(blocked && wallets.Balance(8) == 15 && wallets.Balance(9) == 15 &&
                            Saved().Balance == 50 && Other().Balance == 20,
                            "locked deposit leaves both wallets and reservations unchanged on retry");
                    }
                }
                Check(wallets.Deposit(9,coin,50) && !wallets.Deposit(8,coin,50) && !wallets.Deposit(9,coin,50),
                    "only the new holder receives the coin after an unsuccessful deposit");
                var original = Saved();
                var credited = Other();
                Check(wallets.Balance(8) == 15 && wallets.Balance(9) == 65 && original.Balance == 50 &&
                    credited.Balance == 70 && original.Stash.Single() == "kept" &&
                    credited.Stash.Single() == "other gear" && !records.Reopen().Deliveries.Any(),
                    "exactly one durable deposit without replaying the public payout or moving either stash");
            }
            foreach (bool host in new[] { true,false })
            {
                var bank = Path.Combine(folder,"deposit-recovery",host ? "host" : "guests");
                var id = Guid.NewGuid();
                CampaignAccount ReadHolder() => new CampaignAccount(bank,id);
                var holder = ReadHolder();
                holder.Save(25,"kept");
                holder.Reward("completed",5,1,2,3,4,Array.Empty<string>());
                var payouts = new Wallets();
                payouts.Bind(3,holder);
                var contenderId = Guid.NewGuid();
                CampaignAccount ReadContender() => new CampaignAccount(bank,contenderId);
                payouts.Bind(4,ReadContender());
                string target = Path.Combine(bank,id.ToString("N")+".account");
                string marker = target+".deposit";
                var before = File.ReadAllBytes(target);
                bool stopped = false;
                try { payouts.Deposit(3,91,50,() => throw new OperationCanceledException()); }
                catch (OperationCanceledException) { stopped = true; }
                Check(stopped && File.Exists(marker) && before.SequenceEqual(File.ReadAllBytes(target)),
                    "deposit decision precedes replacement");
                Check(payouts.Balance(3) == 80 && holder.Balance == 80 &&
                    !payouts.Deposit(4,91,50) && !payouts.Deposit(3,91,50) &&
                    payouts.Balance(4) == 0 && !ReadContender().Exists && File.Exists(marker),
                    "interruption after commit cannot release the coin to a new holder or retry");
                var decision = File.ReadAllBytes(marker);
                var staged = File.ReadAllBytes(target+".new");
                File.WriteAllBytes(target+".new",before);
                bool rejected = false;
                try { ReadHolder(); } catch (InvalidDataException) { rejected = true; }
                Check(rejected && File.Exists(marker) && before.SequenceEqual(File.ReadAllBytes(target)),
                    "damaged deposit stage preserves prior wallet");
                File.WriteAllBytes(target+".new",staged);
                var restored = ReadHolder();
                Check(restored.Balance == 80 && restored.Paid("completed") && restored.Meat == 1 &&
                    restored.Stash.Single() == "kept" && !ReadContender().Exists &&
                    !File.Exists(marker) && !File.Exists(target+".new"),
                    "pre-credit crash restores the holder and preserves reward and stash");
                File.WriteAllBytes(marker,decision);
                Check(ReadHolder().Balance == 80 && !File.Exists(marker) && ReadHolder().Balance == 80,
                    "post-replacement recovery consumes only the decision");
                // Simulate a temporary file lock only after the commit point.
                var live = new Wallets();
                live.Bind(3,restored);
                FileStream held = null;
                try
                {
                    Check(live.Deposit(3,92,10,() => held = File.Open(target+".new",FileMode.Open,
                        FileAccess.Read,FileShare.None)) && live.Balance(3) == 90 && !live.Deposit(3,92,10) &&
                        File.Exists(marker),"accepted coin cannot be deposited twice while promotion waits");
                }
                finally { held?.Dispose(); }
                Check(live.Withdraw(3,5,() => true) && !File.Exists(marker) && ReadHolder().Balance == 85,
                    "next account write completes delayed promotion before spending");
            }
            Console.WriteLine("PASS ATM decision recovery before and after wallet replacement, lock and damaged stage");
            var group = new CampaignStock(Path.Combine(folder,"bundle"));
            const string key = "atm/00000001/50";
            var a = new CampaignStock.Delivery(Guid.NewGuid(),key,201,new TrackedPose(0,0,0,0,0,0,1));
            var b = new CampaignStock.Delivery(Guid.NewGuid(),key,201,a.Pose);
            Check(group.Purchase(wallet,7,true,0,key,CampaignStock.Restock.Always,
                Array.Empty<CampaignStock.Box>(),new[] { a,b }),"stage two coins");
            Check(!group.Collect(a.Id,a.Id) && !group.Collect(a.Id,Guid.NewGuid()) &&
                group.Reopen().Deliveries.Count == 2,"partial or duplicate multi-grab refused");
            using (group.LockPickupTrial())
            {
                bool refused = false;
                try { group.Collect(a.Id,b.Id); } catch (IOException) { refused = true; }
                Check(refused && group.Deliveries.Count == 2 && group.Reopen().Deliveries.Count == 2,
                    "failed multi-grab keeps both receipts");
            }
            Check(group.Collect(a.Id,b.Id) && group.Reopen().Deliveries.Count == 0,"multi-grab accepted once");
            // Two partial grabs overlap. The first retry after a disk failure
            // must not take the remaining coin after another holder wins.
            var c = new CampaignStock.Delivery(Guid.NewGuid(),key,201,a.Pose);
            var d = new CampaignStock.Delivery(Guid.NewGuid(),key,201,a.Pose);
            var e = new CampaignStock.Delivery(Guid.NewGuid(),key,201,a.Pose);
            var f = new CampaignStock.Delivery(Guid.NewGuid(),key,201,a.Pose);
            Check(group.Purchase(wallet,7,true,0,key,CampaignStock.Restock.Always,
                Array.Empty<CampaignStock.Box>(),new[] { c,d,e,f }),"stage overlapping public cash grabs");
            using (group.LockPickupTrial())
            {
                bool blocked = false;
                try { group.Collect(c.Id,d.Id); } catch (IOException) { blocked = true; }
                Check(blocked,"first claimant blocked by pickup journal");
            }
            Check(group.Collect(d.Id,e.Id),"second claimant collects two of four receipts");
            group = group.Reopen();
            // The valid ID comes first. Enough receipts remain to get past
            // the count guard, so a failed lookup must roll back its removal.
            Check(!group.Collect(c.Id,d.Id) && !group.Collect(e.Id,d.Id) &&
                group.Deliveries.Select(x => x.Id).ToHashSet().SetEquals(new[] { c.Id,f.Id }) &&
                group.Reopen().Deliveries.Select(x => x.Id).ToHashSet().SetEquals(new[] { c.Id,f.Id }),
                "stale overlapping retry preserves the unclaimed coin and unrelated receipt");
            Check(group.Collect(c.Id) && group.Reopen().Deliveries.Single().Id == f.Id &&
                group.Collect(f.Id) && !group.Reopen().Deliveries.Any(),
                "remaining coins can each be claimed once after the failed overlap");

            Console.WriteLine("PASS durable host and guest ATM withdrawals, reservation, lock, retry and collection");
            Console.WriteLine("PASS cash payout creation, staged debit, failed save cleanup and durable balance");
        }
        finally { Directory.Delete(folder,true); }
    }
}
