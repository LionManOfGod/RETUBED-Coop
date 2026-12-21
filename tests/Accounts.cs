using System;
using System.IO;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void Accounts()
    {
        var key = Guid.NewGuid();
        using (var room = new HubDiscovery(IPAddress.Loopback, 91, 654321, key))
        using (var match = new HubDiscovery(IPAddress.Loopback, 91, 654321, Guid.Empty))
        using (var wrongCode = new HubDiscovery(IPAddress.Loopback, 91, 654320, Guid.Empty))
        using (var wrongBuild = new HubDiscovery(IPAddress.Loopback, 92, 654321, Guid.Empty))
        {
            match.Poll(0, out _);
            wrongBuild.Poll(0, out _);
            wrongCode.Poll(0, out _);
            Thread.Sleep(20);
            room.Poll(20, out _);
            Thread.Sleep(20);
            Check(match.Poll(40, out var found)?.Port == 28761 && found == key &&
                wrongCode.Poll(40, out _) == null && wrongBuild.Poll(40, out _) == null, "LAN room selection");
        }
        Console.WriteLine("PASS LAN station discovery, wrong code and build mismatch");

        var path = Directory.CreateTempSubdirectory("retubed-account-");
        try
        {
            Guid profile = CampaignAccount.Profile(path.FullName);
            var slot = Path.Combine(path.FullName, "slot-1");
            var account = new CampaignAccount(slot, profile);
            var wallets = new Wallets();
            wallets.Bind(7, account);
            Check(wallets.Deposit(7, 11, 100) && !wallets.Deposit(7, 11, 100), "single deposit");
            account.Save(account.Balance, "item-one", "item-two");
            Check(!wallets.Withdraw(7, 40, () => false), "failed payout");
            Check(new CampaignAccount(slot, profile).Balance == 100, "durable refund");
            Check(wallets.Withdraw(7, 30, () => true), "successful payout");
            var reopened = new CampaignAccount(slot, CampaignAccount.Profile(path.FullName));
            var next = new Wallets();
            next.Bind(97, reopened);
            Check(next.Balance(97) == 70 && reopened.Stash.Count == 2 && reopened.Stash[1] == "item-two",
                "new session restores wallet and stash");
            Check(new CampaignAccount(slot, Guid.NewGuid()).Stash.Count == 0 &&
                new CampaignAccount(Path.Combine(path.FullName, "slot-2"), profile).Balance == 0, "slot and owner isolation");
            bool failed = false;
            try { reopened.Save(60, ""); } catch (InvalidDataException) { failed = true; }
            Check(failed && reopened.Balance == 70 && new CampaignAccount(slot, profile).Balance == 70,
                "incomplete save preserves committed state");
            var staged = Path.Combine(slot, profile.ToString("N") + ".account.new");
            using (var locked = new FileStream(staged, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                failed = false;
                try { reopened.Remove(1); } catch (IOException) { failed = true; }
                Check(failed && reopened.Stash.Count == 2 && reopened.Stash[1] == "item-two" &&
                    new CampaignAccount(slot, profile).Stash.Count == 2, "debit rollback on locked save");
            }
            reopened.Remove(1);
            var reduced = new CampaignAccount(slot, profile);
            Check(reduced.Stash.Count == 1 && reduced.Stash[0] == "item-one" && reduced.Balance == 70,
                "deployed item debited without changing wallet");
            var file = Path.Combine(slot, profile.ToString("N") + ".account");
            using (var stream = File.OpenWrite(file)) stream.SetLength(stream.Length - 1);
            failed = false;
            try { new CampaignAccount(slot, profile); } catch (InvalidDataException) { failed = true; }
            Check(failed && File.Exists(file + ".bak"), "truncation fails closed with backup");
            Console.WriteLine("PASS persistent wallets, failed payouts, stash reload, slot isolation and interrupted writes");

            var room = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            using var host = new PoseSession(room, 1, bind) { CampaignEnabled = true };
            using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint);
            using var rival = new PoseSession(room, 1, bind, host.LocalEndpoint);
            host.SetProfile(Guid.NewGuid());
            int joins = 0;
            host.ProfileJoined += (player, owner) =>
            {
                Check(player == (joins == 0 ? guest.LocalId : rival.LocalId) && owner == profile, "private binding");
                joins++;
            };
            guest.Publish(Frame(1, 0));
            Thread.Sleep(20);
            host.Pump(10);
            Check(!host.ProfilesReady, "wait for account");
            guest.SetProfile(profile);
            guest.Pump(20);
            guest.Pump(400);
            Thread.Sleep(20);
            host.Pump(410);
            Check(host.ProfilesReady && joins == 1, "bind exactly once");
            var gear = new System.Collections.Generic.List<uint> { 9, 12, 13, 14, 15, 16, 17 };
            host.ReadStash = p => p == guest.LocalId ? gear.ToArray() : Array.Empty<uint>();
            int moves = 0;
            host.MoveStashItem = (p, i, item, epoch, now) =>
            {
                Check(p == guest.LocalId, "private owner");
                moves++;
                if (i < 0) gear.Add(42);
                else gear.RemoveAt(i);
                return true;
            };
            host.Pump(420);
            Thread.Sleep(20);
            guest.CampaignEnabled = true;
            guest.Pump(430);
            Check(host.StashCount == 0 && guest.StashCount == 7 && guest.Visible[0] == 9, "private pages");
            Check(guest.Choose(0, 440) && !guest.Choose(1, 440), "one pending action");
            guest.Pump(440);
            guest.Pump(600);
            Thread.Sleep(20);
            host.Pump(615);
            Thread.Sleep(20);
            guest.Pump(630);
            Check(moves == 1 && guest.Visible[0] == 12, "duplicate withdrawal applied once");
            long tick = 650;
            foreach (int action in new[] { PoseSession.Deposit, PoseSession.Next })
            {
                Check(guest.Choose(action, tick, 2, 1), "queue action");
                guest.Pump(tick);
                Thread.Sleep(20);
                host.Pump(tick + 10);
                Thread.Sleep(20);
                guest.Pump(tick + 20);
                tick += 30;
            }
            Check(moves == 2 && guest.PageStart == 6 && guest.Visible[0] == 42, "deposit and paging");
            Console.WriteLine("PASS private stash pages, withdrawal retries, deposit and paging");
            rival.Publish(Frame(1, 950));
            rival.SetProfile(profile);
            rival.Pump(960);
            Thread.Sleep(20);
            host.Pump(970);
            Check(!host.ProfilesReady && joins == 1, "reject duplicate profile");
            Console.WriteLine("PASS private campaign profile binding, retries and duplicate refusal");
            guest.DisconnectHub();
            guest.Publish(Frame(2, 1000));
            Thread.Sleep(20);
            host.Pump(1010);
            Check(!host.Tracks.ContainsKey(guest.LocalId), "disconnected pose ignored");
            rival.Pump(1400);
            Thread.Sleep(20);
            host.Pump(1410);
            Check(joins == 2 && host.ProfilesReady, "same profile rejoined after disconnect");
            host.DisconnectHub();
            Thread.Sleep(20);
            rival.Pump(1420);
            Check(rival.HubClosed, "host disconnect closes room");
            Console.WriteLine("PASS Hub disconnect, stale pose, profile rejoin and host close");
        }
        finally { path.Delete(true); }
    }
}
