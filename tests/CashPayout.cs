using System;
using System.IO;
using RetubedCoop;

static partial class Program
{
    static void CashPayout()
    {
        var folder = Path.Combine(Path.GetTempPath(),"coop-atm-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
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
            Console.WriteLine("PASS cash payout creation, staged debit, failed save cleanup and durable balance");
        }
        finally { Directory.Delete(folder,true); }
    }
}
