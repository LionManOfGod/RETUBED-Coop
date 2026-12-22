using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RangeKitRestart()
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
        entries[0] = new RangeTarget { Id = 54, Kind = 4, Pose = pose };
        for (int i = 1; i < 24; i++)
            entries[i] = new RangeTarget { Id = (uint)i, Kind = 7, Pose = pose };
        entries[24] = new RangeTarget { Id = 1, Kind = RangeTarget.FixedKit, Pose = pose };
        Check(host.PublishTargets(entries, 25), "publish first running course");
        Pump(guest, 100);
        Check(guest.TargetCount == 25 && guest.Targets[24].Id == 1, "first course grant");

        // Sequence 2 (still running) is delayed. Sequence 3 (same course
        // restarted) loses its first page. Neither may splice the new kit
        // onto the old targets. Sequence 4 supplies the first complete reset.
        var sender = (Socket)typeof(PoseSession).GetField("socket",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);
        var tail = new byte[96];
        PosePacket.WriteHeader(tail, id.ToByteArray(), 20u ^ 0x43414D50u, 34, host.LocalId);
        PosePacket.Write(tail, 32, 3);
        PosePacket.Write(tail, 36, host.BayRevision);
        PosePacket.Write(tail, 40, 25);
        PosePacket.Write(tail, 44, 24);
        PosePacket.Write(tail, 48, 2);
        PosePacket.Write(tail, 52, RangeTarget.FixedKit);
        PosePacket.WritePose(tail, 56, pose);
        sender.SendTo(tail, guest.LocalEndpoint);
        Pump(guest, 110);
        long rejected = guest.Rejected;
        Check(host.PublishTargets(entries, 25), "late first round");
        Pump(guest, 120);
        Check(guest.Rejected >= rejected + 2 && guest.Targets[24].Id == 1 && guest.Targets[1].Kind == 7,
            "new grant withheld and old pages rejected");

        // Skip the missing sequence on the sender to resume normal publication.
        typeof(PoseSession).GetField("targetSequence", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(host, 3u);
        entries[24].Id = 2;
        entries[1].Kind = 6;
        Check(host.PublishTargets(entries, 25), "repeat reset after packet loss");
        Pump(guest, 130);
        Check(guest.TargetCount == 25 && guest.Targets[0].Id == 54 && guest.Targets[0].Kind == 4 &&
            guest.Targets[24].Id == 2 && guest.Targets[1].Kind == 6, "same course reset applied atomically");
        PosePacket.Write(tail, 32, 2);
        PosePacket.Write(tail, 48, 1);
        sender.SendTo(tail, guest.LocalEndpoint);
        Pump(guest, 140);
        Check(guest.Targets[24].Id == 2 && guest.Targets[1].Kind == 6, "late grant cannot undo reset");
        Console.WriteLine("PASS same-course kit restart after lost and reordered pages");
    }
}
