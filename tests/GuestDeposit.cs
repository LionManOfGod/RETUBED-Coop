using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void GuestDeposit()
    {
        static void Refuse<T>(Action action, string reason) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception(reason);
        }

        var root = Directory.CreateTempSubdirectory();
        try
        {
            string folder = Path.Combine(root.FullName,"guests");
            var owner = Guid.NewGuid();
            string FileOf(Guid id) => Path.Combine(folder,id.ToString("N")+".account");
            string file = FileOf(owner), stage = file+".extract", marker = file+".deposit";
            string trade = Path.Combine(root.FullName,"trade.pending");
            CampaignAccount Open() => new CampaignAccount(folder,owner);
            var buyer = Open();
            buyer.Reward("entry",20,1,2,3,25,new[] { "container" });
            var ledger = buyer.RewardId;
            bool Intact(CampaignAccount a, params string[] expected) =>
                a.Balance == 20 && a.RewardId == ledger && a.Paid("entry") && a.Experience == 25 &&
                a.Meat == 1 && a.Metal == 2 && a.Mustard == 3 && a.Stash.SequenceEqual(expected);

            var supply = Directory.CreateDirectory(Path.Combine(root.FullName,"failure")).FullName;
            var buyers = Path.Combine(supply,"guests");
            var receiver = new CampaignAccount(buyers,owner);
            receiver.Reward("entry",20,1,2,3,25,new[] { "container" });
            string heldPath;
            using (receiver.LockExtractionTrial(false))
            using (receiver.LockExtractionTrial(true))
            {
                Refuse<IOException>(() => receiver.SaveExtraction("loaded pistol"),"expected two blocked paths");
                heldPath = receiver.HoldTube(supply,"loaded pistol");
                Check(receiver.Stash.Count == 1 && new CampaignAccount(buyers,owner).Stash.Count == 1,
                    "held extraction must not acknowledge or credit");
            }
            var intact = File.ReadAllBytes(heldPath);
            File.WriteAllBytes(heldPath,intact.Take(intact.Length-1).ToArray());
            Refuse<InvalidDataException>(() => CampaignAccount.RecoverTubes(supply),"accepted damaged tube");
            File.WriteAllBytes(heldPath,intact);
            Check(CampaignAccount.RecoverTubes(supply) == 1,"held extraction missing");
            File.WriteAllBytes(heldPath,intact);
            Check(CampaignAccount.RecoverTubes(supply) == 0 && !File.Exists(heldPath),"replayed held item");
            var settled = new CampaignAccount(buyers,owner);
            Check(settled.Stash.SequenceEqual(new[] {"container","loaded pistol"}) &&
                settled.RewardId == receiver.RewardId && settled.Balance == 20 && settled.Paid("entry") &&
                settled.Experience == 25 && settled.Meat == 1 && settled.Metal == 2 && settled.Mustard == 3,
                "held extraction changed account history");
            heldPath = settled.HoldTube(supply,"another pistol");
            settled.Save(21);
            Refuse<InvalidDataException>(() => CampaignAccount.RecoverTubes(supply),"overwrote newer buyer");
            Check(new CampaignAccount(buyers,owner).Balance == 21,"changed conflicting buyer");
            Console.WriteLine("PASS blocked tube, corrupt hold, two reopens, replay and conflicting buyer");
            var stale = Open();
            int callbacks = 0;
            buyer.SaveExtraction("ordinary",() => callbacks++);
            var before = File.ReadAllBytes(file);
            Check(callbacks == 0 && Intact(Open(),"container","ordinary") &&
                !File.Exists(stage) && !File.Exists(marker),"normal extraction bypasses the fallback");
            Refuse<InvalidDataException>(() => buyer.SaveExtraction("",() => callbacks++),
                "empty extraction accepted");
            Refuse<InvalidDataException>(() => stale.SaveExtraction("stale",() => callbacks++),
                "ordinary extraction replaced a newer stash");
            using (buyer.LockDepositTrial())
            {
                Refuse<InvalidDataException>(() => stale.SaveExtraction("stale",() => callbacks++),
                    "fallback replaced a newer stash");
                File.WriteAllText(trade,"pending");
                Refuse<IOException>(() => buyer.SaveExtraction("overlap",() => callbacks++),
                    "fallback overlapped a pending trade");
                File.Delete(trade);
                using (File.Open(stage,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
                    Refuse<IOException>(() => buyer.SaveExtraction("blocked",() => callbacks++),
                        "locked fallback stage credited");
                using (File.Open(marker+".new",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
                    Refuse<IOException>(() => buyer.SaveExtraction("unpublished",() => callbacks++),
                        "locked decision credited");
                Check(callbacks == 0 && !File.Exists(marker) && before.SequenceEqual(File.ReadAllBytes(file)) &&
                    Intact(buyer,"container","ordinary") && Intact(Open(),"container","ordinary"),
                    "unpublished attempts must remain retryable and invisible on reopen");

                Refuse<OperationCanceledException>(() => buyer.SaveExtraction("pistol",() =>
                {
                    callbacks++;
                    throw new OperationCanceledException();
                }),"missing interruption after publishing guest deposit");
            }
            var decision = File.ReadAllBytes(marker);
            var saved = File.ReadAllBytes(stage);
            Check(callbacks == 1 && decision.Length == 84 && BitConverter.ToUInt32(decision,0) == 0x32504544 &&
                new Guid(decision.AsSpan(4,16)) == owner && before.SequenceEqual(File.ReadAllBytes(file)) &&
                Intact(buyer,"container","ordinary","pistol"),"DEP2 decision binds the owner before promotion");

            // An unrelated ordinary stage must never substitute for a damaged DEP2 stage.
            File.WriteAllBytes(file+".new",saved);
            File.WriteAllBytes(stage,before);
            Refuse<InvalidDataException>(() => Open(),"wrong extraction stage accepted");
            File.WriteAllBytes(stage,saved);
            File.WriteAllBytes(marker,decision.Take(decision.Length-1).ToArray());
            Refuse<InvalidDataException>(() => Open(),"truncated extraction marker accepted");
            var foreign = (byte[])decision.Clone();
            Guid.NewGuid().ToByteArray().CopyTo(foreign,4);
            File.WriteAllBytes(marker,foreign);
            Refuse<InvalidDataException>(() => Open(),"wrong extraction owner accepted");
            File.WriteAllBytes(marker,decision);
            File.WriteAllText(trade,"pending");
            Refuse<InvalidDataException>(() => Open(),"recovery ignored a competing trade decision");
            File.Delete(trade);
            File.WriteAllBytes(file,File.ReadAllBytes(file+".bak"));
            Refuse<InvalidDataException>(() => Open(),"recovery ignored mismatched starting account");
            File.WriteAllBytes(file,before);
            Check(before.SequenceEqual(File.ReadAllBytes(file)) && decision.SequenceEqual(File.ReadAllBytes(marker)),
                "rejected recovery changed the account or discarded the decision");
            File.Delete(file+".new");
            for (int pass=0;pass<2;pass++)
                Check(Intact(Open(),"container","ordinary","pistol") && !File.Exists(stage) &&
                    !File.Exists(marker) && saved.SequenceEqual(File.ReadAllBytes(file)) &&
                    before.SequenceEqual(File.ReadAllBytes(file+".bak")),"guest deposit must recover exactly once");

            // Replacing the account succeeded but the process exited before deleting its decision.
            File.WriteAllBytes(marker,decision);
            Check(Intact(Open(),"container","ordinary","pistol") && !File.Exists(marker) &&
                before.SequenceEqual(File.ReadAllBytes(file+".bak")),"post-promotion replay rewrote the backup");

            FileStream held = null;
            try
            {
                using (buyer.LockDepositTrial())
                    buyer.SaveExtraction("second",() => held = File.OpenRead(stage));
                Check(Intact(buyer,"container","ordinary","pistol","second") &&
                    (!OperatingSystem.IsWindows() || File.Exists(marker)),
                    "blocked promotion lost a committed live extraction");
            }
            finally { held?.Dispose(); }
            buyer.Save(20,"next");
            Check(!File.Exists(marker) && !File.Exists(stage) &&
                Intact(Open(),"container","ordinary","pistol","second","next"),
                "following write lost or repeated an extraction awaiting promotion");

            // Windows denies replacement when a reader permits reads but not deletion.
            // Both stages can finish writing before either replacement is possible.
            if (OperatingSystem.IsWindows())
            {
                var original = File.ReadAllBytes(file);
                byte[] committed;
                using (File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    buyer.SaveExtraction("locked-primary");
                    committed = File.ReadAllBytes(stage);
                    var pending = File.ReadAllBytes(marker);
                    Check(pending.Length == 84 && BitConverter.ToUInt32(pending,0) == 0x32504544 &&
                        original.SequenceEqual(File.ReadAllBytes(file)) &&
                        committed.SequenceEqual(File.ReadAllBytes(file+".new")) &&
                        Intact(buyer,"container","ordinary","pistol","second","next","locked-primary"),
                        "locked primary must leave both complete stages and a committed DEP2 decision");
                }
                // A valid but stale ordinary stage must not influence DEP2 recovery.
                File.WriteAllBytes(file+".new",original);
                for (int pass=0;pass<2;pass++)
                    Check(Intact(Open(),"container","ordinary","pistol","second","next","locked-primary") &&
                        !File.Exists(marker) && !File.Exists(stage) &&
                        committed.SequenceEqual(File.ReadAllBytes(file)) &&
                        original.SequenceEqual(File.ReadAllBytes(file+".bak")),
                        "reopening after primary unlock must promote only the extraction stage exactly once");
            }

            var full = new CampaignAccount(folder,Guid.NewGuid());
            full.Save(20,Enumerable.Repeat("kept",10000).ToArray());
            Refuse<InvalidDataException>(() => full.SaveExtraction("overflow",() => callbacks++),
                "full guest stash accepted an extraction");
            Check(callbacks == 1 && !File.Exists(FileOf(full.Owner)+".deposit") &&
                new CampaignAccount(folder,full.Owner).Stash.Count == 10000,
                "capacity failure should not publish a fallback decision");

            var first = new CampaignAccount(folder,Guid.NewGuid());
            using (first.LockExtractionTrial(false))
                Refuse<OperationCanceledException>(() => first.SaveExtraction("initial",
                    () => throw new OperationCanceledException()),"missing first-deposit interruption");
            Check(!File.Exists(FileOf(first.Owner)) && File.Exists(FileOf(first.Owner)+".deposit"),
                "first extraction journal must also work without a prior account");
            for (int pass=0;pass<2;pass++)
            {
                var recovered = new CampaignAccount(folder,first.Owner);
                Check(recovered.Balance == 0 && recovered.Stash.Single() == "initial" &&
                    !File.Exists(FileOf(first.Owner)+".deposit"),"first deposit not recovered exactly once");
            }
            Console.WriteLine("PASS guest extraction fallback, interruption, conflicts, promotion and receipt preservation");
        }
        finally { root.Delete(true); }
    }
}
