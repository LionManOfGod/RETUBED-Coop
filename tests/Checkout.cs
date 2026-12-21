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
                Check(stock.Purchase(wallets,7,host,100,"shop",rule,empty) &&
                    !stock.NeedsRecovery && wallets.Balance(7) == 0 && Open().Balance == 0 &&
                    new CampaignStock(slot).Read("shop").Count == 0 && Open().Stash.Count == 2,
                    "committed checkout survives restart");
                Check(!stock.Purchase(wallets,7,host,100,"shop",rule,empty),"repeat payment rejected");

                account.Save(75);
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
        Console.WriteLine("PASS store debit recovery before payment, after payment, after refund and after commit");
    }
}
