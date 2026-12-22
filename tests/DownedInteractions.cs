using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ScannerReceipts()
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        var key = Guid.NewGuid();
        using var host = new PoseSession(key,21,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,21,bind,host.LocalEndpoint) { CampaignEnabled=true };
        var hand = new TrackedPose(0,1,0,0,0,0,1);
        var box = new TrackedPose(.6f,1,0,0,0,0,1);
        var lease = new ItemLease(7);
        lease.Resume(guest.LocalId,Side.Right,1);
        void Grip(uint seq,uint time) => guest.Publish(new PoseFrame(seq,time,hand,hand,box,
            rightGrip:new Grip(lease.Id,lease.Epoch)));
        bool Trigger(long time) => guest.ScanOffer(lease.Id,lease.Epoch,25,hand,time);
        void Pump(long time,Func<bool> done)
        {
            Check(SpinWait.SpinUntil(() => { host.Pump(time); return done(); },1000),"missing checkout datagram");
        }
        int scans = 0;
        host.Scanned += (buyer,id,epoch,price,scanner) =>
        {
            var track = host.Tracks[buyer];
            Check(buyer == guest.LocalId && id == lease.Id && epoch == lease.Epoch &&
                lease.ConfirmedHolder(host.Tracks,track.ScanAt) == buyer,"receipt lost an eligible box holder");
            if (scans == 0)
                Check(track.ScanAt == 30 && track.ReceivedAt == 30 &&
                    lease.ConfirmedHolder(host.Tracks,29) == 0,
                    "the preceding store update must be too old for this pose");
            else
                Check(track.ScanAt == 610 && track.ReceivedAt == 410,
                    "scan receipt cannot substitute the hand sample time");
            scans++;
        };
        // Both outgoing datagrams are queued before the first host drain.
        Grip(1,20);
        Check(Trigger(21),"same-tick trigger");
        Pump(30,()=>scans == 1);
        guest.Pump(120);
        Pump(130,()=>host.Rejected == 1);
        Check(scans == 1 && host.Tracks[guest.LocalId].ScanAt == 30,"retry renewed the receipt");
        Grip(2,400);
        Pump(410,()=>host.Tracks[guest.LocalId].Latest.Sequence == 2);
        Check(Trigger(580),"delayed trigger");
        Pump(610,()=>scans == 2);
        Check(lease.ConfirmedHolder(host.Tracks,611) == 0,"cached receipt authorized delayed payment");
        Grip(3,800);
        Pump(810,()=>host.Tracks[guest.LocalId].Latest.Sequence == 3);
        Check(Trigger(900),"expired trigger fixture");
        Pump(1011,()=>host.Rejected == 2);
        Check(scans == 2 && host.Tracks[guest.LocalId].ScanAt == 610 &&
            lease.ConfirmedHolder(host.Tracks,1011) == 0,"201 ms hand renewed a receipt");
        Console.WriteLine("PASS checkout receipt covers same-tick pose, retry and hand freshness boundary");
    }

    static void DelayedControls()
    {
        ScannerReceipts();
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(room,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(room,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        var hand = new TrackedPose(0,1,0,0,0,0,1);
        PoseFrame Holding(uint seq,uint stamp) => new PoseFrame(seq,stamp,hand,hand,hand,rightGrip:new Grip(7,2));
        guest.Publish(Holding(1,10));
        Pump(host,20);
        host.StartCampaign(501,30);
        Pump(guest,40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Pump(host,60);
        Pump(guest,70);
        guest.Publish(Holding(2,80));
        Pump(host,90);
        int doors=0, scans=0, payments=0, machines=0, pulls=0;
        host.DoorPressed += (_,_,_) => doors++;
        host.Scanned += (_,_,_,_,_) => scans++;
        host.WithdrawalRequested += (_,_,_,_) => payments++;
        host.ResourceHandler = (_,_,_,_,_) => { machines++; return true; };
        host.CanAdvance = (_,_,_) => { pulls++; return true; };
        var wallet = new Wallets();
        wallet.Deposit(guest.LocalId,1,50);
        host.PublishBalances(wallet);
        Pump(guest,95);
        void Act(long now)
        {
            Check(guest.PressDoor(1,now) && guest.Withdraw(1,20,now) &&
                guest.ScanOffer(7,2,25,hand,now) && guest.RequestResources(1,ResourceAction.Recycle,default,now),
                "controls available for new input");
            guest.PullExit(now,handle:3);
            guest.Pump(now+1);
        }
        // This pose and its controls are still in flight at revival. The host
        // knows only stamp 80, so a timestamp check alone would accept them.
        guest.Publish(Holding(3,99));
        Act(100);
        // Leave the first copies queued in the host socket through both life changes.
        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(1,0,Life.Down,30000)) &&
            host.PublishHealth(guest.LocalId,new HealthSnapshot(2,1)), "publish both phases in one client pump");
        Pump(guest,120);
        Check(guest.Waiting==ResourceAction.None && guest.CanInteract(guest.LocalId),"revival clears queued controls");
        Pump(host,130);
        Check(host.Playing && doors+scans+payments+machines+pulls==0,"delayed first copies blocked after revival");
        guest.Publish(Holding(4,140));
        Pump(host,150);
        Act(160);
        Pump(host,170);
        Check(!host.Playing && doors==1 && scans==1 && payments==1 && machines==1 && pulls==1,
            $"fresh pose and new presses accepted immediately {doors} {scans} {payments} {machines} {pulls} playing={host.Playing}");
        var track = new RemoteTrack();
        Check(track.Accept(Holding(1,uint.MaxValue-5),1),"near rollover");
        track.ObserveLife(new HealthSnapshot(uint.MaxValue,0,Life.Down,30000));
        Check(track.Accept(Holding(2,2),2),"wrapped pose");
        track.ObserveLife(new HealthSnapshot(0,1));
        Check(!track.AllowsInput(uint.MaxValue,0) && !track.AllowsInput(2,0) && track.AllowsInput(3,0),
            "revival cutoff survives wrap");
        Check(!track.AllowsInput(3,uint.MaxValue) && !track.AllowsInput(3,1),"stale or unpublished health revision");
        track.ObserveLife(new HealthSnapshot(1,20));
        Check(track.AllowsInput(3,0) && track.AllowsInput(3,1),"healing keeps prior standing controls valid");
        track.ObserveLife(new HealthSnapshot(2,0,Life.Down,30000));
        track.ObserveLife(new HealthSnapshot(3,1));
        Check(!track.AllowsInput(3,1) && track.AllowsInput(3,3),"second revival invalidates previous life");
        Console.WriteLine("PASS delayed first exit, checkout, door, resource and ATM requests across revival");
    }

    static void DownedInteractions()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(id,20,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.StartCampaign(501,30);
        Pump(guest,40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Pump(host,60);
        Pump(guest,70);
        guest.Publish(Frame(2,80));
        Pump(host,90);
        bool live = true;
        host.AllowInteraction = who => who == guest.LocalId && live;
        host.CanExtract = host.CanAdvance = (_,_,_) => true;
        int presses=0, machines=0, saved=0, returned=0, held=0, reserved=0;
        var wallets = new Wallets();
        Check(wallets.Deposit(guest.LocalId, 1, 50),"fund guest ATM");
        host.PublishBalances(wallets);
        int payouts=0;
        host.WithdrawalRequested += (who, machine, amount, _) =>
        {
            Check(who==guest.LocalId && machine==3 && amount==20 &&
                wallets.Withdraw(who,amount,() => true),"guest ATM debit");
            payouts++;
        };
        host.DoorPressed += (_,_,_) => presses++;
        host.ResourceHandler = (_,_,_,_,_) => { machines++; return true; };
        host.ReservePack = (_,_,_,_,_) => { reserved++; return new ExtractedItem(9); };
        host.FinishPack = (_,stored) => { if (stored) held++; else returned++; };
        host.ReleaseItem = (_,_,_,_,_) => { saved++; return true; };
        guest.StorePack = (_,_,_) => true;
        Check(guest.RequestPack(3,1,77,100),"reserve private item while standing");
        Pump(host,110);
        Pump(guest,120);
        Pump(host,130);
        Pump(guest,140);
        Check(held==1 && !guest.Transferring,"preview in private grid");

        // These requests left a standing client before the host processed damage.
        Check(guest.Withdraw(3,20,145) && guest.LeaveGrid(3,1,77,145,Side.None,true) && guest.PressDoor(1,145) &&
            guest.RequestResources(1,ResourceAction.Recycle,default,145),"queue standing interactions");
        guest.PullExit(145,handle:3);
        guest.Pump(146);
        live=false;
        Pump(host,155);
        Check(host.Playing && !host.Returning && presses==0 && machines==0 && returned==1 && saved==0,
            "host rejects downed actions and returns the uncredited original");
        host.PullExit(160,true,3);
        Check(!host.Returning,"downed host cannot extract");
        live=true;
        guest.Pump(300);
        Pump(host,310);
        Check(host.Playing && payouts==0 && wallets.Balance(guest.LocalId)==50 && presses==0 && machines==0 && saved==0 && returned==1,
            "revival cannot authorize old door, exit, machine or extraction retries");

        live=false;
        Check(guest.RequestPack(4,1,77,320),"client still unaware of down");
        guest.Publish(Frame(3,320));
        guest.PullExit(320,true,3);
        guest.Pump(321);
        Pump(host,330);
        Check(host.Playing && !host.Returning && reserved==1,"downed guest cannot pack or extract party");
        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(1,0,Life.Down,30000)),"publish down");
        Pump(guest,340);
        Check(!guest.Transferring && guest.Waiting==ResourceAction.None &&
            !guest.PressDoor(2,350) && !guest.RequestPack(4,1,77,350) &&
            !guest.RequestResources(1,ResourceAction.Open,default,350),"downed controls stop locally");
        foreach (var phase in new[] { Life.Out, Life.Wiped })
        {
            Check(host.PublishHealth(guest.LocalId,new HealthSnapshot((uint)phase,0,phase)),"publish elimination");
            Pump(guest,340+10*(int)phase);
            Check(!guest.CanInteract(guest.LocalId) && !guest.Withdraw(3,20,600),"eliminated player cannot operate controls");
        }
        live=true;
        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(4,1)),"publish one-health revive");
        Pump(guest,610);
        guest.Publish(Frame(4,620));
        Check(guest.Withdraw(3,20,620) && guest.PressDoor(1,620) && guest.RequestResources(1,ResourceAction.Recycle,default,620),
            "fresh presses after revive");
        Pump(host,630);
        Check(payouts==1 && wallets.Balance(guest.LocalId)==30 && presses==1 && machines==1 && host.Playing,"standing guest operates while host is down");
        guest.PullExit(640,handle:3);
        guest.Pump(641);
        Pump(host,650);
        Check(!host.Playing && host.StageNumber==1,"fresh pull carries downed host");
        Console.WriteLine("PASS downed interaction rejection, private grid return, stale retries and guest-led travel");
    }
}
