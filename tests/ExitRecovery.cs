using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ExitRecovery()
    {
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(room,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(room,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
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

        // An unavailable exit saw the first pull while tracking was stale.
        guest.PullExit(500,handle:3);
        guest.Pump(500);
        Pump(host,510);
        int checkedHandles = 0;
        host.CanAdvance = host.CanExtract = (_,_,handle) => { checkedHandles++; return handle == 3; };
        guest.Publish(Frame(3,620));
        guest.Pump(630);
        Pump(host,640);
        Check(host.Playing && checkedHandles == 0,"tracking recovery cannot revive an old pull after unlock");

        int restores = 0;
        guest.RestorePosition = (_,_) => restores++;
        host.Pump(3650);
        Check(host.Parked(guest.LocalId),"exit trial parked guest");
        guest.Publish(Frame(4,guest.PacketTime(3660)));
        Pump(host,3670);
        Pump(guest,3680);
        Pump(host,3690);
        // Queue a pull against the last pose before the position correction.
        // Deliver its first copy after the first corrected pose.
        guest.PullExit(3700,true,3);
        guest.Publish(Frame(5,guest.PacketTime(3710)));
        guest.Pump(3720);
        Pump(host,3730);
        Check(restores == 1 && host.Tracks.ContainsKey(guest.LocalId) && host.Playing &&
            !host.Returning && checkedHandles == 0,"pre-restore pull cannot extract from the restored position");
        guest.PullExit(3740,handle:3);
        guest.Pump(3750);
        Pump(host,3760);
        Check(checkedHandles == 1 && host.StageNumber == 1 && host.TravelExit == 3,
            "fresh pull on first corrected pose advances once");
        Console.WriteLine("PASS exit retries across stale tracking, unlock and position restoration");
    }
}
