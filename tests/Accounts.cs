using System;
using System.IO;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void Accounts()
    {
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
                Check(player == guest.LocalId && owner == profile, "private binding");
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
            rival.Publish(Frame(1, 420));
            rival.SetProfile(profile);
            rival.Pump(430);
            Thread.Sleep(20);
            host.Pump(440);
            Check(!host.ProfilesReady && joins == 1, "reject duplicate profile");
            Console.WriteLine("PASS private campaign profile binding, retries and duplicate refusal");
        }
        finally { path.Delete(true); }
    }
}
