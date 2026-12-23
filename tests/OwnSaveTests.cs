using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void OwnSaveCash()
    {
        var folder = Directory.CreateTempSubdirectory("coop-cash-").FullName;
        try
        {
            var owner = Guid.NewGuid();
            // A save arrives with 500. Co-op pays 40 and charges 15.
            var account = new CampaignAccount(folder, owner);
            int opened = CashLink.Open(account, folder, 500, 0);
            Check(account.Balance == 500 && account.Balance - opened == 0, "own money opens the account");
            account.Save(525);
            Check(account.Balance - opened == 25, "running co-op total");
            // The save applied all 25, then earned 100 alone.
            account = new CampaignAccount(folder, owner);
            opened = CashLink.Open(account, folder, 625, 25);
            Check(account.Balance == 625 && account.Balance - opened == 25, "solo money is current and nothing repeats");
            // The guest crashed before applying the next 10.
            account.Save(635);
            account = new CampaignAccount(folder, owner);
            opened = CashLink.Open(account, folder, 625, 25);
            Check(account.Balance == 635 && account.Balance - opened == 35, "missed payment settles later");
            // Spending more alone than co-op still owes cannot go negative.
            account.Save(0);
            account = new CampaignAccount(folder, owner);
            opened = CashLink.Open(account, folder, 5, 35);
            Check(account.Balance == 0 && account.Balance - opened == -600, "debt stops at zero");
            // Interrupt between the cash record and the account replacement.
            var other = Guid.NewGuid();
            account = new CampaignAccount(folder, other);
            CashLink.Open(account, folder, 100, 0);
            account.Save(130);
            string cash = Path.Combine(folder, other.ToString("N") + ".cash"), file = Path.Combine(folder, other.ToString("N") + ".account");
            var saved = File.ReadAllBytes(file);
            CashLink.Open(account, folder, 900, 30);
            var record = File.ReadAllBytes(cash);
            record[20] = 1;
            foreach (bool replaced in new[] { false, true })
            {
                File.WriteAllBytes(cash, record);
                if (!replaced) File.WriteAllBytes(file, saved);
                account = new CampaignAccount(folder, other);
                opened = CashLink.Open(account, folder, 900, 30);
                Check(account.Balance == 900 && account.Balance - opened == 30, "interrupted cash update");
            }
            var box = new OwnOutbox(folder, owner);
            var id = box.Stage("first");
            Check(new OwnOutbox(folder, owner).Stage("first") == id && box.Holds("first"), "delivery ID survives restart");
            Check(box.Stage("second") != id, "each item has its own ID");
            box.Clear();
            Check(new OwnOutbox(folder, owner).Id == Guid.Empty, "finished delivery");
        }
        finally { Directory.Delete(folder, true); }
    }

    // A host's totals are only requests to a guest's own save.
    static void OwnSaveGuard()
    {
        var guard = new SaveGuard();
        Check(guard.Pay(500, 0) == 0, "a host cannot take money nobody spent");
        guard.Ask(30, 0);
        Check(guard.Pay(100, 10) == 30 && guard.Pay(100, 20) == 0, "a charge stops at what was asked, once");
        guard.Ask(40, 0);
        Check(guard.Pay(15, 0) == 15 && guard.Pay(25, 0) == 25 && guard.Pay(1, 0) == 0, "a payment can arrive in parts");
        guard.Ask(10, 0);
        Check(guard.Pay(10, SaveGuard.PaymentMs + 1) == 0, "an old request expires");
        guard.Ask(7UL, 20, 0);
        guard.Ask(7UL, 900, 5);
        Check(guard.Pay(900, 5) == 20, "a raised price is not paid");
        guard.Ask(7UL, 20, 6);
        Check(guard.Pay(20, 6) == 0, "one box is paid for once");
        guard.Ask(-5, 0);
        Check(guard.Pay(5, 0) == 0, "negative request");

        Check(guard.Earn(4000) && guard.Earn(1000) && !guard.Holding, "ordinary rewards need no question");
        Check(!guard.Earn(1) && guard.Asking && guard.Question.Contains("$1"), "many small rewards still reach the limit");
        guard.Accept();
        Check(!guard.Earn(2) && guard.Asking, "approval does not cover a larger reward");
        guard.Accept();
        Check(guard.Earn(2) && !guard.Holding && guard.Earn(100), "accepted reward and a fresh allowance");
        Check(!guard.Experience(int.MaxValue) && guard.Materials(5), "limits are separate");
        guard.Accept();
        Check(!guard.Earn(1000000), "approving XP does not approve money");
        guard.Refuse();
        Check(!guard.Asking && guard.Holding && !guard.Earn(1000000) && !guard.Experience(int.MaxValue), "refused rewards stay out");
        guard.Accept();
        Check(!guard.Earn(1000000), "a refusal stands for the visit");

        guard = new SaveGuard();
        for (int i = 0; i < SaveGuard.ItemLimit; i++) { Check(guard.RoomForItem, "item allowance"); guard.StoredItem(); }
        guard.AskItem();
        Check(guard.RoomForItem && !guard.Asking, "an item the player stored needs no approval");
        guard.StoredItem();
        guard.AskItem();
        guard.CancelItem();
        Check(!guard.RoomForItem && guard.Asking, "an item flood asks first");
        guard.Accept();
        Check(guard.RoomForItem && !guard.Holding, "accepted items");
    }

    static void OwnSaveDelivery()
    {
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        var room = Guid.NewGuid();
        var folder = Directory.CreateTempSubdirectory("coop-delivery-").FullName;
        try
        {
            using var host = new PoseSession(room, 1, bind);
            using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint);
            host.CampaignEnabled = guest.CampaignEnabled = true;
            var scope = Guid.NewGuid();
            host.UploadScope = scope;
            var wallets = new Wallets();
            int bound = 0;
            host.ProfileJoined += (id, profile) =>
            {
                var cash = host.JoiningCash.Value;
                var account = new CampaignAccount(folder, profile);
                wallets.LinkCash(id, CashLink.Open(account, folder, cash.Money, cash.Applied));
                wallets.Bind(id, account);
                bound++;
            };
            host.OwnCash = key => { Check(key == scope, "host scope"); return (70, 0); };
            guest.OwnCash = key => { Check(key == scope, "guest learns the host before joining"); return (250, 0); };
            host.SetProfile(Guid.NewGuid());
            guest.SetProfile(Guid.NewGuid());
            uint sequence = 0;
            long now = 0;
            void Step()
            {
                now += 50;
                guest.Publish(Frame(++sequence, (uint)now));
                host.Publish(Frame(sequence, (uint)now));
                guest.Pump(now);
                Thread.Sleep(2);
                host.Pump(now);
                host.PublishBalances(wallets);
                Thread.Sleep(2);
                guest.Pump(now);
            }
            for (int i = 0; i < 5; i++) Step();
            Check(!guest.CashTotal.HasValue || guest.LocalBalance == 250, "unlinked account never charges a save");
            for (int i = 0; i < 40 && bound < 2; i++) Step();
            Step(); Step();
            Check(bound == 2 && host.LocalBalance == 70 && guest.LocalBalance == 250 && guest.CashTotal == 0, "both players use their own money");
            Check(wallets.Withdraw(guest.LocalId, 30, () => true), "purchase");
            Step(); Step();
            Check(guest.LocalBalance == 220 && guest.CashTotal == -30, "purchase reaches the save");

            var random = new Random(4);
            var items = new Queue<(Guid Id, byte[] Data)>();
            foreach (int size in new[] { 1, 1000, 1001, 60000 })
            {
                var data = new byte[size];
                random.NextBytes(data);
                items.Enqueue((Guid.NewGuid(), data));
            }
            var expected = items.ToArray();
            var stored = new List<(Guid Id, byte[] Data)>();
            int refusals = 3, confirmed = 0;
            host.NextDelivery = id => id == guest.LocalId && items.Count != 0 ? items.Peek() : null;
            // Repeat every delivery once, as a host does after losing the final receipt.
            host.DeliveryStored = (id, item) =>
            {
                Check(item == items.Peek().Id, "receipt matches");
                if (++confirmed % 2 == 0) items.Dequeue();
            };
            guest.HasDelivery = id => stored.Any(s => s.Id == id);
            guest.StoreDelivery = (id, data) =>
            {
                if (refusals-- > 0) return false; // The inventory was not loaded yet.
                stored.Add((id, data.ToArray()));
                return true;
            };
            for (int i = 0; i < 400 && items.Count != 0; i++) Step();
            Check(items.Count == 0 && confirmed == expected.Length * 2 && stored.Count == expected.Length, "each item stored exactly once");
            for (int i = 0; i < expected.Length; i++)
                Check(stored[i].Id == expected[i].Id && stored[i].Data.SequenceEqual(expected[i].Data), "item bytes");
        }
        finally { Directory.Delete(folder, true); }
    }
}
