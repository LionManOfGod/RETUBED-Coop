using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void CheckoutRecovery()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            foreach (bool host in new[] { false,true })
            {
                string slot = Path.Combine(path.FullName,host ? "slot-1" : "slot-2");
                string folder = Path.Combine(slot,host ? "host" : "guests");
                string other = Path.Combine(slot,host ? "guests" : "host");
                var owner = Guid.NewGuid();
                CampaignAccount Open() => new CampaignAccount(folder,owner);
                var account = Open();
                account.Save(100,"pistol","magazine");
                new CampaignAccount(other,owner).Save(40,"coin");
                var stock = new CampaignStock(slot);
                var item = new CampaignStock.Box(new ItemState.Offer(77,1,100),
                    new TrackedPose(0,1,0,0,0,0,1),"tools");
                const CampaignStock.Restock rule = CampaignStock.Restock.AfterLevel;
                stock.Save("shop",rule,new[] { item });
                stock.Prepare(account,host,100);
                // Abandon the writer at the last durable boundary before debit.
                stock = new CampaignStock(slot);
                Check(!stock.NeedsRecovery && Open().Balance == 100 && stock.Read("shop").Count == 1,
                    "interrupted before debit");
                stock.Prepare(account,host,100);
                account.Save(0);
                // Prevent recovery from clearing the marker after it has refunded.
                string staging = Path.Combine(slot,"stores.bin.new");
                using (var locked = new FileStream(staging,FileMode.Create,FileAccess.Write,FileShare.None))
                {
                    bool failed = false;
                    try { new CampaignStock(slot); } catch (IOException) { failed = true; }
                    Check(failed && Open().Balance == 100,"interrupted after refund");
                }
                stock = new CampaignStock(slot);
                account = Open();
                Check(account.Balance == 100 && stock.Read("shop").Count == 1 &&
                    account.Stash.SequenceEqual(new[] { "pistol","magazine" }) &&
                    new CampaignAccount(other,owner).Balance == 40,"single refund, unchanged stash and role isolation");

                var wallets = new Wallets();
                wallets.Bind(7,account);
                var empty = Array.Empty<CampaignStock.Box>();
                Check(!stock.Purchase(wallets,7,host,101,"shop",rule,empty) && !stock.NeedsRecovery,
                    "unfunded sale has no intent");
                bool mismatch = false;
                try { stock.Purchase(wallets,7,!host,100,"shop",rule,empty); }
                catch (InvalidOperationException) { mismatch = true; }
                Check(mismatch && !stock.NeedsRecovery && Open().Balance == 100,"reject wrong account role");

                // The stock write succeeds but the account write is locked.
                using (var locked = new FileStream(Path.Combine(folder,owner.ToString("N")+".account.new"),
                    FileMode.Create,FileAccess.Write,FileShare.None))
                {
                    bool failed = false;
                    try { stock.Purchase(wallets,7,host,100,"shop",rule,empty); } catch (IOException) { failed = true; }
                    Check(failed && !stock.NeedsRecovery && wallets.Balance(7) == 100 &&
                        new CampaignStock(slot).Read("shop").Count == 1,"locked wallet cancels sale");
                }
                var first = new CampaignStock.Delivery(Guid.NewGuid(),"shop",77,item.Shelf);
                var second = new CampaignStock.Delivery(Guid.NewGuid(),"shop",77,item.Shelf);
                Check(!stock.Purchase(wallets,7,host,100,"shop",rule,empty,new[] { first,first }) &&
                    Open().Balance == 100,"duplicate parcel rejected before debit");
                Check(stock.Purchase(wallets,7,host,100,"shop",rule,empty,new[] { first,second }) &&
                    !stock.NeedsRecovery && wallets.Balance(7) == 0 && Open().Balance == 0 &&
                    new CampaignStock(slot).Read("shop").Count == 0 && Open().Stash.Count == 2,
                    "committed checkout survives restart");
                Check(!stock.Purchase(wallets,7,host,100,"shop",rule,empty),"repeat payment rejected");

                stock = stock.Reopen();
                Check(stock.Deliveries.Count == 2 && stock.Deliveries.All(x => x.Product == 77 && x.Shop == "shop") &&
                    stock.Collect(first.Id) && !stock.Collect(first.Id),"collect one paid product once after restart");
                using (var locked = new FileStream(staging,FileMode.Create,FileAccess.Write,FileShare.None))
                {
                    bool failed = false;
                    try { stock.Collect(second.Id); } catch (IOException) { failed = true; }
                    Check(failed && stock.Deliveries.Single().Id == second.Id &&
                        stock.Reopen().Deliveries.Single().Id == second.Id,"locked pickup stays recoverable");
                }
                account.Save(75);
                stock.Prepare(account,host,50);
                account.Save(25);
                stock = stock.Reopen();
                Check(Open().Balance == 75 && stock.Deliveries.Single().Id == second.Id,
                    "refund for another checkout preserves the uncollected product");
                stock.CompletedLevel();
                stock = stock.Reopen();
                Check(stock.Deliveries.Single().Id == second.Id && stock.Collect(second.Id) &&
                    stock.Reopen().Deliveries.Count == 0 && Open().Balance == 75,"restock and pickup cannot replay a sale");
                account = Open();
                stock.Prepare(account,host,50);
                account.Save(24);
                bool conflict = false;
                try { new CampaignStock(slot); } catch (InvalidDataException) { conflict = true; }
                Check(conflict && Open().Balance == 24,"never overwrite a conflicting balance");

                // A missing account also reads as zero. A full-price debit must
                // not cause recovery to create a replacement wallet.
                var missing = Path.Combine(slot,"missing");
                string missingFolder = Path.Combine(missing,host ? "host" : "guests");
                var lost = new CampaignAccount(missingFolder,owner);
                lost.Save(50);
                new CampaignStock(missing).Prepare(lost,host,50);
                string original = Path.Combine(missingFolder,owner.ToString("N")+".account");
                File.Move(original,original+".offline");
                bool absent = false;
                try { new CampaignStock(missing); } catch (InvalidDataException) { absent = true; }
                Check(absent && !File.Exists(original),"missing wallet must not be replaced");
                File.Move(original+".offline",original);
                Check(!new CampaignStock(missing).NeedsRecovery,"restoring the wallet allows recovery");

                // A payment can have the expected post-debit balance while a
                // different version of this profile owns the stash or ledger.
                string guarded = Path.Combine(slot,"guarded");
                string accounts = Path.Combine(guarded,host ? "host" : "guests");
                string primary = Path.Combine(accounts,owner.ToString("N")+".account");
                string journal = Path.Combine(guarded,"stores.bin");
                var stale = new CampaignAccount(accounts,owner);
                stale.Save(60,"rig:13","pistol:42");
                var live = new CampaignAccount(accounts,owner);
                live.Reward("quest-1",0,1,2,3,4,Array.Empty<string>());
                var guardedStock = new CampaignStock(guarded);
                bool rejected = false;
                try { guardedStock.Prepare(stale,host,35); } catch (InvalidDataException) { rejected = true; }
                Check(rejected && !File.Exists(journal) && !guardedStock.NeedsRecovery,
                    "stale wallet with same cash cannot erase a reward ledger");
                guardedStock.Prepare(live,host,35);
                live.Save(25);
                byte[] debit = File.ReadAllBytes(primary);
                byte[] originalBackup = File.ReadAllBytes(primary+".bak");
                byte[] intent = File.ReadAllBytes(journal);
                void RefuseRefund(string reason)
                {
                    var saved = File.ReadAllBytes(primary);
                    var pending = File.ReadAllBytes(journal);
                    bool refused = false;
                    try { new CampaignStock(guarded); } catch (InvalidDataException) { refused = true; }
                    Check(refused && File.ReadAllBytes(primary).SequenceEqual(saved) &&
                        File.ReadAllBytes(journal).SequenceEqual(pending),reason);
                }

                File.Move(primary+".bak",primary+".offline");
                RefuseRefund("missing pre-debit backup cannot authorize a refund");
                File.Move(primary+".offline",primary+".bak");
                using (var writer = new BinaryWriter(File.OpenWrite(journal)))
                {
                    writer.BaseStream.Seek(-8,SeekOrigin.End);
                    writer.Write(600);
                }
                RefuseRefund("damaged original balance cannot increase a refund");
                File.WriteAllBytes(journal,intent);
                live.Save(25,"magazine:43");
                File.WriteAllBytes(primary+".bak",originalBackup);
                RefuseRefund("different stash with expected balance blocks recovery");
                File.WriteAllBytes(primary,debit);
                var changed = new CampaignAccount(accounts,owner);
                changed.Reward("quest-2",0,0,0,0,0,Array.Empty<string>());
                File.WriteAllBytes(primary+".bak",originalBackup);
                RefuseRefund("different receipt set with matching balances blocks recovery");
                File.WriteAllBytes(primary,debit);
                guardedStock = new CampaignStock(guarded);
                var recovered = new CampaignAccount(accounts,owner);
                Check(!guardedStock.NeedsRecovery && recovered.Balance == 60 && recovered.Paid("quest-1") &&
                    recovered.Meat == 1 && recovered.Experience == 4 &&
                    recovered.Stash.SequenceEqual(new[] { "rig:13","pistol:42" }),
                    "restoring correct files permits refund with original gear and rewards");

                var transient = new CampaignStock(Path.Combine(slot,"transient"));
                const CampaignStock.Restock always = CampaignStock.Restock.Always;
                Check(!transient.Purchase(wallets,7,host,0,"wrong-shop",always,empty,new[] { first }) &&
                    transient.Purchase(wallets,7,host,0,"shop",always,empty,new[] { first }) &&
                    !transient.Purchase(wallets,7,host,0,"shop",always,empty,new[] { first }),
                    "shop identity and existing parcel IDs checked before free sale");
                var travel = transient;
                transient.ReloadTrial();
                Check(transient.Read("shop") == null && transient.Deliveries.Single().Id == first.Id &&
                    transient.Collect(first.Id) && !travel.Collect(first.Id) && travel.Reopen().Deliveries.Count == 0,
                    "reopening an always-restocking store keeps pickup and campaign state in sync");

                var damaged = Path.Combine(slot,"damaged");
                string damagedFolder = Path.Combine(damaged,host ? "host" : "guests");
                var damagedBuyer = new CampaignAccount(damagedFolder,owner);
                damagedBuyer.Save(20);
                new CampaignStock(damaged).Prepare(damagedBuyer,host,15);
                damagedBuyer.Save(5);
                using (var file = File.OpenWrite(Path.Combine(damaged,"stores.bin")))
                    file.SetLength(file.Length-1);
                bool truncated = false;
                try { new CampaignStock(damaged); } catch (InvalidDataException) { truncated = true; }
                Check(truncated && new CampaignAccount(damagedFolder,owner).Balance == 5,
                    "truncated payment record cannot alter a balance");
            }
        }
        finally { path.Delete(true); }
        Console.WriteLine("PASS store debit recovery, partial pickup, locked delivery, restock and duplicate collection");
    }
}
