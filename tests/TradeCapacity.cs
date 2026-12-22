using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void TradeCapacity()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string slot = root.FullName, folder = Path.Combine(slot,"guests");
            var seller = Guid.NewGuid();
            var full = Guid.NewGuid();
            var winner = Guid.NewGuid();
            CampaignAccount Open(Guid id) => new CampaignAccount(folder,id);
            string FileOf(Guid id) => Path.Combine(folder,id.ToString("N")+".account");
            const int limit = 32*1024*1024;
            // Leave five bytes. A one-character listing costs six with its
            // length prefix and UTF-8 encoding. The reward ledger also counts.
            var records = Enumerable.Repeat(new string('x',4092),8192).ToArray();
            records[records.Length-1] = new string('x',4092 - 28 - 40 - 5 - 5);
            Open(full).Reward("r",100,1,2,3,4,records);
            Check(new FileInfo(FileOf(full)).Length == limit-5,"near-capacity buyer fixture");
            Open(seller).Save(20,"é");
            Open(winner).Save(100,"keep");
            var wallets = new Wallets();
            var source = Open(seller);
            wallets.Bind(1,source);
            wallets.Bind(2,Open(full));
            wallets.Bind(3,Open(winner));
            var listing = source.Stash.Single();
            Check(!CampaignAccount.Trade(slot,wallets,1,2,0,listing,60) &&
                wallets.Balance(2)==100 && wallets.Balance(1)==20 && source.Stash.Single()==listing &&
                !File.Exists(Path.Combine(slot,"trade.pending")) && !Directory.EnumerateFiles(folder,"*.trade").Any(),
                "oversized purchase declined before staging");

            bool interrupted = false;
            try
            {
                CampaignAccount.Trade(slot,wallets,1,3,0,listing,60,installed =>
                {
                    if (installed == 1) throw new OperationCanceledException();
                });
            }
            catch (OperationCanceledException) { interrupted = true; }
            Check(interrupted && Open(seller).Balance==80 && Open(winner).Balance==100,
                "second buyer won before interruption");
            CampaignAccount.RecoverTrade(slot);
            CampaignAccount.RecoverTrade(slot);
            var paid = Open(seller);
            var received = Open(winner);
            var unchanged = Open(full);
            Check(paid.Balance==80 && paid.Stash.Count==0 && received.Balance==40 &&
                received.Stash.SequenceEqual(new[]{"keep",listing}) && unchanged.Balance==100 &&
                unchanged.Paid("r") && unchanged.Stash.SequenceEqual(records),
                "only the successful buyer received the item after replay");
            Console.WriteLine("PASS over-capacity buyer declined before competing purchase and trade recovery");
        }
        finally { root.Delete(true); }
    }
}
