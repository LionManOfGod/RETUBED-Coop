using System;
using System.IO;
using System.Net;
using System.Threading;
using RetubedCoop;
using Party = RetubedCoop.PoseSession.PanelParty;

static partial class Program
{
    static void InterruptedPanel()
    {
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(room,1,bind) { CampaignEnabled = true };
        var owner = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        host.SetProfile(owner);
        int departures = 0;
        host.Departing += _ => departures++;
        long now = 10;
        void Until(Func<bool> ready,string label)
        {
            for (int i = 0; i < 100 && !ready(); i++)
            {
                Thread.Sleep(5);
                host.Pump(now);
            }
            Check(ready(),label);
        }
        void Join(PoseSession peer,Guid profile)
        {
            peer.SetProfile(profile);
            peer.Publish(Frame(1,10));
            Until(() => host.Tracks.ContainsKey(peer.LocalId),"panel received guest pose");
            Check(!host.ProfilesReady && Party.Capture(host) == null,"pending profile cannot arm a pull");
            peer.Pump(now);
            Until(() => host.ProfilesReady,"panel registered guest profile");
        }
        var alone = Party.Capture(host);
        Check(alone != null && alone.Current(),"a host on their own can start");
        using var first = new PoseSession(room,1,bind,host.LocalEndpoint);
        Join(first,buyer);
        Check(!alone.Current(),"a guest arriving mid-pull joins first");
        Check(Party.Capture(first) == null,"guest cannot arm host grinder");
        var paid = Party.Capture(host);
        Check(paid != null && paid.Current(),"admitted panel party");
        var temp = Directory.CreateTempSubdirectory("coop-panel-");
        try
        {
            var account = new CampaignAccount(temp.FullName,owner);
            account.Save(40);
            var wallets = new Wallets();
            wallets.Bind(host.LocalId,account);
            int Saved() => new CampaignAccount(temp.FullName,owner).Balance;
            Check(wallets.Reserve(host.LocalId,40) && wallets.Balance(host.LocalId) == 0 &&
                Saved() == 40,"native pull reserves and does not debit");
            now = 30;
            first.Publish(Frame(2,30));
            Until(() => host.Tracks[first.LocalId].Latest.Sequence == 2,"panel sees fresh pose");
            Check(paid.Current(),"ordinary hub movement preserves pull");
            first.DisconnectHub();
            Until(() => host.Tracks.Count == 0,"host observed real guest disconnect");
            Check(!paid.Dispatch(wallets) && wallets.Balance(host.LocalId) == 40 && Saved() == 40 &&
                host.CampaignSeed == null && departures == 0,"confirmed loss releases reservation before travel");

            using var again = new PoseSession(room,1,bind,host.LocalEndpoint);
            Join(again,buyer);
            Check(!paid.Current() && again.LocalId != first.LocalId,"same account cannot inherit old pull");
            var withLatePeer = Party.Capture(host);
            using var extra = new PoseSession(room,1,bind,host.LocalEndpoint);
            extra.Publish(Frame(1,10));
            Until(() => host.Tracks.Count == 2,"late peer entered hub");
            Check(!host.ProfilesReady && !withLatePeer.Dispatch(null),"incomplete new route stops a free pull");
            var extraOwner = Guid.NewGuid();
            extra.SetProfile(extraOwner);
            extra.Pump(now);
            Until(() => host.ProfilesReady,"second guest ready");
            var smaller = Party.Capture(host);
            var changed = Party.Capture(host);
            extra.DisconnectHub();
            Until(() => host.Tracks.Count == 1,"second guest left");
            Check(host.ProfilesReady && !smaller.Dispatch(null),"confirmed partial departure blocks launch");
            using var replacement = new PoseSession(room,1,bind,host.LocalEndpoint);
            Join(replacement,extraOwner);
            Check(host.Tracks.Count == 2 && !changed.Dispatch(null),"equal guest count with replacement stream");

            var silent = Party.Capture(host);
            now += RemoteTrack.TimeoutMs - 1;
            host.Pump(now);
            Check(silent.Current(),"a quiet peer before timeout is not a confirmed departure");
            host.Pump(++now);
            Check(host.Tracks.Count == 0 && !silent.Dispatch(null),"accepted timeout aborts unseeded pull");
            using var fresh = new PoseSession(room,1,bind,host.LocalEndpoint);
            Join(fresh,Guid.NewGuid());
            var retry = Party.Capture(host);
            Check(wallets.Reserve(host.LocalId,40) && !paid.Dispatch(wallets) &&
                wallets.Balance(host.LocalId) == 0,"old callback cannot cancel a new reservation");
            Check(retry.Dispatch(wallets) && !retry.Dispatch(wallets) && Saved() == 40 &&
                wallets.Balance(host.LocalId) == 0,"successful retry keeps the reservation until arrival");
            host.StartCampaign(41,now);
            Check(host.CampaignSeed == 41 && departures == 1 && wallets.Commit(host.LocalId) &&
                !wallets.Commit(host.LocalId) && Saved() == 0,"one departure and one durable debit");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("PASS confirmed Hub party loss before dispatch and paid retry");
    }
}
