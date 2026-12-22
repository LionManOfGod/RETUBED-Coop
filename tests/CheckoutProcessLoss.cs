using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using RetubedCoop;

namespace RetubedCoop
{
    internal sealed partial class CampaignStock
    {
        internal bool? ExitAfterCommit;
        internal Action AfterDebit { get; set; }
        partial void ObserveDebit(bool committed)
        {
            // Exit skips the managed refund in Withdraw and the cleanup in Purchase.
            if (!committed) AfterDebit?.Invoke();
            if (ExitAfterCommit == committed) Environment.Exit(committed ? 83 : 82);
        }
    }
}

static partial class Program
{
    sealed class InterruptedSale
    {
        const string Shop = "extref://footlong.base/Store/Store_Starter";
        const CampaignStock.Restock Rule = CampaignStock.Restock.AfterLevel;
        readonly CampaignStock.Box[] boxes;
        readonly CampaignStock.Delivery order, earlier;
        readonly Guid buyer, host;
        readonly bool prior;
        readonly string slot;
        string FileFor(string role, Guid id) => Path.Combine(slot,role,id.ToString("N")+".account");
        string Wallet => FileFor("guests",buyer);
        string Other => FileFor("host",host);
        string Shelf => Path.Combine(slot,"stores.bin");

        internal InterruptedSale(string slot, Guid buyer, Guid host, Guid receipt, bool prior)
        {
            this.slot = slot;
            this.buyer = buyer;
            this.host = host;
            this.prior = prior;
            boxes = Enumerable.Range(0,17).Select(i => new CampaignStock.Box(
                new ItemState.Offer(i == 0 ? 2439917064u : (uint)i,1,420),
                new TrackedPose(i,1,0,0,0,0,1),"tools")).ToArray();
            order = new CampaignStock.Delivery(receipt,Shop,boxes[0].Offer.Product,boxes[0].Shelf);
            earlier = new CampaignStock.Delivery(host,Shop,99,boxes[1].Shelf);
        }

        internal void Write(bool? exit)
        {
            Check(!Directory.Exists(slot),"fresh checkout process slot");
            var account = new CampaignAccount(Path.Combine(slot,"guests"),buyer);
            account.Save(420,"private","spare");
            new CampaignAccount(Path.Combine(slot,"host"),host).Save(45,"unrelated");
            var stock = new CampaignStock(slot);
            stock.Save(Shop,Rule,boxes);
            var wallets = new Wallets();
            wallets.Bind(7,account);
            if (prior) Check(stock.Purchase(wallets,7,false,0,Shop,Rule,boxes,new[] { earlier }),"seed earlier parcel");
            if (!exit.HasValue) return;
            stock.ExitAfterCommit = exit;
            stock.Purchase(wallets,7,false,420,Shop,Rule,boxes.Skip(1).ToArray(),new[] { order });
            throw new Exception("Expected checkout child to exit inside the paid callback.");
        }

        internal void Verify(InterruptedSale baseline, bool committed)
        {
            static byte[] Bytes(string path) => File.ReadAllBytes(path);
            var old = Bytes(baseline.Shelf);
            var original = Bytes(baseline.Wallet);
            var debit = (byte[])original.Clone();
            Check(BitConverter.ToInt32(original,20)==420,"initial guest cash");
            Array.Clear(debit,20,4);
            void VerifyAccounts(bool paid)
            {
                Check(Bytes(Wallet).SequenceEqual(paid ? debit : original) &&
                    Bytes(Wallet+".bak").SequenceEqual(paid ? original : debit) &&
                    Bytes(Other).SequenceEqual(Bytes(baseline.Other)) && !File.Exists(Other+".bak"),
                    "exact buyer balance and stash, backup and isolated host");
            }

            // Opening CampaignStock can issue a refund. Inspect all primaries first.
            var raw = Bytes(Shelf);
            VerifyAccounts(true);
            Check(!Directory.EnumerateFiles(slot,"*.new",SearchOption.AllDirectories).Any() &&
                Bytes(Shelf+".bak").SequenceEqual(old),"no staged write, exact previous shelf");
            if (!committed)
            {
                var intent = (byte[])old.Clone();
                intent[3] = prior ? (byte)'4' : (byte)'2';
                var expected = intent.Concat(buyer.ToByteArray()).Append((byte)0)
                    .Concat(BitConverter.GetBytes(420)).Concat(BitConverter.GetBytes(0));
                Check(raw.SequenceEqual(expected),"pending sale has only original stock, prior receipts and exact debit intent");
            }
            else Check(BitConverter.ToUInt32(raw)==0x334B5453,"paid delivery is already durable");

            for (int pass=0; pass<2; pass++)
            {
                var stock = new CampaignStock(slot);
                var wallet = new CampaignAccount(Path.Combine(slot,"guests"),buyer);
                var wallets = new Wallets();
                wallets.Bind(7,wallet);
                Check(!stock.NeedsRecovery && stock.Read(Shop).SequenceEqual(boxes.Skip(committed ? 1 : 0)) &&
                    stock.Deliveries.Count == (prior ? 1 : 0) + (committed ? 1 : 0) &&
                    stock.Deliveries.Contains(earlier) == prior && stock.Deliveries.Contains(order) == committed &&
                    wallets.Balance(7) == (committed ? 0 : 420) &&
                    wallet.Stash.SequenceEqual(new[] { "private","spare" }),"exact recovered sale on open "+pass);
                Check(Bytes(Shelf).SequenceEqual(committed ? raw : old),"stable shelf after restart");
                VerifyAccounts(committed);
            }
            var reopened = new CampaignStock(slot);
            Check(reopened.Collect(order.Id)==committed && !reopened.Collect(order.Id),"only a paid receipt can be collected once");
            var final = reopened.Reopen();
            Check(final.Deliveries.Count==(prior ? 1 : 0) && final.Deliveries.Contains(earlier)==prior &&
                final.Read(Shop).SequenceEqual(boxes.Skip(committed ? 1 : 0)),"older delivery and shelves survived collection");
            VerifyAccounts(committed);
        }
    }

    static void CheckoutChild(string[] args)
    {
        Check(args.Length==6 && args[0]=="--checkout-child" && args[4] is "single" or "prior" &&
            args[5] is "debit" or "commit","unexpected test process arguments");
        var buyer = Guid.ParseExact(args[1],"N");
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        Check(root.Name=="checkout-"+args[1] && !root.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            !root.EnumerateFileSystemInfos().Any(),"empty isolated checkout fixture");
        var fixture = new InterruptedSale(Path.Combine(root.FullName,"sale"),buyer,Guid.ParseExact(args[2],"N"),
            Guid.ParseExact(args[3],"N"),args[4]=="prior");
        fixture.Write(args[5]=="commit");
    }

    static void CheckoutProcessLoss()
    {
        foreach (bool prior in new[] { false,true })
        foreach (bool committed in new[] { false,true })
        {
            var temp = Directory.CreateTempSubdirectory();
            try
            {
                var buyer = Guid.NewGuid();
                var host = Guid.NewGuid();
                var receipt = Guid.NewGuid();
                var folder = temp.CreateSubdirectory("checkout-"+buyer.ToString("N"));
                var baseline = new InterruptedSale(Path.Combine(temp.FullName,"reference"),buyer,host,receipt,prior);
                baseline.Write(null);
                var info = new ProcessStartInfo(Environment.ProcessPath) {
                    UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=folder.FullName
                };
                if (string.Equals(Path.GetFileNameWithoutExtension(info.FileName),"dotnet",StringComparison.OrdinalIgnoreCase))
                    info.ArgumentList.Add(typeof(Program).Assembly.Location);
                foreach (var arg in new[] { "--checkout-child",buyer.ToString("N"),host.ToString("N"),
                    receipt.ToString("N"),prior ? "prior" : "single",committed ? "commit" : "debit" })
                    info.ArgumentList.Add(arg);
                using var child = Process.Start(info);
                if (!child.WaitForExit(15000))
                {
                    child.Kill();
                    child.WaitForExit();
                    throw new TimeoutException("Checkout test child stalled.");
                }
                Check(child.ExitCode==(committed ? 83 : 82),"checkout child exited at requested boundary");
                new InterruptedSale(Path.Combine(folder.FullName,"sale"),buyer,host,receipt,prior).Verify(baseline,committed);
            }
            finally { temp.Delete(true); }
        }
        Console.WriteLine("PASS process loss before and after stock commit, exact refund or one delivery, prior receipt retained");
    }
}
