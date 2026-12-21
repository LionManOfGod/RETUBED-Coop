using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RangeKitPackets()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 20, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(id, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
        void Pump(PoseSession peer, long now)
        {
            Thread.Sleep(20);
            peer.Pump(now);
        }
        guest.Publish(Frame(1, 10));
        Pump(host, 20);
        host.StartSandbox(4, 30);
        Pump(guest, 40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        Pump(guest, 50);
        Pump(host, 60);
        Pump(guest, 70);
        guest.Publish(Frame(2, 80));
        Pump(host, 90);

        var pose = Frame(1, 90).Head;
        var entries = new RangeTarget[25];
        for (int i = 1; i < 24; i++)
            entries[i] = new RangeTarget { Id = (uint)i, Kind = 7, Pose = pose };
        entries[0] = new RangeTarget { Id = 54, Kind = 3, Pose = pose };
        entries[24] = new RangeTarget { Id = 12, Kind = RangeTarget.FixedKit, Pose = pose };
        Check(!guest.PublishTargets(entries, 25) && host.PublishTargets(entries, 25), "host issues fixed kit");
        Pump(guest, 100);
        Check(guest.TargetCount == 25 && guest.Targets[24].Kind == RangeTarget.FixedKit &&
            guest.Targets[24].Id == 12, "fixed kit follows complete multipage course");
        entries[0].Kind = 5;
        Check(!host.PublishTargets(entries, 25), "no kit on completed course");
        entries[0].Kind = 1;
        Check(!host.PublishTargets(entries, 25), "no kit on standard targets");
        entries[0].Kind = 4;
        entries[24].Id = 0;
        Check(!host.PublishTargets(entries, 25), "nonzero kit serial");
        entries[24].Id = 13;
        entries[23] = entries[24];
        Check(!host.PublishTargets(entries, 25), "only one kit trailer");
        Check(host.PublishTargets(entries, 24), "running course kit");
        Pump(guest, 110);
        Check(guest.TargetCount == 24 && guest.Targets[23].Id == 13, "new grant replaces old trailer");
        Console.WriteLine("PASS host-only fixed kit trailer and course phase checks");
    }
}
