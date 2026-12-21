using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void PartyRewards()
    {
        var slot = Directory.CreateTempSubdirectory("coop-party-reward-").FullName;
        try
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,20,bind) { CampaignEnabled = true };
            PoseSession Client() => new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
            using var a = Client();
            using var b = Client();
            using var c = Client();
            var all = new[] {a,b,c};
            var wallets = new Wallets();
            var owners = new Dictionary<ulong,Guid>();
            var ids = new Dictionary<Guid,ulong>();
            var accounts = new Dictionary<Guid,CampaignAccount>();
            host.ProfileJoined += (id,owner) => {
                var account = new CampaignAccount(Path.Combine(slot,id == host.LocalId ? "host" : "guests"),owner);
                accounts.Add(owner,account);
                ids.Add(owner,id);
                owners.Add(id,owner);
                wallets.Bind(id,account);
            };
            var journal = new RewardJournal(slot,text => JsonSerializer.Deserialize<Payout>(text),
                (owner,isHost) => accounts[owner],account => wallets.Refresh(ids[account.Owner]),
                message => throw new InvalidOperationException(message));
            void Pay(string receipt,params PoseSession[] eligible)
            {
                var members = host.RewardGuests().ToArray();
                Check(members.OrderBy(x=>x).SequenceEqual(eligible.Select(p=>p.LocalId).OrderBy(x=>x)),
                    "eligible deployed guests for " + receipt);
                var payout = new Payout {
                    Host=owners[host.LocalId],Guests=members.Select(id=>owners[id]).ToArray(),
                    Receipt=receipt,Money=17,Experience=5,Meat=1,Metal=2,Mustard=3,Items=new[]{receipt}
                };
                journal.Submit(payout,p=>JsonSerializer.Serialize(p));
                journal.Submit(payout,p=>JsonSerializer.Serialize(p));
                host.PublishBalances(wallets);
            }
            void Verify(PoseSession peer,params string[] expected)
            {
                var owner = owners[peer.LocalId];
                var saved = new CampaignAccount(Path.Combine(slot,peer == host ? "host" : "guests"),owner);
                int n = expected.Length;
                Check(saved.Stash.SequenceEqual(expected) && saved.Balance == n*17 && saved.Experience == n*5 &&
                    saved.Meat == n && saved.Metal == n*2 && saved.Mustard == n*3 &&
                    expected.All(saved.Paid),"exact party payments on disk");
            }
            void Host(long now) { Thread.Sleep(15); host.Pump(now); }
            void Pump(long now,params PoseSession[] peers)
            {
                Thread.Sleep(15);
                foreach (var peer in peers) peer.Pump(now);
            }
            void Enter(uint time,uint layout,params PoseSession[] peers)
            {
                Host(time);
                Pump(time+10,peers);
                host.ConfirmLayout(layout);
                foreach (var peer in peers) peer.ConfirmLayout(layout);
                Pump(time+20,peers);
                Host(time+30);
                Pump(time+40,peers);
                Check(host.Playing && peers.All(p=>p.Playing),"party entered " + layout);
            }
            host.SetProfile(Guid.NewGuid());
            foreach (var peer in all)
            {
                peer.SetProfile(Guid.NewGuid());
                peer.Publish(Frame(1,10));
                peer.Pump(10);
            }
            Host(20);
            Check(owners.Count == 4,"four registered profiles");
            host.StartCampaign(71,30);
            Enter(40,101,all);
            foreach (var peer in all) peer.Publish(Frame(2,100));
            Host(110);
            for (uint i=1;i<=16;i++)
            {
                uint t = 100+i*2000;
                a.Publish(Frame(2+i,t));
                b.Publish(Frame(2+i,t));
                Host(t+10);
                Pump(t+20,a,b);
            }
            Check(host.Parked(c.LocalId) && !host.HoldEquipment(c.LocalId,32130),"parked beyond grace");
            Check(host.PublishHealth(b.LocalId,new HealthSnapshot(1,0,Life.Down,20000)),"downed teammate");
            Pay("level-one",a,b,c);
            Pump(32150,a,b);
            Check(a.LocalBalance == 17 && b.LocalBalance == 17 && b.LocalHealth?.Phase == Life.Down,
                "standing and downed receive their balance");
            Verify(c,"level-one");
            host.PullExit(32200,handle:1);
            Enter(32210,102,a,b);
            // B confirmed this map, then lost connection before sending any pose.
            a.Publish(Frame(19,32300));
            Host(32310);
            a.Publish(Frame(20,34200));
            Host(34210);
            a.Publish(Frame(21,36200));
            Host(36210);
            Pay("level-two",a,b);
            host.PullExit(36220,handle:2);
            Enter(36230,103,a);
            a.Publish(Frame(22,36300));
            Host(36310);
            Pay("level-three",a);
            Verify(host,"level-one","level-two","level-three");
            Verify(a,"level-one","level-two","level-three");
            Verify(b,"level-one","level-two");
            Verify(c,"level-one");
            host.PullExit(36400,handle:3);
            Enter(36410,104,a);
            // A fast departure while Play is still being retried must keep A.
            host.PullExit(36500,handle:4);
            Enter(36510,105,a);
            Check(host.RewardGuests().Single() == a.LocalId,"first pose grace survives immediate travel");
            Host(40000);
            Check(host.EndWipedRun(40010) && host.CanReopenHub(40010),
                "no Hub receipt required from a player missing since load");
            Console.WriteLine("PASS four-player deployed rewards, parked guest, downed guest and missing first pose at travel");
        }
        finally { Directory.Delete(slot,true); }
    }
}
