using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void OutletMigration()
    {
        string slot = Path.Combine(Path.GetTempPath(),"coop-atm-move-" + Guid.NewGuid().ToString("N"));
        try
        {
            const uint original = 0xABCDE001, neighbor = 0xABCDE002, moved = 0xABCDE003, other = 0xABCDE004;
            const uint product = 0xFFEEDDCC;
            var owner = Guid.NewGuid();
            CampaignAccount Open() => new CampaignAccount(Path.Combine(slot,"host"),owner);
            var account = Open();
            account.Save(125,"kept");
            var wallets = new Wallets();
            wallets.Bind(1,account);
            var stock = new CampaignStock(slot);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            Check(stock.PayCash(wallets,1,true,original,50,product,first,() => () => { }) &&
                stock.PayCash(wallets,1,true,neighbor,50,product,second,() => () => { }) &&
                Open().Balance == 25,"two equal host withdrawals before interruption");

            // Exercise the core matcher with a complete list of physical outlets.
            // Disabled machines still count against the sole-outlet fallback.
            Guid[] Matches(int physicalCount, params uint[] working) =>
                stock.Reopen().Deliveries.SelectMany(d => working
                    .Where(id => d.MatchesCash(id,50,product,physicalCount == 1))
                    .Select(_ => d.Id)).ToArray();

            Check(Matches(0).Length == 0 && Matches(2,moved,other).Length == 0 &&
                Matches(2,other,moved).Length == 0 && Matches(2,moved).Length == 0,
                "absent, ambiguous or partly offline outlets cannot redirect cash");
            stock = stock.Reopen();
            stock.CompletedLevel();
            Check(stock.Reopen().Deliveries.Count == 2 && Open().Balance == 25 &&
                Matches(2,moved,neighbor).Single() == second && Matches(2,neighbor,moved).Single() == second,
                "only the unchanged outlet can restore its own equal-value payout");
            Check(stock.Collect(second) && !stock.Reopen().Collect(second),"unchanged ATM pickup only once");
            stock = stock.Reopen();
            var pending = stock.Deliveries.Single();
            Check(pending.Id == first && pending.Shop == CampaignStock.OutletKey(original,50) &&
                pending.Product == product && Matches(2,moved,other).Length == 0 &&
                Matches(1,moved).Single() == first && stock.Reopen().Deliveries.Single().Id == first,
                "the moved receipt stays outstanding through discovery until actual pickup");
            Check(stock.Collect(first) && !stock.Reopen().Collect(first) && Matches(1,moved).Length == 0 &&
                !stock.Reopen().Deliveries.Any() && Open().Balance == 25 && Open().Stash.Single() == "kept",
                "sole replacement restores exactly once without another debit or stash change");
            Console.WriteLine("PASS absent and competing ATM outlets preserve equal-value host receipts until unique recovery");
        }
        finally { if (Directory.Exists(slot)) Directory.Delete(slot,true); }
    }
}
