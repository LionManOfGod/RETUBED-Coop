using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RangeShotRestart()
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
        var frame = Frame(2, 80);
        guest.Publish(frame);
        Pump(host, 90);
        var entries = new RangeTarget[25];
        entries[0] = new RangeTarget { Id = 54, Kind = 4, Pose = frame.Head };
        for (int i = 1; i < entries.Length; i++)
            entries[i] = new RangeTarget { Id = (uint)i, Kind = 7, Pose = frame.Head };
        int fired = 0;
        host.ShotReceived += shot =>
        {
            Check(shot.Token == 1024 && shot.Generation == host.SandboxGeneration, "sandbox gun and round identity");
            fired++;
        };
        host.InvalidateSandboxShots();
        Check(host.PublishTargets(entries, 25), "publish original course");
        Pump(guest, 100);
        Check(guest.SandboxGeneration == 1 && guest.TargetCount == 25, "original round");
        Check(guest.RequestShot(101, 202, frame.RightHand, 110, token: 1024), "fire immediately before restart");

        // Leave the first shot unread on the host socket while restarting the
        // same course in the same bay. Deliver only the final page to the guest.
        host.InvalidateSandboxShots();
        var sender = (Socket)typeof(PoseSession).GetField("socket",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);
        var tail = new byte[96];
        PosePacket.WriteHeader(tail, id.ToByteArray(), 20u ^ 0x43414D50u, 34, host.LocalId);
        PosePacket.Write(tail, 32, 2);
        PosePacket.Write(tail, 36, host.BayRevision);
        PosePacket.Write(tail, 40, 25u | (host.SandboxGeneration << 11));
        PosePacket.Write(tail, 44, 24);
        PosePacket.Write(tail, 48, 24);
        PosePacket.Write(tail, 52, 7);
        PosePacket.WritePose(tail, 56, frame.Head);
        sender.SendTo(tail, guest.LocalEndpoint);
        Pump(guest, 120);
        Check(guest.SandboxGeneration == 1, "incomplete snapshot cannot arm a new round");
        Check(guest.RequestShot(101, 202, frame.RightHand, 130, token: 1024), "fire while missing first page");
        Check(host.PublishTargets(entries, 25), "complete same-course restart");
        Pump(guest, 220); // Both original shots retry after the snapshot arrives.
        Check(guest.SandboxGeneration == 2 && guest.PendingShots == 2, "new snapshot precedes retries");
        Pump(host, 230);
        Pump(guest, 240);
        Check(fired == 0 && guest.PendingShots == 0 && guest.AcknowledgedShots == 2,
            "old first arrivals and retries acknowledged without dispatch");
        Check(guest.RequestShot(101, 202, frame.RightHand, 250, token: 1024), "new round shot");
        Pump(host, 260);
        Pump(guest, 270);
        Check(fired == 1 && guest.PendingShots == 0, "new round dispatches once");

        host.InvalidateSandboxShots();
        Check(host.PublishTargets(entries, 0), "return to free shooting");
        Pump(guest, 280);
        Check(guest.TargetCount == 0 && guest.SandboxGeneration == 3, "empty reset reaches guest");
        Console.WriteLine("PASS same-course restart rejects delayed first shots and retries until complete targets");
    }
}
