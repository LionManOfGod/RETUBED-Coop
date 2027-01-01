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

    // A guest's item in the Hub ends up in exactly one place, whatever is lost.
    static void HubLoanTest()
    {
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        var room = Guid.NewGuid();
        using var host = new PoseSession(room, 1, bind);
        using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint);
        host.CampaignEnabled = guest.CampaignEnabled = true;
        host.SetProfile(Guid.NewGuid());
        guest.SetProfile(Guid.NewGuid());
        uint sequence = 0;
        long now = 0;
        bool hostReads = true;
        void Step()
        {
            now += 50;
            guest.Publish(Frame(++sequence, (uint)now));
            guest.Pump(now);
            Thread.Sleep(2);
            if (!hostReads) return;
            host.Publish(Frame(sequence, (uint)now));
            host.Pump(now);
            Thread.Sleep(2);
            guest.Pump(now);
        }
        void Until(Func<bool> done, string what)
        {
            for (int i = 0; i < 200; i++) { if (done()) return; Step(); }
            Check(false, what);
        }
        for (int i = 0; i < 20; i++) Step();
        var random = new Random(9);
        (Guid Id, byte[] Data) Offer(int size)
        {
            var data = new byte[size];
            random.NextBytes(data);
            var id = Guid.NewGuid();
            Check(guest.Lend(id, data), "offer accepted locally");
            Check(!guest.Lend(id, data), "an item is offered once");
            return (id, data);
        }
        Guid got = default;
        byte[] body = null;
        ulong owner = 0;
        bool Arrive() => host.NextLoan(out got, out owner, out body);
        LoanState? State(Guid id) => guest.Lent(id, out _);

        foreach (int size in new[] { 1, 1000, 1001, 90000 })
        {
            var item = Offer(size);
            Until(Arrive, "offer arrives");
            Check(got == item.Id && owner == guest.LocalId && body.SequenceEqual(item.Data), "offer bytes and owner");
            Check(!Arrive(), "offer is placed once");
            got = item.Id;
            host.AnswerLoan(got, LoanState.Placed, 7);
            Until(() => State(got) == LoanState.Placed, "placed");
            Check(guest.Lent(got, out uint shown) != null && shown == 7, "guest knows the shared item");
            for (int i = 0; i < 100; i++) Step();
            Check(State(got) == LoanState.Placed && !host.WantsBack(got), "a quiet loan stays placed");
            host.AnswerLoan(got, LoanState.Settled);
            Until(() => State(got) == LoanState.Settled, "settled");
            guest.CloseLoan(got);
        }

        // The final answer is lost while the guest cannot be heard.
        var lost = Offer(500);
        Until(Arrive, "second offer");
        host.AnswerLoan(got, LoanState.Placed, 8);
        Until(() => State(lost.Id) == LoanState.Placed, "placed again");
        host.AnswerLoan(got, LoanState.Settled);
        Drain(guest);
        Check(State(lost.Id) == LoanState.Placed, "answer was lost");
        Until(() => State(lost.Id) == LoanState.Settled, "guest asks and learns the item was kept");
        guest.CloseLoan(lost.Id);

        // Asking back an item somebody kept cannot bring a second copy.
        var back = Offer(500);
        Until(Arrive, "third offer");
        host.AnswerLoan(got, LoanState.Placed, 9);
        Until(() => State(back.Id) == LoanState.Placed, "third placed");
        guest.AskBack(back.Id);
        Until(() => host.WantsBack(back.Id), "host hears the request");
        Check(State(back.Id) == LoanState.Placed, "the guest waits for the answer");
        host.AnswerLoan(back.Id, LoanState.Returned);
        Until(() => State(back.Id) == LoanState.Returned, "returned");
        guest.CloseLoan(back.Id);

        // Withdrawn before the host used it.
        hostReads = false;
        var early = Offer(300);
        guest.AskBack(early.Id);
        for (int i = 0; i < 3; i++) Step();
        hostReads = true;
        Until(() => State(early.Id) == LoanState.Returned, "early withdrawal");
        Check(!Arrive(), "withdrawn offer is never placed");
        guest.CloseLoan(early.Id);
        Check(!guest.Lend(Guid.NewGuid(), new byte[PoseSession.MaxLoan+1]) && !host.Lend(Guid.NewGuid(), new byte[4]), "offer limits");
    }

    static void LoadoutTest()
    {
        foreach (var outcome in new[] { "enter","timeout","wrong-layout","drop","dispose","denied","no-entry" })
            GuestKitSale(outcome);
        Console.WriteLine("PASS guest loadout retries, first entry, failed load, free fallback and durable cancellation");
    }

    static void GuestKitSale(string outcome)
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        var room = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var temp = Directory.CreateTempSubdirectory("coop-guest-kit-");
        try
        {
            var wallets = new Wallets();
            var account = new CampaignAccount(temp.FullName,profile);
            account.Save(50);
            int Saved() => new CampaignAccount(temp.FullName,profile).Balance;
            int requests = 0, commits = 0;
            ulong player;
            using (var host = new PoseSession(room,1,bind) { CampaignEnabled = true })
            using (var guest = new PoseSession(room,1,bind,host.LocalEndpoint) { CampaignEnabled = true })
            {
                player = guest.LocalId;
                wallets.Bind(player,account);
                host.LoadoutWallets = wallets;
                host.ValidLoadoutPrice = (loadout,price) =>
                {
                    requests++;
                    return loadout == 9 && price == 30;
                };
                host.GuestKitCommitted = (id,loadout) =>
                {
                    Check(id == player && loadout == 9,"correct guest kit");
                    commits++;
                };
                uint sequence = 0;
                long now = 0;
                void Step(bool answers = true, bool pose = false)
                {
                    now += 50;
                    ++sequence;
                    if (pose || !guest.CampaignSeed.HasValue) guest.Publish(Frame(sequence,(uint)now));
                    guest.Pump(now);
                    Thread.Sleep(2);
                    host.Publish(Frame(sequence,(uint)now));
                    host.Pump(now);
                    Thread.Sleep(2);
                    if (answers) guest.Pump(now); else Drain(guest);
                }
                Step(); Step();
                host.PublishBalances(wallets);
                Step();
                Check(guest.LocalBalance == 50 && !guest.AskLoadout(9,30,now),"no kit sale before travel");
                host.StartCampaign(501,now);
                for (int i=0;i<100 && !guest.CampaignSeed.HasValue;i++) Step();
                Check(!guest.AskLoadout(9,51,now) && guest.AskLoadout(9,outcome=="denied" ? 10 : 30,now),
                    "guest requests kit with enough funds");
                for (int i=0;i<12;i++) Step(false);
                Check(requests == 1 && guest.LoadoutPaid == null && commits == 0 && Saved() == 50 &&
                    wallets.Balance(player) == (outcome == "denied" ? 50 : 20),"lost replies leave the saved balance intact");
                if (outcome != "timeout")
                {
                    for (int i=0;i<40 && guest.LoadoutPaid == null;i++) Step();
                    Check(guest.LoadoutPaid == (outcome != "denied") && requests == 1,"guest receives original answer");
                }
                guest.CloseLoadout();
                Check(guest.Guard.Pay(30,now) == 0,"no authorization before play");
                if (outcome == "drop")
                {
                    host.ConfirmLayout(5);
                    host.Pump(now+500);
                    host.Pump(now+32000);
                    Check(host.DroppedLoaders == 1 && host.Playing && wallets.Balance(player) == 50,"dropped loader refunded");
                }
                else if (outcome != "dispose")
                {
                    guest.ConfirmLayout(outcome == "wrong-layout" ? 6u : 5u);
                    host.ConfirmLayout(5);
                    for (int i=0;i<60 && !guest.Playing && !guest.TravelFailed;i++) Step();
                    Check(host.TravelFailed == (outcome == "wrong-layout") && guest.Playing == !host.TravelFailed,
                        "layout decided "+outcome);
                    Check(commits == 0 && Saved() == 50,"no durable charge until entry");
                    Check(!guest.AskLoadout(8,10,now),"cannot change kit after loading");
                    if (outcome != "no-entry")
                    {
                        for (int i=0;i<12;i++) Step(pose:true);
                        int price = outcome == "enter" ? 30 : 0;
                        Check(guest.Guard.Pay(60,now) == price && guest.Guard.Pay(60,now) == 0,"save authorizes only the accepted charge");
                        Check(commits == (price==0 ? 0 : 1) && wallets.Balance(player) == 50-price && Saved() == 50-price,
                            "repeated poses and cancellation "+outcome);
                    }
                }
            }
            int expected = outcome == "enter" ? 20 : 50;
            Check(wallets.Balance(player) == expected && Saved() == expected && !wallets.Commit(player),
                "no lingering hold after "+outcome);
        }
        finally { temp.Delete(true); }
    }

    // In a facility the item moves to whoever holds it, and is never in two places.
    static void HandoverTest()
    {
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        var room = Guid.NewGuid();
        using var host = new PoseSession(room, 1, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint) { CampaignEnabled = true };
        uint sequence = 0;
        long now = 0;
        bool hostReads = true;
        void Step()
        {
            now += 50;
            guest.Publish(Frame(++sequence, (uint)now));
            guest.Pump(now);
            Thread.Sleep(2);
            if (!hostReads) return;
            host.Publish(Frame(sequence, (uint)now));
            host.Pump(now);
            Thread.Sleep(2);
            guest.Pump(now);
        }
        void Until(Func<bool> done, string what)
        {
            for (int i = 0; i < 200; i++) { if (done()) return; Step(); }
            Check(false, what);
        }
        Step(); Step();
        // The Hub shares real items too. One the guest already has can be recalled.
        var loan = Guid.NewGuid();
        Check(host.Give(guest.LocalId, loan, new byte[4]), "gift in the Hub");
        Until(() => guest.NextGift(out _, out _), "Hub gift arrives");
        guest.AnswerGift(loan, true);
        Until(() => host.Given(loan) == GiftState.Taken, "Hub gift taken");
        host.CloseGift(loan);
        Guid recalled = default;
        host.Recall(guest.LocalId, loan);
        Until(() => guest.NextRevocation(out recalled), "Hub gift recalled");
        Check(recalled == loan, "the right Hub gift is recalled");
        for (int i = 0; i < 100; i++) Step();
        while (guest.NextRevocation(out _)) { }
        for (int i = 0; i < 100; i++) Step();
        Check(!guest.NextRevocation(out _), "a recall ends once the guest answers");
        host.StartCampaign(501, now);
        Until(() => guest.CampaignSeed.HasValue, "guest travels");
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        Until(() => host.Playing && guest.Playing, "facility starts");
        for (int i = 0; i < 10; i++) Step();
        var random = new Random(4);
        (Guid Id, byte[] Data) Send(int size)
        {
            var data = new byte[size];
            random.NextBytes(data);
            var id = Guid.NewGuid();
            Check(host.Give(guest.LocalId, id, data) && !host.Give(guest.LocalId, id, data), "a gift is sent once");
            return (id, data);
        }
        Guid got = default;
        byte[] body = null;
        bool Arrive() => guest.NextGift(out got, out body);
        foreach (int size in new[] { 1, 1000, 1001, 90000 })
        {
            var item = Send(size);
            Until(Arrive, "gift arrives");
            Check(got == item.Id && body.SequenceEqual(item.Data) && !Arrive(), "gift bytes, once");
            Check(host.Given(item.Id) == GiftState.Sending, "the host keeps its copy until the guest answers");
            guest.AnswerGift(item.Id, true);
            Until(() => host.Given(item.Id) == GiftState.Taken, "gift taken");
            host.CloseGift(item.Id);
        }

        // The answer is lost. The host asks again and gets the same one.
        var lost = Send(500);
        Until(Arrive, "gift before a lost answer");
        guest.AnswerGift(got, true);
        Drain(host);
        Check(host.Given(lost.Id) == GiftState.Sending, "answer was lost");
        Until(() => host.Given(lost.Id) == GiftState.Taken, "answer is repeated");
        Check(!Arrive(), "a repeated gift is not used twice");
        host.CloseGift(lost.Id);

        var bad = Send(500);
        Until(Arrive, "gift the guest cannot use");
        guest.AnswerGift(got, false);
        Until(() => host.Given(bad.Id) == GiftState.Refused, "gift refused");
        host.CloseGift(bad.Id);

        // Withdrawn before the guest saw it.
        var early = Send(300);
        host.WithdrawGift(early.Id);
        Until(() => host.Given(early.Id) == GiftState.Refused, "gift withdrawn");
        Check(!Arrive(), "a withdrawn gift is never used");
        host.CloseGift(early.Id);

        // The host gave up and put its copy back, so the guest's has to go.
        var late = Send(300);
        Until(Arrive, "gift before a long silence");
        host.CloseGift(late.Id, true);
        guest.AnswerGift(got, true);
        Guid gone = default;
        Until(() => guest.NextRevocation(out gone), "late answer is revoked");
        Check(gone == late.Id, "the right gift is revoked");

        // Letting go works in the facility too.
        var back = Guid.NewGuid();
        Check(guest.Lend(back, new byte[2500]), "return accepted locally");
        Until(() => host.NextLoan(out got, out _, out body), "return arrives");
        Check(got == back && body.Length == 2500, "return bytes");
        host.AnswerLoan(back, LoanState.Settled);
        Until(() => guest.Lent(back, out _) == LoanState.Settled, "return settled");
        guest.CloseLoan(back);

        // Nothing half-sent follows the players out of the level.
        Send(90000);
        guest.Lend(Guid.NewGuid(), new byte[9000]);
        Check(host.EndWipedRun(now), "run ends");
        Until(() => guest.Returning, "guest returns");
        Check(!Arrive() && !host.NextLoan(out _, out _, out _) && host.Given(lost.Id) == GiftState.Refused, "transfers end with the level");
    }

    // Reads and throws away what is waiting, as a lost packet would be.
    static void Drain(PoseSession session)
    {
        var socket = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(session);
        Thread.Sleep(5);
        var bytes = new byte[2048];
        while (socket.Poll(0, System.Net.Sockets.SelectMode.SelectRead)) { EndPoint from = new IPEndPoint(IPAddress.Loopback, 0); socket.ReceiveFrom(bytes, ref from); }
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

        for (int i = 0; i < 10; i++) Step();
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
