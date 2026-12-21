using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RetubedCoop;

static partial class Program
{
    static void RewardJournalTests()
    {
        var slot = Directory.CreateTempSubdirectory("coop-payout-").FullName;
        try
        {
            var host = Guid.NewGuid();
            var blocked = Guid.NewGuid();
            var full = Guid.NewGuid();
            var other = Guid.NewGuid();
            string Folder(Guid id) => Path.Combine(slot,id == host ? "host" : "guests");
            CampaignAccount Load(Guid id) => new CampaignAccount(Folder(id),id);
            var live = new Dictionary<Guid,CampaignAccount>();
            foreach (var id in new[] {host,blocked,full,other}) live[id] = Load(id);
            live[full].Save(1,Enumerable.Repeat("stack",10000).ToArray());
            int changes = 0;
            var warnings = new List<string>();
            RewardJournal Open() => new RewardJournal(slot,text => JsonSerializer.Deserialize<Payout>(text),
                (id,isHost) => {
                    Check(isHost == (id == host),"payout role");
                    return live.TryGetValue(id,out var account) ? account : Load(id);
                }, account => changes++,warnings.Add);
            Payout Order(string receipt,params Guid[] guests) => new Payout {
                Receipt=receipt,Host=host,Guests=guests,Items=new[]{receipt},Money=5,
                Meat=3,Metal=4,Mustard=1,Experience=2
            };
            string Encode(Payout payout) => JsonSerializer.Serialize(payout);
            var journal = Open();
            var first = Order("first",blocked,full,other);
            using (File.Open(Path.Combine(Folder(blocked),blocked.ToString("N")+".account.new"),
                FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                journal.Submit(first,Encode);
                journal.Submit(Order("first",other),Encode);
                Check(journal.Count == 1 && changes == 2 && warnings.Count == 2 &&
                    Load(host).Balance == 5 && Load(blocked).Balance == 0 && Load(full).Balance == 1 &&
                    Load(other).Balance == 5,"failed recipients leave other rewards available");
                journal.Submit(Order("second",blocked,other),Encode);
                Check(journal.Count == 2 && changes == 4 && Load(other).Balance == 10 &&
                    Directory.GetFiles(slot,"work-order*.pending").Length == 2,"independent receipts queued");
                journal.Retry(5000);
                Check(journal.Count == 2 && changes == 4,"failed retry pays nobody twice");
            }
            // A reconnected player has a new account object with intervening activity.
            var stale = live[blocked];
            live[blocked] = Load(blocked);
            live[blocked].Save(7,"deposit");
            journal.Retry(9999);
            Check(Load(blocked).Balance == 7,"bounded retry interval");
            journal.Retry(10000);
            var restored = Load(blocked);
            Check(journal.Count == 1 && changes == 6 && stale.Balance == 0 &&
                restored.Balance == 17 && restored.Experience == 4 && restored.Metal == 8 &&
                restored.Stash.Count == 3 && restored.Stash.Contains("deposit") &&
                restored.Paid("first") && restored.Paid("second"),"live retry uses current profile");
            live.Clear();
            journal = Open();
            Check(journal.Count == 1 && changes == 6,"full account allows restart");
            var bag = Load(full);
            bag.Remove(0);
            journal.Retry(5000);
            Check(journal.Count == 0 && changes == 7 && Load(full).Stash.Last() == "first" &&
                Load(full).Balance == 6 && Load(host).Balance == 10 && Load(other).Balance == 10 &&
                !Directory.GetFiles(slot,"work-order*.pending").Any(),"making room releases the pending payout");
            File.WriteAllText(Path.Combine(slot,"work-order.pending"),Encode(first));
            Check(Open().Count == 0 && changes == 7,"paid legacy journal cleanup");
            bool rejected = false;
            try { journal.Submit(Order("duplicate",other,other),Encode); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && Load(other).Balance == 10,"invalid recipients rejected before payment");
        }
        finally { Directory.Delete(slot,true); }
        Console.WriteLine("PASS live reward retries, independent payouts, profile replacement, full stash and restart");
    }
}
