using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RetubedCoop;

static partial class Program
{
    static void RewardWriteFailures()
    {
        var root = Directory.CreateTempSubdirectory("coop-journal-").FullName;
        try
        {
            var slot = Path.Combine(root,"slot-1");
            var host = Guid.NewGuid();
            var guest = Guid.NewGuid();
            var late = Guid.NewGuid();
            int writes = 0;
            var warnings = new List<string>();
            CampaignAccount Read(Guid owner,bool isHost) =>
                new CampaignAccount(Path.Combine(slot,isHost ? "host" : "guests"),owner);
            var buffer = new RewardJournal.SessionBuffer();
            RewardJournal Open(string directory = null) => new RewardJournal(directory ?? slot,
                text => JsonSerializer.Deserialize<Payout>(text),Read,account => writes++,warnings.Add,buffer);
            string Encode(Payout order) => JsonSerializer.Serialize(order);
            Payout Order(string receipt) => new Payout {
                Receipt=receipt,Host=host,Guests=new[]{guest},Items=new[]{"original-" + receipt},
                Money=7,Meat=1,Metal=2,Mustard=3,Experience=5
            };

            // Simulate loss of the entire save directory after the session starts.
            var journal = Open();
            File.WriteAllText(slot,"unrelated");
            var first = Order("one");
            journal.Submit(first,Encode);
            first.Guests[0] = late;
            first.Items[0] = "reroll";
            first.Money = 100;
            journal.Submit(first,Encode);
            journal.Submit(Order("two"),Encode);
            Check(journal.Count == 2 && journal.HasUnsaved && !journal.FlushUnsaved() &&
                journal.Has("one") && warnings.Count == 2 && writes == 0 &&
                File.ReadAllText(slot) == "unrelated","blocked journal prevents premature payment");
            Check(Open(Path.Combine(root,"slot-2")).Count == 0,"unsaved payments cannot move between slots");
            journal = Open();
            Check(journal.HasUnsaved && journal.Count == 2 && writes == 0,"unwritten payouts survive Hub session rebuild");
            File.Delete(slot);
            journal.Retry(4999);
            Check(writes == 0,"Hub rebuild keeps retry interval");
            journal.Retry(5000);
            var saved = Read(guest,false);
            Check(journal.Count == 0 && !journal.HasUnsaved && writes == 4 && !Read(late,false).Exists &&
                saved.Balance == 14 && saved.Experience == 10 && saved.Paid("one") && saved.Paid("two") &&
                saved.Stash.OrderBy(x=>x).SequenceEqual(new[]{"original-one","original-two"}) &&
                Read(host,true).Stash.SequenceEqual(saved.Stash),"retry preserves original roll and profiles");

            // A stale staging file belongs to another write. Leave its bytes intact.
            string staged = Path.Combine(slot,"work-order.pending.new");
            File.WriteAllText(staged,"previous attempt");
            using (File.Open(Path.Combine(slot,"guests",guest.ToString("N")+".account.new"),
                FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                journal.Submit(Order("three"),Encode);
                Check(journal.Count == 1 && !journal.HasUnsaved && writes == 5 &&
                    Read(host,true).Paid("three") && !Read(guest,false).Paid("three") &&
                    Directory.GetFiles(Path.Combine(slot,"host"),"work-order-*.pending").Length == 1,
                    "fallback journal exists before partial payment");
            }
            buffer = new RewardJournal.SessionBuffer(); // A fresh process has no in-memory work.
            journal = Open();
            Check(journal.Count == 0 && writes == 6 && File.ReadAllText(staged) == "previous attempt" &&
                Read(guest,false).Balance == 21 && Read(host,true).Balance == 21 &&
                !Directory.GetFiles(slot,"work-order*.pending",SearchOption.AllDirectories).Any(),
                "fallback recovery only pays the remaining player");
            File.Delete(staged);
            journal.Submit(Order("four"),Encode);
            Check(writes == 8 && Read(guest,false).Balance == 28 && Read(host,true).Balance == 28 &&
                !journal.HasUnsaved,"normal payout after storage recovery");
        }
        finally { Directory.Delete(root,true); }
        Console.WriteLine("PASS initial reward write failure, frozen recipients, fallback restart and stale staging file");
    }

    static void RewardJournalTests()
    {
        RewardWriteFailures();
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
