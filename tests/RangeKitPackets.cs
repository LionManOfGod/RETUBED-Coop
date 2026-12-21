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

        var full = host.Targets;
        Check(PoseSession.TargetLimit == 240 && full.Length == 241, "one reserved grant slot");
        full[0] = entries[0];
        for (int i = 1; i < full.Length; i++)
            full[i] = new RangeTarget { Id = (uint)i, Kind = 7, Pose = pose };
        Check(!host.PublishTargets(full, 241) && host.PublishTargets(full, 240),
            "240 entries fit but entry 241 cannot be an ordinary target");
        Pump(guest, 120);
        Check(guest.TargetCount == 240 && guest.Targets[239].Id == 239, "all ten target pages arrive");
        full[240] = entries[24];
        full[0].Kind = 5;
        Check(!host.PublishTargets(full, 241), "completed full course denies grant");
        full[0].Kind = 4;
        Check(!host.PublishTargets(new RangeTarget[242], 242) && host.PublishTargets(full, 241),
            "full running course allows one grant only");
        Pump(guest, 130);
        Check(guest.TargetCount == 241 && guest.Targets[239].Id == 239 &&
            guest.Targets[240].Kind == RangeTarget.FixedKit && guest.Targets[240].Id == 13,
            "eleventh page preserves the last target and carries only the kit");

        // A malformed extra page must not displace a complete snapshot, even
        // when it arrives before the first page of the new sequence.
        var sender = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(host);
        var tail = new byte[96];
        PosePacket.WriteHeader(tail,id.ToByteArray(),20u ^ 0x43414D50u,34,host.LocalId);
        PosePacket.Write(tail,32,100);
        PosePacket.Write(tail,36,host.BayRevision);
        PosePacket.Write(tail,40,241);
        PosePacket.Write(tail,44,240);
        PosePacket.Write(tail,48,240);
        PosePacket.Write(tail,52,7);
        PosePacket.WritePose(tail,56,pose);
        long rejected = guest.Rejected;
        sender.SendTo(tail,guest.LocalEndpoint);
        Pump(guest, 140);
        Check(guest.Rejected == rejected+1 && guest.TargetCount == 241 && guest.Targets[240].Id == 13,
            "guest rejects an ordinary target in the reserved grant slot");
        Check(host.PublishTargets(full, 240), "remove trailer on the next full update");
        Pump(guest, 150);
        Check(guest.TargetCount == 240 && guest.Targets[239].Id == 239,
            "malformed future page cannot block the next valid course");
        Console.WriteLine("PASS host-only fixed kit trailer and course phase checks");
    }
}
