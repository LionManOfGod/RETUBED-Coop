using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    // CoinSlot contact can arrive before the next host Update notices the pending
    // refund. A deposit of exactly the missing price would look like a completed
    // refund when CampaignStock compares the balance on the next open.
    static void PaymentOverlap()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (bool host in new[] { false, true })
            {
                string slot = Path.Combine(root.FullName,host ? "slot-1" : "slot-2");
                string folder = Path.Combine(slot,host ? "host" : "guests");
                string otherFolder = Path.Combine(slot,host ? "guests" : "host");
                Guid owner = Guid.NewGuid();
                string primary = Path.Combine(folder,owner.ToString("N")+".account");
                string journal = Path.Combine(slot,"stores.bin");
                const ulong player = 7, peer = 8;
                const uint coin = 301;
                const int price = 50;
                CampaignAccount Open() => new CampaignAccount(folder,owner);
                var account = Open();
                account.Reward("paid",100,1,2,3,4,new[] { "pistol" });
                var other = new CampaignAccount(otherFolder,Guid.NewGuid());
                other.Save(100,"tool");
                var wallets = new Wallets();
                wallets.Bind(player,account);
                wallets.Bind(peer,other);
                Check(wallets.Reserve(player,10),"reserve a loadout before checkout");
                var stock = new CampaignStock(slot);
                const CampaignStock.Restock rule = CampaignStock.Restock.AfterLevel;
                var box = new CampaignStock.Box(new ItemState.Offer(77,1,price),
                    new TrackedPose(0,1,0,0,0,0,1),"tools");
                var sale = new CampaignStock.Delivery(Guid.NewGuid(),"shop",77,box.Shelf);
                stock.Save("shop",rule,new[] { box });
                byte[] initial = File.ReadAllBytes(primary);
                byte[] clean = File.ReadAllBytes(journal);

                // The delivery cannot commit and Withdraw's refund cannot save.
                // Leave truncated, unpublished stages after releasing both locks.
                FileStream buyerLock = null, stockLock = null;
                FileStream Block(string path)
                {
                    var stream = new FileStream(path+".new",FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    stream.WriteByte(0x42);
                    return stream;
                }
                stock.AfterDebit = () =>
                {
                    buyerLock = Block(primary);
                    stockLock = Block(journal);
                };
                bool failed = false;
                try
                {
                    stock.Purchase(wallets,player,host,price,"shop",rule,Array.Empty<CampaignStock.Box>(),new[] { sale });
                }
                catch (IOException) { failed = buyerLock != null && stockLock != null; }
                finally
                {
                    buyerLock?.Dispose();
                    stockLock?.Dispose();
                    stock.AfterDebit = null;
                }
                Check(failed && stock.NeedsRecovery && account.Balance == 50 && Open().Balance == 50 &&
                    stock.Deliveries.Count == 0,"failed refund retained the checkout debit");
                byte[] pending = File.ReadAllBytes(journal);
                byte[] debit = File.ReadAllBytes(primary);
                Check(BitConverter.ToUInt32(pending) == 0x324B5453 && pending.Length == clean.Length+25,
                    "unresolved payment still on disk");

                bool spawned = false;
                Check(!wallets.Deposit(player,coin,price),"coin contact cannot impersonate the missing refund");
                Check(!wallets.Commit(player),"reserved loadout cannot spend the pending wallet");
                wallets.Cancel(player);
                Check(!wallets.Reserve(player,10),"cannot reserve a blocked wallet");
                Check(!wallets.Withdraw(player,10,() => { spawned = true; return true; }) &&
                    !wallets.PayCash(player,10,() => { spawned = true; return () => { }; }) && !spawned,
                    "neither delivery nor cash staging runs while recovery is required");

                void Refuse(Action action,string reason)
                {
                    bool refused = false;
                    try { action(); }
                    catch (IOException) { refused = true; }
                    Check(refused,reason);
                }
                void BlockTrade(ulong seller,ulong buyer)
                {
                    bool traded;
                    try { traded = CampaignAccount.Trade(slot,wallets,seller,buyer,0,wallets.Account(seller).Stash[0],10); }
                    catch (IOException) { traded = false; }
                    Check(!traded && !File.Exists(Path.Combine(slot,"trade.pending")),
                        "neither side can trade against a pending debit");
                }
                BlockTrade(player,peer);
                BlockTrade(peer,player);
                Refuse(() => account.Save(100),"direct save cannot mask the missing refund");
                Refuse(() => account.Remove(0),"withdrawal cannot alter the pending stash");
                Refuse(() => account.Reward("later",50,1,2,3,4,new[] { "reward" }),"reward cannot replace the refund");
                Refuse(() => account.StageTravel("carry"),"travel cannot rewrite the pending account");
                Refuse(() => account.SaveExtraction("pickup"),"extraction cannot stage an overlapping deposit");
                Refuse(() => account.CreditDeposit(100,null,out _),"direct coin credit cannot publish a decision");
                Check(account.Balance == 50 && account.Paid("paid") && !account.Paid("later") &&
                    account.Stash.SequenceEqual(new[] { "pistol" }) && other.Balance == 100 &&
                    other.Stash.SequenceEqual(new[] { "tool" }) &&
                    File.ReadAllBytes(primary).SequenceEqual(debit) && File.ReadAllBytes(primary+".bak").SequenceEqual(initial) &&
                    File.ReadAllBytes(primary+".new").SequenceEqual(new byte[] { 0x42 }) &&
                    File.ReadAllBytes(journal+".new").SequenceEqual(new byte[] { 0x42 }) &&
                    !File.Exists(primary+".deposit") && !File.Exists(primary+".extract") &&
                    File.ReadAllBytes(journal).SequenceEqual(pending),"blocked writes preserve both accounts and stages");

                using (new FileStream(primary,FileMode.Open,FileAccess.Read,FileShare.None))
                {
                    bool refused = false;
                    try { new CampaignStock(slot); }
                    catch (IOException) { refused = true; }
                    Check(refused && File.ReadAllBytes(journal).SequenceEqual(pending),
                        "locked buyer cannot clear the pending payment");
                }
                Check(File.ReadAllBytes(primary).SequenceEqual(debit) &&
                    File.ReadAllBytes(primary+".bak").SequenceEqual(initial),"locked reopen preserves original debit");
                for (int i = 0; i < 2; i++)
                {
                    stock = new CampaignStock(slot);
                    Check(!stock.NeedsRecovery && stock.Deliveries.Count == 0 &&
                        File.ReadAllBytes(journal).SequenceEqual(clean) && !File.Exists(journal+".new") &&
                        File.ReadAllBytes(primary).SequenceEqual(initial) &&
                        File.ReadAllBytes(primary+".bak").SequenceEqual(debit) && !File.Exists(primary+".new"),
                        "repeated recovery refunds one debit without publishing a parcel");
                }
                Refuse(() => account.Save(50),"stale binding cannot overwrite the recovered balance");
                Check(!wallets.Deposit(player,coin,price) && Open().Balance == 100,
                    "stale buyer must rebind after recovery");
                var restored = new Wallets();
                restored.Bind(player,Open());
                Check(restored.Deposit(player,coin,price) && !restored.Deposit(player,coin,price) &&
                    Open().Balance == 150 && Open().Stash.SequenceEqual(new[] { "pistol" }),
                    "the refunded wallet can receive the original coin exactly once");
            }
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS pending checkout excludes wallet mutations, locked reopen and single refund");
    }
}
